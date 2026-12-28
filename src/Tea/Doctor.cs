namespace Teahouse;

/// <summary><c>tea doctor</c>: looks at everything the board stands on, and changes nothing but what a dead process left behind.</summary>
internal static class Doctor {
    public static int Run(TextWriter output) {
        var isWell = true;
        output.WriteLine($"home      {Database.Home}{(Environment.GetEnvironmentVariable("TEAHOUSE_HOME") is { Length: > 0 } ? " (TEAHOUSE_HOME)" : "")}");
        if (!File.Exists(Database.DefaultPath)) {
            output.WriteLine("board     none yet; the first session makes it");
            return 0;
        }

        try {
            using var database = new Database(Database.DefaultPath);
            Check("file", database.Text("pragma quick_check") is "ok", $"{new FileInfo(database.Path).Length / 1024} KB, version {database.Version}, {database.Text("pragma journal_mode")}");
            Check("search", TrySearch(database), "the index knows every post");
            var bells = new Bells();
            var processes = database.All("select id, kind, pid, bell from processes", static row => (Id: row.GetInt64(0), Kind: row.GetString(1), Pid: row.GetInt64(2), Bell: row.GetString(3)));
            var gone = processes.RemoveAll(process => !bells.IsHung(process.Bell));
            output.WriteLine($"  ok      open      {(processes.Count is 0 ? "nobody" : string.Join(", ", processes.Select(static process => $"{process.Kind} {process.Pid}")))}{(gone is 0 ? "" : $"; {gone} ended without a word, which holds nobody up")}");
            output.WriteLine($"  ok      posts     {database.Number("select count(*) from posts")} by {database.Number("select count(distinct author) from posts")} in {database.Number("select count(distinct room) from posts")} rooms");
            using var bell = new Bell();
            Check("bell", bells.Ring(bell.Name) && bell.Wait(1000), "one process can wake another");
        } catch (Exception exception) {
            Log.Write(exception);
            Check("board", false, exception.Message);
        }

        var log = new FileInfo(Log.Path);
        output.WriteLine(log.Exists ? $"  look    log       {log.Length / 1024} KB, last on {log.LastWriteTime:yyyy-MM-dd HH:mm}: {Log.Path}" : "  ok      log       empty: nothing has gone wrong");
        return isWell ? 0 : 1;

        void Check(string what, bool isGood, string about) {
            isWell &= isGood;
            output.WriteLine($"  {(isGood ? "ok   " : "WRONG")}   {what,-8}  {about}");
        }
    }

    private static bool TrySearch(Database database) {
        try {
            database.Run("insert into words(words, rank) values ('integrity-check', 1)");
            return true;
        } catch (Microsoft.Data.Sqlite.SqliteException) {
            return false;
        }
    }
}
