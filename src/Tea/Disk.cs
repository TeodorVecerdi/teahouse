using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Teahouse;

/// <summary>
/// The way to every file that somebody else has named: an agent, a repository from the net, an old row of the database. Windows opens far more than files by a path.
/// "\/host/share/x" is another machine, which is told who asks, and may be offered the login. "//./pipe/x" is another program, which can take as long as it likes.
/// </summary>
internal static partial class Disk {
    /// <summary>A name is refused before anything is done with it when it is longer than this.</summary>
    public const int MaxPath = 1000;
    private const int MaxLinks = 8;
    private const int FixedDrive = 3;
    /// <summary>Longer than a healthy disk ever takes. Whoever waits is an agent at its next step.</summary>
    private static readonly TimeSpan s_Patience = TimeSpan.FromSeconds(2);
    private static readonly HashSet<string> s_Devices = new(StringComparer.OrdinalIgnoreCase) { "CON", "PRN", "AUX", "NUL", "CONIN$", "CONOUT$", "CLOCK$" };

    /// <summary>Set while a transaction is open: then nobody else can write, and no file is worth that.</summary>
    [ThreadStatic] internal static bool IsForbidden;

    /// <summary>
    /// The whole path of a file or folder on a fixed disk of this machine, or null. Every link on the way there is looked at before anything follows it.
    /// </summary>
    /// <param name="root">What a path without a drive is below. It has to be on such a disk itself.</param>
    public static string? Local(string path, string? root = null) {
        Allow();
        if (!OperatingSystem.IsWindows()) {
            return path.Length is 0 or > MaxPath || path.Contains('\0') ? null : root is null ? Path.IsPathRooted(path) ? Path.GetFullPath(path) : null : Path.GetFullPath(path, root);
        }

        return Local(path, root, MaxLinks);
    }

    /// <summary>
    /// The same for what git's own files say about a repository in which somebody already works. That may stand on another machine because the person has put it there,
    /// and then its files may point to one another, but not from this machine to another or from one to a third.
    /// </summary>
    public static string? Near(string path, string folder) {
        if (Local(path, folder) is { } local) {
            return local;
        }

        if (!OperatingSystem.IsWindows() || Local(folder) is not null || path.AsSpan().IndexOfAnyInRange('\0', '\x1F') >= 0) {
            return null;
        }

        try {
            var whole = Path.GetFullPath(path.Replace('/', '\\'), folder);
            return whole.Length <= MaxPath && !whole.StartsWith(@"\\.\", StringComparison.Ordinal) && !whole.StartsWith(@"\\?\", StringComparison.Ordinal) && IsSameRoot(whole, folder) ? whole : null;
        } catch (Exception exception) when (exception is ArgumentException or IOException or NotSupportedException) {
            return null;
        }
    }

    /// <summary>Whether it is written like a path on a disk, without asking whether there is such a disk.</summary>
    public static bool HasDrive(string path) {
        return path.Length > 2 && char.IsAsciiLetter(path[0]) && path[1] is ':' && path[2] is '/' or '\\';
    }

    public static bool HasFile(string path) {
        return Local(path) is { } whole && File.Exists(whole);
    }

    public static bool HasFolder(string path) {
        return Local(path) is { } whole && Directory.Exists(whole);
    }

    /// <summary>Does something with the disk, and stops waiting for it when it takes too long. It isn't stopped itself, because nothing can.</summary>
    public static T Patiently<T>(Func<T> work, T otherwise) {
        Allow();
        var task = Task.Run(work);
        try {
            return task.Wait(s_Patience) ? task.Result : otherwise;
        } catch (AggregateException exception) when (exception.InnerException is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) {
            return otherwise;
        }
    }

    /// <summary>Hands over a file in pieces. Ends where the file ended when it began, however fast it grows, and when the time is over.</summary>
    /// <returns>False when it wasn't read to the end.</returns>
    public static bool Read(string whole, long length, SpanAction use) {
        var start = Stopwatch.GetTimestamp();
        using var stream = new FileStream(whole, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
        var buffer = new byte[(int)Math.Clamp(length, 1, 64 * 1024)];
        while (length > 0) {
            var count = stream.Read(buffer, 0, (int)Math.Min(buffer.Length, length));
            if (count is 0) {
                break;
            }

            use(buffer.AsSpan(0, count));
            length -= count;
            if (length > 0 && Stopwatch.GetElapsedTime(start) > s_Patience) {
                return false;
            }
        }

        return true;
    }

    /// <summary>For the tests, and whoever changes something here.</summary>
    [Conditional("DEBUG")]
    private static void Allow() {
        if (IsForbidden) {
            throw new InvalidOperationException("The disk is asked inside a transaction.");
        }
    }

    public delegate void SpanAction(Span<byte> bytes);

    [SupportedOSPlatform("windows")]
    private static string? Local(string path, string? root, int links) {
        if (Shape(path, root) is not { } whole || !IsFixed(whole[0])) {
            return null;
        }

        // From the top down, so that nothing is asked behind a link that hasn't been looked at.
        for (var at = whole.IndexOf('\\', 3); ; at = whole.IndexOf('\\', at + 1)) {
            var part = at < 0 ? whole : whole[..at];
            FileAttributes attributes;
            try {
                attributes = File.GetAttributes(part);
            } catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException) {
                // There is nothing there, and so nothing behind it either.
                return whole;
            } catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException) {
                return null;
            }

            if (attributes.HasFlag(FileAttributes.ReparsePoint) && LinkOf(part) is { } target) {
                // A disk that is mounted in a folder is named like a device, and is a disk.
                if (!target.StartsWith(@"\\?\Volume{", StringComparison.OrdinalIgnoreCase)) {
                    return links is 0 || Local(target, Path.GetDirectoryName(part), links - 1) is not { } behind ? null : at < 0 ? behind : Local(behind + whole[at..], null, links - 1);
                }
            }

            if (at < 0) {
                return whole;
            }
        }
    }

