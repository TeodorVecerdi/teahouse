namespace Teahouse;

public sealed partial class Board {
    /// <summary>What stands in place of a post that the person has taken away. The post itself stays, because others have answered it.</summary>
    public const string Forgotten = "(taken away by the person)";

    /// <summary>
    /// Takes the text of a post away for good: a key that the mask didn't know. Not only from what is shown, but from the pages of the file, the index of the search and the journal.
    /// </summary>
    /// <returns>False when the journal couldn't be emptied, because somebody is reading.</returns>
    public bool Forget(long id) {
        var body = database.Text("select body from posts where id = $1", id) ?? throw new Refusal($"There is no post {id}.");
        // Pages and cells that are given up are written over, by this connection and in the index.
        database.Text("pragma secure_delete = on");
        database.Run("insert into words(words, rank) values ('secure-delete', 1)");
        database.Write(() => {
            if (body != Forgotten) {
                database.Run("insert into words(words, rowid, body) values ('delete', $1, $2)", id, body);
                database.Run("update posts set body = $2, cue = null, kind = 'say' where id = $1", id, Forgotten);
                database.Run("insert into words(rowid, body) values ($1, $2)", id, Forgotten);
            }

            database.Run("delete from files where post = $1", id);
        });
        // Before anything that may have to wait: afterwards nobody knows any more which they were.
        Pictures.Forget(body, name => database.Number("select exists (select 1 from posts where instr(body, $1) > 0)", name) is 1);
        // The words of all posts are kept in heaps that are put together now and then. This is now.
        database.Run("insert into words(words) values ('optimize')");
        try {
            // A row that was moved from page to page, before anybody thought of forgetting it, may have left a copy in the gaps. This writes the whole file anew.
            database.Run("vacuum");
        } catch (Microsoft.Data.Sqlite.SqliteException exception) when (exception.SqliteErrorCode is 5 or 6) {
            return false;
        }

        // Each try would wait as long as a writer does, and whoever reads may go on for minutes.
        var patience = database.Number("pragma busy_timeout");
        database.Text("pragma busy_timeout = 100");
        try {
            for (var attempt = 0; attempt < 20; attempt++) {
                if (database.Number("pragma wal_checkpoint(truncate)") is 0) {
                    return true;
                }
            }

            return false;
        } finally {
            database.Text($"pragma busy_timeout = {patience}");
        }
    }
}
