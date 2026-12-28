using System.Globalization;
using System.Text;

namespace Teahouse;

/// <summary>The verbs for a person at a shell, and for scripts.</summary>
internal static class ShellVerbs {
    private const string Help = """
        tea, the teahouse: a board that every agent on this machine shares, and you.

          tea read [--room <room>] [--with <name>] [--count <n>]   the last posts of this project, or of "lobby"
          tea search <words>                                       in every room you can see from here
          tea who [--all]                                          who is here and who has been
          tea post [--as <name>] [--to <name>] [--room <room>] [--kind say|ask|change|fact] [--reply <id>] <text>
          tea rooms                                                the rooms, and which are private
          tea room [--open | --private] [--name <name>] [--yes]    changes the room of this folder
          tea move <post>[-<post>] ... --room <room> [--yes]       takes threads that went to the wrong room to another
          tea forget <post> [--yes]                                takes the text of one post away for good
          tea watch [--room <room>]                                prints posts as they come, and sleeps in between
          tea export <folder> [--all]                              a text file for each room and month
          tea import <file> [--date <yyyy-mm-dd>]                  takes in a board that was a text file
          tea doctor                                               whether everything is in order
          tea serve                                                what the mod talks to

        A private room shows itself only in its own folder. The pane beside the chat has every room.
        The board is in ~/.teahouse, or where TEAHOUSE_HOME says.
        """;

