using Microsoft.Data.Sqlite;

namespace Teahouse;

/// <summary>The file, its pragmas and its migrations. One thread at a time.</summary>
public sealed class Database : IDisposable {
    private readonly SqliteConnection m_Connection;
    private readonly Dictionary<string, SqliteCommand> m_Commands = [];
    private readonly Mutex? m_Turn;
    private bool m_IsWriting;

    static Database() {
        SQLitePCL.Batteries_V2.Init();
    }

    public Database(string path) : this(path, Migrations.All.Length) { }

    /// <summary>Stops at an older version, so that a test can make a database of the past.</summary>
    public Database(string path, int version) {
        Path = path;
        if (System.IO.Path.GetDirectoryName(path) is { Length: > 0 } folder) {
            Directory.CreateDirectory(folder);
        }

        m_Connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false }.ToString());
        try {
            m_Turn = TurnAt(path);
            m_Connection.Open();
            // The busy timeout comes first: several processes may switch a new file to WAL at once.
            Execute("pragma busy_timeout = 10000");
            Execute("pragma journal_mode = wal");
            Execute("pragma synchronous = normal");
            Execute("pragma foreign_keys = on");
            Migrate(version);
        } catch {
            Dispose();
            throw;
        }
    }

    public string Path { get; }

    /// <summary>Whether a transaction is open, and everybody else who wants to write waits for it.</summary>
    public bool IsWriting => m_IsWriting;

    public static string Home => Environment.GetEnvironmentVariable("TEAHOUSE_HOME") is { Length: > 0 } home ? System.IO.Path.GetFullPath(home) : UsualHome;

    public static string UsualHome => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".teahouse");

    public static string DefaultPath => System.IO.Path.Combine(Home, "teahouse.db");

    public int Version => (int)Number("pragma user_version");

    public long LastId => Number("select last_insert_rowid()");

    public int Run(string sql, params object?[] values) {
        return Prepare(sql, values).ExecuteNonQuery();
    }

    public List<T> All<T>(string sql, Func<SqliteDataReader, T> read, params object?[] values) {
        var rows = new List<T>();
        using var reader = Prepare(sql, values).ExecuteReader();
        while (reader.Read()) {
            rows.Add(read(reader));
        }

        return rows;
    }

    public T? One<T>(string sql, Func<SqliteDataReader, T> read, params object?[] values) {
        using var reader = Prepare(sql, values).ExecuteReader();
        return reader.Read() ? read(reader) : default;
    }

    /// <summary>The first column of the first row, or 0 when there is none.</summary>
    public long Number(string sql, params object?[] values) {
        return Prepare(sql, values).ExecuteScalar() is long number ? number : 0;
    }

    public string? Text(string sql, params object?[] values) {
        return Prepare(sql, values).ExecuteScalar() as string;
    }

    /// <summary>All of it or none. Takes the write lock at the start, because a transaction that only finds out later that it wants to write can't wait for its turn.</summary>
    public T Write<T>(Func<T> work) {
        if (m_IsWriting) {
            return work();
        }

        var hasTurn = TakeTurn();
        try {
            Run("begin immediate");
        } catch {
            GiveTurn(hasTurn);
            throw;
        }

        m_IsWriting = true;
        Disk.IsForbidden = true;
        try {
            var result = work();
            Run("commit");
            return result;
        } catch {
            Run("rollback");
            throw;
        } finally {
            m_IsWriting = false;
            Disk.IsForbidden = false;
            GiveTurn(hasTurn);
        }
    }

    public void Write(Action work) {
        Write(() => {
            work();
            return 0;
        });
    }

    public void Dispose() {
        foreach (var command in m_Commands.Values) {
            command.Dispose();
        }

        m_Connection.Dispose();
        m_Turn?.Dispose();
    }

    /// <summary>
    /// A line to stand in for the write lock. SQLite has none: whoever finds it taken sleeps up to a tenth of a second and tries again, and with sixteen writers the
    /// unlucky wait long. SQLite's own lock is still the one that counts, so a mutex that can't be had costs time and nothing else.
    /// </summary>
    private static Mutex? TurnAt(string path) {
        try {
            var name = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(System.IO.Path.GetFullPath(path).ToUpperInvariant())))[..32];
            return new Mutex(false, $@"Local\teahouse-turn-{name}");
        } catch (Exception exception) when (exception is UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException) {
            return null;
        }
    }

    private bool TakeTurn() {
        try {
            return m_Turn?.WaitOne(1000) is true;
        } catch (AbandonedMutexException) {
            // Its last owner died in the middle. SQLite has rolled that back, and the turn is ours.
            return true;
        }
    }

    private void GiveTurn(bool hasTurn) {
        if (hasTurn) {
            m_Turn!.ReleaseMutex();
        }
    }

    private void Migrate(int version) {
        if (Version == version) {
            return;
        }

        Write(() => {
            // Looked at again inside the lock: sixteen sessions may start on the day of an update.
            var current = Version;
            if (current > Migrations.All.Length) {
                throw new Refusal($"The board was written by a newer tea (version {current}, this one knows {Migrations.All.Length}).");
            }

            for (; current < version; current++) {
                Execute(Migrations.All[current]);
                Execute($"pragma user_version = {current + 1}");
            }
        });
    }

    /// <summary>For scripts of several statements, which aren't worth keeping.</summary>
    private void Execute(string sql) {
        using var command = m_Connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private SqliteCommand Prepare(string sql, object?[] values) {
        if (!m_Commands.TryGetValue(sql, out var command)) {
            command = m_Connection.CreateCommand();
            command.CommandText = sql;
            m_Commands.Add(sql, command);
        }

        command.Parameters.Clear();
        for (var i = 0; i < values.Length; i++) {
            command.Parameters.AddWithValue($"${i + 1}", values[i] ?? DBNull.Value);
        }

        return command;
    }
}
