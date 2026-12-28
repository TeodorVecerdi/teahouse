using System.Security.Cryptography;

namespace Teahouse;

/// <summary>What the files of a fact looked like, and whether they still do.</summary>
internal static class Facts {
    /// <summary>In place of a hash: nobody can say whether the file is what it was.</summary>
    public const string Unknown = "?";
    private const int MaxLength = 64 * 1024 * 1024;
    private static readonly Dictionary<string, (DateTime Written, long Length, string Hash)> s_Known = [];
    private static readonly HashSet<string> s_Common = ["that", "this", "with", "from", "have", "into", "your", "them", "they", "when", "what", "where", "which", "will", "would", "should", "could", "then", "than", "there", "their", "each", "every", "some", "only", "also", "make", "file", "files", "code", "test", "tests", "please", "write", "read", "does", "after", "before", "about", "must", "need", "needs", "other", "same", "work", "project", "change", "changes", "using", "used", "like", "just"];

    /// <summary>Whether there is such a file, below the root or anywhere. What isn't one is a piece of a command.</summary>
    public static bool IsFile(string root, string thing) {
        return thing.Length < 500 && Disk.Local(thing, root) is { } whole && File.Exists(whole);
    }

    /// <summary>"src/seam.cs", and not "--out" or "dotnet publish src/Tea".</summary>
    public static bool LooksLikeFile(string thing) {
        return !thing.Contains(' ') && thing is not ['-', ..] && !thing.Contains("://", StringComparison.Ordinal) && thing.AsSpan().ContainsAny('/', '\\') && Path.GetExtension(thing) is { Length: > 1 };
    }

    /// <summary>The path as it is kept: below the root it is relative, so that it means the same in every worktree.</summary>
    public static (string Path, string Hash) Take(string root, string file) {
        if (file.Length > Disk.MaxPath) {
            throw new Refusal("That is too long for the name of a file.");
        }

        var whole = Disk.Local(file, root) ?? throw new Refusal($"{Texts.Foreign(file, 200)} isn't a file on this machine's own disks.");
        if (Secrets.Hide(whole) != whole) {
            throw new Refusal("There is something like a password or a key in the name of that file, and names are kept. Say in the text what it is about.");
        }

        var hash = HashOf(whole) switch {
            null => throw new Refusal($"There is no file {Texts.Foreign(file, 200)} in {root}."),
            Unknown => throw new Refusal($"{Texts.Foreign(file, 200)} takes too long to read just now."),
            var known => known
        };
        var relative = Path.GetRelativePath(Disk.Local(root) ?? root, whole);
        var isInside = !Path.IsPathRooted(relative) && relative.Split('/', '\\')[0] is not "..";
        return ((isInside ? relative : whole).Replace('\\', '/'), hash);
    }

    /// <summary>
    /// The hash of a file, null when there is none, or <see cref="Unknown"/> when it couldn't be read in time. Line endings don't count: a worktree may have others.
    /// </summary>
    public static string? HashOf(string path) {
        return Disk.Patiently(() => Disk.Local(path) is { } whole ? HashOfWhole(whole) : null, Unknown);
    }

    private static string? HashOfWhole(string path) {
        var file = new FileInfo(path);
        if (!file.Exists) {
            return null;
        }

        var (written, length) = (file.LastWriteTimeUtc, file.Length);
        lock (s_Known) {
            if (s_Known.TryGetValue(path, out var known) && known.Written == written && known.Length == length) {
                return known.Hash;
            }
        }

        if (length > MaxLength) {
            // Too big to read for a note about it.
            return $"{length}@{written.Ticks}";
        }

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        if (!Disk.Read(path, length, bytes => {
            var kept = 0;
            foreach (var one in bytes) {
                if (one is not (byte)'\r') {
                    bytes[kept++] = one;
                }
            }

            hash.AppendData(bytes[..kept]);
        })) {
            return Unknown;
        }

        var result = Convert.ToHexStringLower(hash.GetHashAndReset());
        if (DateTime.UtcNow - written > TimeSpan.FromSeconds(2)) {
            // One that was written just now may be written again within the same tick of the disk's clock, and look the same from outside.
            lock (s_Known) {
                s_Known[path] = (written, length, result);
            }
        }

        return result;
    }

    /// <summary>
    /// The facts worth showing first: those that share words with the task, then the ones that still hold, then the newest. One from another room has to
    /// share at least two words, or it's somebody else's business.
    /// </summary>
    public static List<Post> Rank(IEnumerable<Post> facts, string? task, long room) {
        var words = Words(task);
        return [.. facts.Select(fact => (Fact: fact, Shared: words.Count is 0 ? 0 : Words(fact.Body).Count(words.Contains)))
            .Where(item => item.Fact.RoomId == room || item.Fact.RoomId is Board.Lobby || item.Shared >= 2)
            .OrderByDescending(static item => item.Shared).ThenBy(static item => item.Fact.IsStale is true).ThenByDescending(static item => item.Fact.Id).Select(static item => item.Fact)];
    }

    /// <summary>The words that say something. The short ones hold every sentence together and tell none apart.</summary>
    public static HashSet<string> Words(string? text) {
        return text is null ? [] : [.. new string([.. Names.Fold(text).Select(static c => char.IsLetterOrDigit(c) ? c : ' ')]).Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(static word => word.Length > 3 && !s_Common.Contains(word))];
    }
}
