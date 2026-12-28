namespace Teahouse;

/// <summary>Where the open projects stand on the disk, each with its worktrees, and in which of them a path or a command is.</summary>
/// <remarks>
/// Knows them from the board and from git's own list of worktrees, and compares names. It never follows a path somebody has touched: that could lead to a disk that
/// sleeps or to another machine, and this runs after every batch of tools. <see cref="Refresh"/>, <see cref="Of"/> and <see cref="Named"/> do ask it about the projects, and so
/// they are called before a transaction and not in one.
/// </remarks>
internal sealed class Roots(Func<List<(string Place, long Room)>> readPlaces) {
    private static readonly string[] s_Verbs = ["cd ", "pushd ", "set-location ", "sl ", "-c "];
    private const string Worktrees = "/worktrees";
    private List<(string Place, long Room)> m_Places = [];
    /// <summary>The lists of worktrees, each on a disk of this machine.</summary>
    private List<string> m_Lists = [];
    private List<DateTime> m_Written = [];
    private List<(string Folder, long Room)> m_Folders = [];

    /// <summary>The folders in which these things were done. Of a command it is only where it goes (cd, git -C): what it names may be anywhere.</summary>
    public List<(string Folder, long Room)> Of(IEnumerable<string> touched) {
        var found = new List<(string Folder, long Room)>();
        var paths = touched.SelectMany(static thing => Stands(thing)).Distinct().ToList();
        if (paths.Count is 0) {
            return found;
        }

        var places = readPlaces();
        if (!places.SequenceEqual(m_Places)) {
            Look(places);
        }

        var hasLooked = false;
        foreach (var path in paths) {
            var one = In(path);
            if (one.Room is 0 && !hasLooked) {
                // Perhaps a worktree that has just been made. Git's folder says so with its time, which is all that is asked of the disk.
                hasLooked = true;
                if (!m_Lists.Select(Directory.GetLastWriteTimeUtc).SequenceEqual(m_Written)) {
                    Look(places);
                    one = In(path);
                }
            }

            if (one.Room is not 0) {
                found.Add(one);
            }
        }

        return found;
    }

    /// <summary>The projects a text names by a path, each as often as it does. For a task, which says where to work and what to read.</summary>
    public List<long> Named(string text) {
        Look(readPlaces());
        text = Plain(text);
        var found = new List<long>();
        foreach (var (folder, room) in m_Folders) {
            for (var at = text.IndexOf(folder, StringComparison.Ordinal); at >= 0; at = text.IndexOf(folder, at + 1, StringComparison.Ordinal)) {
                if (IsEnd(text, at + folder.Length)) {
                    found.Add(room);
                }
            }
        }

        return found;
    }

    /// <summary>Looks at all of them again.</summary>
    public void Refresh() {
        Look(readPlaces());
    }

    /// <summary>The project a whole path is in, or room 0, as far as was known at the last look.</summary>
    public (string Folder, long Room) In(string path) {
        path = Plain(path);
        return m_Folders.Find(one => path.StartsWith(one.Folder, StringComparison.Ordinal) && (path.Length == one.Folder.Length || path[one.Folder.Length] is '/'));
    }

    private void Look(List<(string Place, long Room)> places) {
        m_Places = places;
        m_Lists = [];
        m_Folders = [];
        foreach (var (place, room) in places) {
            // It came out of a .git file once, and may be from a time when nobody looked at where that leads.
            if (Disk.Local(place) is not { } whole) {
                continue;
            }

            if (!place.EndsWith("/.git", StringComparison.Ordinal)) {
                m_Folders.Add((Plain(place), room));
                continue;
            }

            m_Folders.Add((Plain(place[..^5]), room));
            if (Disk.Local("worktrees", whole) is not { } list) {
                continue;
            }

            m_Lists.Add(list);
            try {
                foreach (var worktree in Directory.Exists(list) ? Directory.EnumerateDirectories(list) : []) {
                    // Holds the way to the .git file in the worktree.
                    if (Disk.Local("gitdir", worktree) is { } file && Repository.ReadLine(file) is { } git && Plain(git.Trim()) is var plain && Disk.HasDrive(plain) && plain.EndsWith("/.git", StringComparison.Ordinal)) {
                        m_Folders.Add((plain[..^5], room));
                    }
                }
            } catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) {
                // One is going away.
            }
        }

        m_Written = [.. m_Lists.Select(Directory.GetLastWriteTimeUtc)];
        // The longest first, so that a project inside another is its own.
        m_Folders.Sort(static (one, other) => other.Folder.Length - one.Folder.Length);
    }

    /// <summary>The whole paths at which something was done: the file itself, or the folders a command goes to.</summary>
    private static IEnumerable<string> Stands(string thing) {
        if (IsWhole(thing)) {
            yield return thing;
            yield break;
        }

        foreach (var verb in s_Verbs) {
            for (var at = thing.IndexOf(verb, StringComparison.OrdinalIgnoreCase); at >= 0; at = thing.IndexOf(verb, at + verb.Length, StringComparison.OrdinalIgnoreCase)) {
                // "-c" is git's word for a setting and only "-C" is one for a folder. And "abcd x" goes nowhere.
                if (at > 0 && (char.IsLetterOrDigit(thing[at - 1]) || thing[at - 1] is '-' or '_') || verb is "-c " && thing[at + 1] is not 'C') {
                    continue;
                }

                var start = at + verb.Length;
                while (start < thing.Length && thing[start] is ' ') {
                    start++;
                }

                if (start >= thing.Length) {
                    break;
                }

                var end = thing[start] is '"' or '\'' ? thing.IndexOf(thing[start], start + 1) : thing.AsSpan(start).IndexOfAny(" \t\r\n;&|)\"'") is >= 0 and var length ? start + length : thing.Length;
                var path = end < 0 ? "" : thing[start..end].Trim('"', '\'');
                if (IsWhole(path)) {
                    yield return path;
                }
            }
        }
    }

    /// <summary>D:/dev, D:\dev, or /d/dev as Git Bash has it.</summary>
    private static bool IsWhole(string path) {
        return path.Length is > 3 and < 500 && !path.Contains('\n') && (char.IsAsciiLetter(path[0]) && path[1] is ':' && path[2] is '/' or '\\' || path[0] is '/' && char.IsAsciiLetter(path[1]) && path[2] is '/');
    }

    private static bool IsEnd(string text, int at) {
        // A worktree is named after its project: "engine-home" isn't in "engine".
        return at >= text.Length || !char.IsLetterOrDigit(text[at]) && text[at] is not ('-' or '_') && !(text[at] is '.' && at + 1 < text.Length && char.IsLetterOrDigit(text[at + 1]));
    }

    /// <summary>One spelling for a path.</summary>
    private static string Plain(string text) {
        text = text.Replace('\\', '/').ToLowerInvariant();
        return text is ['/', _, '/', ..] ? $"{text[1]}:{text[2..]}" : text;
    }
}
