using System.Diagnostics;

namespace Teahouse;

/// <summary>What a folder belongs to, read from a few files of git's.</summary>
/// <param name="Place">What finds the room again without asking git: the common git directory, which all worktrees share, or the folder itself.</param>
/// <param name="Root">The top of this worktree, or the folder.</param>
/// <param name="GitFolder">This worktree's own git directory, or null outside git.</param>
public sealed record Repository(string Place, string Root, string Name, string? GitFolder) {
    public static Repository At(string folder) {
        folder = Tidy(Path.GetFullPath(folder));
        for (var at = folder; at is not null; at = Path.GetDirectoryName(at)) {
            // What stands in these files came with the repository, from anywhere. They may lead around on this disk, but not to another machine.
            if (Disk.Near(".git", at) is not { } git) {
                continue;
            }

            if (Directory.Exists(git)) {
                return new Repository(Key(git), at, Named(at), git);
            }

            // A worktree or a submodule: a file that says where the real one is.
            if (ReadLine(git) is { } line && line.StartsWith("gitdir:", StringComparison.Ordinal) && Disk.Near(line["gitdir:".Length..].Trim(), at) is { } own) {
                var common = Disk.Near("commondir", own) is { } file && ReadLine(file) is { } shared ? Disk.Near(shared.Trim(), own) : own;
                if (common is null) {
                    continue;
                }

                common = Tidy(common);
                var home = Path.GetFileName(common) == ".git" ? Path.GetDirectoryName(common)! : common;
                return new Repository(Key(common), at, Named(home.EndsWith(".git", StringComparison.Ordinal) ? home[..^4] : home), own);
            }
        }

        return new Repository(Key(folder), folder, Named(folder), null);
    }

    /// <summary>When the folder behind <see cref="Place"/> was made. It stays when a repository is moved on its disk, and tells apart two that stood at the same place.</summary>
    public long Born => new DateTimeOffset(Directory.GetCreationTimeUtc(Place)).ToUnixTimeMilliseconds();

    /// <summary>
    /// The first commit, which a repository keeps wherever it goes. Asks git, because the way there leads through packs and deltas; it is needed once for
    /// each repository and place, and <c>places</c> remembers it.
    /// </summary>
    public string? FindFirstCommit() {
        if (GitFolder is null || Head() is { Commit: null, Branch: not "refs/heads/.invalid" and not ".invalid" }) {
            return null;
        }

        try {
            if (FindGit() is not { } program || !IsPlain()) {
                return null;
            }

            // Its own empty stdin: ours belongs to the mod.
            var start = new ProcessStartInfo(program) { WorkingDirectory = Root, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            foreach (var argument in (string[])["rev-list", "--first-parent", "--max-parents=0", "HEAD"]) {
                start.ArgumentList.Add(argument);
            }

            // A repository can say that objects are missing and where to fetch them, with which program.
            start.Environment["GIT_NO_LAZY_FETCH"] = "1";
            start.Environment["GIT_TERMINAL_PROMPT"] = "0";
            start.Environment["GIT_OPTIONAL_LOCKS"] = "0";
            using var git = Process.Start(start)!;
            git.StandardInput.Close();
            git.ErrorDataReceived += static (_, _) => { };
            git.BeginErrorReadLine();
            var line = git.StandardOutput.ReadLineAsync();
            if (!line.Wait(5000)) {
                git.Kill();
                return null;
            }

            // It stands in the repository until it is gone, and Windows moves no folder that somebody stands in.
            git.WaitForExit(1000);
            return line.Result is { Length: >= 40 } commit ? commit.Trim() : null;
        } catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or IOException or InvalidOperationException or AggregateException) {
            // No git on this machine: the place alone has to do.
            return null;
        }
    }