    private static string? LinkOf(string path) {
        try {
            return new FileInfo(path).LinkTarget;
        } catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) {
            // It says that it is a link and not where to. Nobody follows that.
            return @"\\";
        }
    }

    /// <summary>The whole path when it is X:\ and plain names after it, or null. Doesn't touch the disk.</summary>
    private static string? Shape(string path, string? root) {
        if (path.Length is 0 or > MaxPath || root?.Length > MaxPath) {
            return null;
        }

        path = path.Replace('/', '\\');
        root = root?.Replace('/', '\\');
        // "C:x" is below wherever that drive was last, and a second colon opens another stream of the file, whose name can be a whole letter.
        if (path.StartsWith(@"\\", StringComparison.Ordinal) || path.IndexOf(':') is >= 0 and var colon && (colon is not 1 || !HasDrive(path) || path.IndexOf(':', 2) >= 0) || path.AsSpan().IndexOfAnyInRange('\0', '\x1F') >= 0 || path.AsSpan().ContainsAny("\"<>|*?")) {
            return null;
        }

        if (!HasDrive(path) && (root is null || !HasDrive(root))) {
            return null;
        }

        string whole;
        try {
            whole = Path.TrimEndingDirectorySeparator(root is null ? Path.GetFullPath(path) : Path.GetFullPath(path, root));
        } catch (Exception exception) when (exception is ArgumentException or IOException or NotSupportedException) {
            return null;
        }

        return whole.Length <= MaxPath && HasDrive(whole + '\\') && !whole[2..].Split('\\').Any(IsDevice) ? whole : null;
    }

    /// <summary>NUL, com1.txt and "aux .c" are devices in every folder.</summary>
    private static bool IsDevice(string name) {
        name = name.Split('.', 2)[0].TrimEnd(' ');
        return s_Devices.Contains(name) || name.Length is 4 && (name.StartsWith("COM", StringComparison.OrdinalIgnoreCase) || name.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)) && (char.IsAsciiDigit(name[3]) || name[3] is '¹' or '²' or '³');
    }

    private static bool IsSameRoot(string one, string other) {
        return string.Equals(Path.GetPathRoot(one), Path.GetPathRoot(Path.GetFullPath(other)), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A disk that is built in. A letter can also stand for a folder of another machine, and for another letter that does.</summary>
    [SupportedOSPlatform("windows")]
    private static unsafe bool IsFixed(char drive, int depth = 0) {
        const int length = 1024;
        var target = stackalloc char[length];
        var count = QueryDosDevice($"{drive}:", target, length);
        var name = count is 0 ? "" : new string(target);
        // "subst X: D:\y" makes X another name for a folder.
        if (name.StartsWith(@"\??\", StringComparison.Ordinal)) {
            return depth < 4 && name.Length > 5 && char.IsAsciiLetter(name[4]) && name[5] is ':' && IsFixed(name[4], depth + 1);
        }

        return name.StartsWith(@"\Device\", StringComparison.OrdinalIgnoreCase) && GetDriveType($@"{drive}:\") is FixedDrive;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "QueryDosDeviceW", StringMarshalling = StringMarshalling.Utf16)]
    private static unsafe partial uint QueryDosDevice(string name, char* target, uint length);

    [LibraryImport("kernel32.dll", EntryPoint = "GetDriveTypeW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint GetDriveType(string root);
}