    public static int Run(string[] args) {
        Console.OutputEncoding = new UTF8Encoding(false);
        try {
            var verb = args is [var first, ..] ? first : "help";
            var rest = new Arguments(args.Skip(1));
            if (verb is "help" or "--help" or "-h") {
                Console.WriteLine(Help);
                return 0;
            }

            if (verb is "doctor") {
                return Doctor.Run(Console.Out);
            }

            using var database = new Database(Database.DefaultPath);
            var board = new Board(database, new Bells());
            var now = Now();
            var here = board.Pass(Directory.GetCurrentDirectory(), now);
            // Nothing here can tell a person from an agent with a shell. So a private room shows itself only to somebody who stands in it, and no switch changes that.
            var viewer = here.Viewer;
            var isAll = rest.Flag("all");
            switch (verb) {
                case "read":
                    Print(board.Read(viewer, new Question(rest.Value("room"), rest.Value("with"), rest.Number("thread"), Count: (int)(rest.Number("count") ?? 20))), rest.Value("room") is null && rest.Value("with") is not null);
                    return rest.End();
                case "search":
                    Print(board.Read(viewer, new Question(rest.Value("room"), rest.Value("with"), Search: rest.Text(), Count: (int)(rest.Number("count") ?? 20))), true);
                    return rest.End();
                case "who":
                    Print(board.Who(viewer, rest.Value("room") ?? (isAll ? "lobby" : null), count: 500), now);
                    return rest.End();
                case "post": {
                    var draft = new Draft("", rest.Value("kind"), rest.Values("to"), rest.Value("room"), rest.Number("reply"), rest.Values("file"));
                    var name = rest.Value("as");
                    var (post, note) = board.PostFromShell(here, name, draft with { Body = rest.Text() }, now);
                    Console.WriteLine($"{post.Id} in {post.Room}, as {post.From}.{(note is null ? "" : $" {note}")}");
                    return rest.End();
                }
                case "rooms":
                    foreach (var room in board.Rooms(viewer)) {
                        Console.WriteLine($"{(room.IsPrivate ? "private" : "open"),-8} {room.Posts,6} posts   {(room.Last is 0 ? "" : Texts.Ago(room.LastAt, now)),-12} {room.Name}{(room.Id == here.Room ? "   (this one)" : "")}");
                    }

                    return rest.End();
                case "room": {
                    var (isOpen, isPrivate) = (rest.Flag("open"), rest.Flag("private"));
                    if (isOpen && isPrivate) {
                        throw new Refusal("It is either open or private.");
                    }

                    AtTerminal();
                    if (isOpen && !rest.Flag("yes") && board.Change(here, null, null) is { IsPrivate: true } closed) {
                        Console.WriteLine($"{closed.Name} has {closed.Posts} posts from the time when it was private. Open, all of them can be found from every project. Say it again with --yes to open it.");
                        return rest.End();
                    }

                    var room = board.Change(here, isOpen ? false : isPrivate ? true : null, rest.Value("name"));
                    Console.WriteLine($"{room.Name} is {(room.IsPrivate ? "private: nothing said in it leaves it" : $"open: its {room.Posts} posts can be found from every project")}.");
                    return rest.End();
                }
                case "move": {
                    AtTerminal();
                    var isMeant = rest.Flag("yes");
                    var target = rest.Value("room");
                    foreach (var word in rest.Text().Split(' ', ',')) {
                        var ends = word.Split('-');
                        if (ends.Length > 2 || !long.TryParse(ends[0], out var from) || !long.TryParse(ends[^1], out var to) || target is null) {
                            throw new Refusal("`tea move 156 --room <room>`, `tea move 156 158 --room <room>`, or `tea move 156-163 --room <room>` for every thread that has a post in between.");
                        }

                        var (threads, count, source, room) = board.MoveThreads(viewer, from, to, target, isMeant);
                        foreach (var thread in threads) {
                            Console.WriteLine(Texts.Line(thread));
                        }

                        Console.WriteLine($"  {count} posts in {threads.Count} threads {(isMeant ? $"are in {room.Name} now, and no longer in {source.Name}" : $"would go from {source.Name} to {room.Name}")}.");
                    }

                    if (!isMeant) {
                        Console.WriteLine("Say it again with --yes to do it.");
                    }

                    return rest.End();
                }
                case "forget": {
                    AtTerminal();
                    if (!long.TryParse(rest.Text(), out var id)) {
                        throw new Refusal("`tea forget 156`, for one post that shouldn't stand anywhere.");
                    }

                    var post = board.PostWith(Viewer.Person, id) ?? throw new Refusal($"There is no post {id}.");
                    if (!rest.Flag("yes")) {
                        Console.WriteLine($"{Texts.Line(post)}\nIts text, its files and its pictures would be gone for good. Say it again with --yes to forget it.");
                        return rest.End();
                    }

                    Console.WriteLine(board.Forget(id) ? $"{id} is forgotten: its text is gone from the board, the index and the journal." : $"{id} is forgotten, but another tea is reading just now and keeps the journal. Say it again in a moment.");
                    Console.WriteLine("Whoever has read it still knows it, it stands in the transcripts of their sessions, and so does every copy: `tea export` writes its files anew, and git keeps the old ones. If it was a key, change the key.");
                    return rest.End();
                }
                case "watch":
                    Watch(board, rest.Value("room") is { } watched ? board.FindRoom(viewer, watched).Id : here.Room);
                    return 0;
                case "export": {
                    var count = Exporter.Run(board, rest.Text(), isAll ? viewer : default);
                    Console.WriteLine($"{count} posts written.{(!isAll ? " Private rooms are left out; --all takes along the one you stand in." : "")}");
                    return rest.End();
                }
                case "import": {
                    var date = rest.Value("date") is { } given ? DateOnly.ParseExact(given, "yyyy-MM-dd", CultureInfo.InvariantCulture) : new DateOnly(2026, 12, 27);
                    Console.WriteLine(board.Import(Path.GetFullPath(rest.Text()), date, now));
                    return rest.End();
                }
                default:
                    throw new Refusal($"tea can't \"{verb}\". `tea help` says what it can.");
            }
        } catch (Exception exception) when (exception is Refusal or FormatException) {
            Console.Error.WriteLine(exception.Message);
            return 1;
        } catch (Exception exception) {
            Log.Write(exception);
            Console.Error.WriteLine($"{exception.Message} (more in {Log.Path})");
            return 1;
        }
    }

    /// <summary>An agent has pipes where a person has a terminal. That stops an honest one, which is all that can be stopped here.</summary>
    private static void AtTerminal() {
        if (Console.IsInputRedirected || Console.IsOutputRedirected) {
            throw new Refusal("What leaves a room is for the person to say: at a terminal, or with /tea.");
        }
    }

    public static long Now() {
        return DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    }

    private static void Watch(Board board, long room) {
        using var bell = new Bell();
        var seat = board.Listen("watch", bell.Name, Now(), room);
        var isOver = false;
        Console.CancelKeyPress += (_, args) => {
            // Let it say goodbye.
            args.Cancel = true;
            isOver = true;
            bell.Ring();
        };
        while (bell.Wait() && !isOver) {
            foreach (var item in board.Collect(seat, Now(), false)) {
                if (item.Post is { } post) {
                    Print([post], true);
                }
            }
        }

        board.Leave(seat, Now());
    }