    /// <summary>The git on the PATH. Windows itself looks in the current folder first, and that may be the repository, with a git.exe of its own in it.</summary>
    private static string? FindGit() {
        if (!OperatingSystem.IsWindows()) {
            return "git";
        }

        return (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(static folder => folder.Trim('"')).Where(Disk.HasDrive)
            .Select(static folder => Path.Combine(folder, "git.exe")).FirstOrDefault(File.Exists);
    }

    /// <summary>
    /// Whether git will stay inside this repository. Its settings can take in other files, and its objects can lie elsewhere, also on another machine. Such a repository
    /// is known by its place.
    /// </summary>
    private bool IsPlain() {
        foreach (var name in (string[])["config", "config.worktree", "objects/info/alternates"]) {
            foreach (var folder in (string[])[Place, GitFolder!]) {
                if (Disk.Near(name, folder) is not { } file) {
                    return false;
                }

                if (!File.Exists(file)) {
                    continue;
                }

                if (new FileInfo(file).Length > 1024 * 1024 || File.ReadLines(file).Any(line => name is "objects/info/alternates" ? line.Length > 0 && !IsNearStore(line, Path.Combine(folder, "objects")) : IsFar(line))) {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>Objects that lie in another repository on this disk, and all of them there: that one may point on, and git follows.</summary>
    private static bool IsNearStore(string line, string objects) {
        return Disk.Near(line, objects) is { } store && Disk.Near("info/alternates", store) is { } next && (!File.Exists(next) || new FileInfo(next).Length is 0);
    }

    private static bool IsFar(string line) {
        line = line.Trim();
        // A value that goes on in the next line is one that is read in two halves here and in one by git. It also joins what stands in quotes and what doesn't.
        if (line.EndsWith('\\')) {
            return true;
        }

        return line.StartsWith("[include", StringComparison.OrdinalIgnoreCase) || line.Contains("partialclone", StringComparison.OrdinalIgnoreCase) || line.Contains("promisor", StringComparison.OrdinalIgnoreCase)
            || line.IndexOf('=') is >= 0 and var at && line[(at + 1)..].Replace("\"", "", StringComparison.Ordinal).Trim() is ['/' or '\\', '/' or '\\', ..];
    }

    /// <summary>The branch and the commit it is at. Either may be missing.</summary>
    public (string? Branch, string? Commit) Head() {
        if (GitFolder is null || Disk.Near("HEAD", GitFolder) is not { } file || ReadLine(file) is not { } head) {
            return default;
        }

        if (!head.StartsWith("ref: ", StringComparison.Ordinal)) {
            return (null, Short(head));
        }

        var name = head["ref: ".Length..].Trim();
        // It is joined to a path below, and joining takes a whole one as it is.
        if (!name.StartsWith("refs/", StringComparison.Ordinal) || name.Length > 250 || name.Split('/').Contains("..") || Secrets.Clean(name) != name) {
            return default;
        }

        var branch = name.StartsWith("refs/heads/", StringComparison.Ordinal) ? name["refs/heads/".Length..] : name;
        var commit = (Disk.Near(name, Place) is { } common ? ReadLine(common) : null) ?? (Disk.Near(name, GitFolder) is { } own ? ReadLine(own) : null);
        if (commit is null) {
            try {
                foreach (var line in Disk.Near("packed-refs", Place) is { } packed ? File.ReadLines(packed) : []) {
                    if (line.EndsWith(name, StringComparison.Ordinal) && line.IndexOf(' ') is > 0 and var space && line.AsSpan(space + 1).SequenceEqual(name)) {
                        commit = line;
                        break;
                    }
                }
            } catch (IOException) {
                // A branch without a commit yet, or none that is packed.
            }
        }

        return (branch, commit is null ? null : Short(commit));
    }

    private static string? Short(string commit) {
        return commit.Length >= 40 && commit.AsSpan(0, 40).IndexOfAnyExcept("0123456789abcdef") < 0 ? commit[..12] : null;
    }

    private static string Named(string folder) {
        return Path.GetFileName(folder) is { Length: > 0 } name ? name : folder.TrimEnd('/', '\\', ':');
    }

    private static string Tidy(string folder) {
        return Path.TrimEndingDirectorySeparator(folder);
    }

    /// <summary>One spelling for each folder: D:/Dev and d:\dev are the same place.</summary>
    private static string Key(string folder) {
        return OperatingSystem.IsWindows() ? folder.Replace('\\', '/').ToLowerInvariant() : folder;
    }

    /// <summary>The first line of a file, as much of it as git would write.</summary>
    internal static string? ReadLine(string path) {
        try {
            using var reader = new StreamReader(path, new FileStreamOptions { Share = FileShare.ReadWrite | FileShare.Delete });
            // One of git's lines is short. This may be a file of a gigabyte without an end of a line in it.
            var start = new char[4096];
            var count = reader.ReadBlock(start);
            return count is 0 ? null : new string(start, 0, start.AsSpan(0, count).IndexOfAny('\r', '\n') is >= 0 and var end ? end : count);
        } catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) {
            return null;
        }
    }
}
