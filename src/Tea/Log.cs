namespace Teahouse;

/// <summary><c>tea.log</c>. Says what broke and never what somebody wrote.</summary>
internal static class Log {
    private const long MaxLength = 1024 * 1024;

    public static string Path => System.IO.Path.Combine(Database.Home, "tea.log");

    public static void Write(Exception exception) {
        Write(exception.ToString());
    }

    public static void Write(string text) {
        try {
            Directory.CreateDirectory(Database.Home);
            if (new FileInfo(Path) is { Exists: true, Length: > MaxLength }) {
                File.Move(Path, Path + ".old", true);
            }

            using var stream = new FileStream(Path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
            stream.Write(System.Text.Encoding.UTF8.GetBytes($"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff} [{Environment.ProcessId}] {text.ReplaceLineEndings("\n    ")}\n"));
        } catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) {
            // A log that can't be written is no reason to stop anybody's work.
        }
    }
}
