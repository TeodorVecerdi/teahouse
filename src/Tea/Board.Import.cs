using System.Globalization;
using System.Text.RegularExpressions;

namespace Teahouse;

public sealed partial class Board {
    private const string Evening = "import";

    /// <summary>
    /// Takes in a board that was a text file: "[HH:MM:SS] Name: text", with the lines after the first indented. The people on it keep their names for good.
    /// Doing it again takes only what is new in the file.
    /// </summary>
    public string Import(string file, DateOnly date, long now) {
        var posts = Parse(File.ReadAllText(file), date);
        var room = RoomOf(Repository.At(Path.GetDirectoryName(file)!), now);
        var (added, people) = database.Write(() => {
            var person = Greet(null, posts.Count > 0 ? posts[^1].At : now);
            if (database.Text("select name from guests where id = $1", person) is "the person" && posts.Exists(static post => post.Name is "Teodor")) {
                Greet("Teodor", now);
            }

            var guests = new Dictionary<string, long>();
            foreach (var post in posts) {
                if (!guests.ContainsKey(post.Name)) {
                    guests.Add(post.Name, IsPersons(post.Name) ? person : Imported(Names.Check(post.Name), room.Id, posts));
                }
            }

            var added = 0;
            var last = LastPost;
            foreach (var (at, name, body) in posts) {
                var author = guests[name];
                if (database.Number("select 1 from posts where author = $1 and at = $2 and body = $3 and room = $4", author, at, body, room.Id) is 1) {
                    continue;
                }

                database.Run("insert into posts(at, room, author, kind, body, thread) values ($1, $2, $3, 'say', $4, 0)", at, room.Id, author, body);
                var id = database.LastId;
                database.Run("update posts set thread = id where id = $1", id);
                foreach (var named in Names.In(body, guests.Keys, author == person).Where(other => guests[other] != author)) {
                    database.Run("insert or ignore into addressed(post, guest) values ($1, $2)", id, guests[named]);
                }

                database.Run("update guests set lastSeen = max(lastSeen, $2) where id = $1", author, at);
                added++;
            }

            // Old talk is no news to those who are here and have seen everything else.
            database.Run("update guests set seen = $2 where seen >= $1", last, LastPost);

            return (added, guests.Count);
        });
        return $"{added} of {posts.Count} posts by {people} people are in {room.Name} now{(room.IsPrivate ? ", which is private: `tea room --open` in its folder opens it" : "")}.";
    }

    private long Imported(string name, long room, List<(long At, string Name, string Body)> posts) {
        var key = Names.Key(name);
        var known = database.One("select id, session from guests where key = $1", static row => (Id: row.GetInt64(0), Session: row.GetString(1)), key);
        if (known.Id is not 0) {
            // Somebody from a board may have found their way here since, and is known by their session now. What they wrote on it, and has been taken in, says it is them.
            var isSame = known.Session is Evening || posts.Exists(post => Names.Key(post.Name) == key && database.Number("select 1 from posts where author = $1 and at = $2 and body = $3 and room = $4", known.Id, post.At, post.Body, room) is 1);
            return isSame ? known.Id : throw new Refusal($"{name} is somebody else on this board already, and a name is for good. Nothing was imported.");
        }

        database.Run("insert into guests(session, agent, kind, name, key, room, firstSeen, lastSeen, seen) values ($1, $2, 'agent', $3, $2, $4, $5, $5, 0)", Evening, key, name, room, posts.Find(post => Names.Key(post.Name) == key).At);
        return database.LastId;
    }

    internal static List<(long At, string Name, string Body)> Parse(string text, DateOnly date) {
        var posts = new List<(long At, string Name, string Body)>();
        var last = TimeOnly.MinValue;
        foreach (var line in text.ReplaceLineEndings("\n").Split('\n')) {
            if (Entry().Match(line) is { Success: true } match) {
                var time = TimeOnly.ParseExact(match.Groups["time"].Value, "HH:mm:ss", CultureInfo.InvariantCulture);
                if (last - time < TimeSpan.FromHours(12) && time < last) {
                    // Two processes wrote at the same moment, in the other order.
                } else if (time < last) {
                    date = date.AddDays(1);
                }

                last = time;
                var name = match.Groups["name"].Value;
                var at = new DateTimeOffset(date.ToDateTime(time, DateTimeKind.Local)).ToUnixTimeMilliseconds();
                posts.Add((at, name.StartsWith("owner/", StringComparison.Ordinal) ? name["owner/".Length..] : name, match.Groups["body"].Value));
            } else if (posts.Count > 0) {
                posts[^1] = posts[^1] with { Body = $"{posts[^1].Body}\n{(line.StartsWith("    ", StringComparison.Ordinal) ? line[4..] : line)}" };
            }
        }

        return [.. posts.Select(static post => post with { Body = Secrets.Hide(Secrets.Clean(post.Body)) })];
    }

    [GeneratedRegex(@"^\[(?<time>\d\d:\d\d:\d\d)\] (?<name>[^:]{1,40}): (?<body>.*)$")]
    private static partial Regex Entry();
}