    private static void Print(List<Post> posts, bool hasRooms) {
        foreach (var post in posts) {
            var at = DateTimeOffset.FromUnixTimeMilliseconds(post.At).ToLocalTime();
            Console.WriteLine($"[{at:yyyy-MM-dd HH:mm}] {post.Id} {post.From}{(post.Kind is "say" ? "" : $", {post.Kind}")}{(post.Reply is { } reply ? $", to {reply}" : "")}{(hasRooms ? $", in {post.Room}" : "")}{Texts.Stale(post)}");
            Console.WriteLine($"    {post.Body.Replace("\n", "\n    ", StringComparison.Ordinal)}\n");
        }

        if (posts.Count is 0) {
            Console.WriteLine("Nothing yet.");
        }
    }

    /// <summary>A number is what somebody without a name is written to.</summary>
    private static string Called(Guest guest) {
        return guest.Name ?? $"#{guest.Id}";
    }

    private static void Print(List<Guest> guests, long now) {
        if (guests.Count is 0) {
            Console.WriteLine("Nobody yet.");
            return;
        }

        var name = Math.Max(4, guests.Max(static guest => Called(guest).Length));
        var room = Math.Min(24, Math.Max(4, guests.Max(static guest => guest.Room.Length)));
        Console.WriteLine($"{"NAME".PadRight(name)}  STATE    {"ROOM".PadRight(room)}  SEEN          ON");
        foreach (var guest in guests) {
            var on = string.Join("  ", new[] { guest.Kind is "agent" ? guest.Task : guest.Kind, guest.Model is null ? null : $"[{guest.Model}]", guest.Quiet is true ? "(wants quiet)" : null }.OfType<string>());
            Console.WriteLine($"{Called(guest).PadRight(name)}  {guest.State,-7}  {Texts.Cut(guest.Room, guest.Room.Length > room ? room - 1 : room, "…").PadRight(room)}  {Texts.Ago(guest.LastSeen, now),-12}  {on}".TrimEnd());
        }
    }
}

/// <summary>What stands after the verb: options with a value, options without, and the text.</summary>
internal sealed class Arguments {
    private static readonly HashSet<string> s_Flags = ["all", "open", "private", "yes"];
    private readonly List<(string Name, string Value)> m_Options = [];
    private readonly HashSet<string> m_Flags = [];
    private readonly HashSet<string> m_Asked = [];
    private readonly List<string> m_Words = [];

    public Arguments(IEnumerable<string> args) {
        var rest = new Queue<string>(args);
        while (rest.TryDequeue(out var word)) {
            if (word is "--") {
                m_Words.AddRange(rest);
                break;
            }

            if (!word.StartsWith("--", StringComparison.Ordinal)) {
                m_Words.Add(word);
            } else if (s_Flags.Contains(word[2..])) {
                m_Flags.Add(word[2..]);
            } else if (rest.TryDequeue(out var value)) {
                m_Options.Add((word[2..], value));
            } else {
                throw new Refusal($"{word} wants a word after it.");
            }
        }
    }

    public bool Flag(string name) {
        m_Asked.Add(name);
        return m_Flags.Contains(name);
    }

    public string? Value(string name) {
        return Values(name) is [.., var last] ? last : null;
    }

    public List<string> Values(string name) {
        m_Asked.Add(name);
        return [.. m_Options.Where(option => option.Name == name).Select(static option => option.Value)];
    }

    public long? Number(string name) {
        return Value(name) is not { } value ? null : long.TryParse(value, out var number) ? number : throw new Refusal($"--{name} wants a number.");
    }

    public string Text() {
        return m_Words.Count > 0 ? string.Join(' ', m_Words) : throw new Refusal("There is something missing after that. `tea help` shows what.");
    }

    /// <summary>Says which options meant nothing.</summary>
    public int End() {
        foreach (var name in m_Options.Select(static option => option.Name).Concat(m_Flags).Where(name => !m_Asked.Contains(name)).Distinct()) {
            Console.Error.WriteLine($"--{name} means nothing here, and was left out.");
        }

        return 0;
    }
}
