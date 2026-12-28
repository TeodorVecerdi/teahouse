namespace Teahouse.Tests;

/// <summary>Bells that ring in the same process, and say who was woken.</summary>
internal sealed class FakeBells : IBells {
    public HashSet<string> Hung { get; } = [];
    public List<string> Rung { get; } = [];

    public bool Ring(string name) {
        if (!Hung.Contains(name)) {
            return false;
        }

        Rung.Add(name);
        return true;
    }

    public bool IsHung(string name) {
        return Hung.Contains(name);
    }
}

/// <summary>One session of a test: its process has a board of its own on the shared file, as in life.</summary>
internal sealed class Session(TestHouse house, Database database, Board board, Seat seat, string bell, Room room, string arrival) : IDisposable {
    public Board Board => board;
    public Seat Seat => seat;
    public string Bell => bell;
    public Room Room => room;
    public string Arrival => arrival;

    public Session Named(string name, string agent = "") {
        board.Name(seat, agent, name, house.Now);
        return this;
    }

    /// <summary>In a turn, as whoever writes and reads is.</summary>
    public Session AtWork(bool isPersons = false) {
        board.Turn(seat, "", true, house.Now, isPersons);
        return this;
    }

    public Session Idle() {
        board.Turn(seat, "", false, house.Now);
        return this;
    }

    public Post Say(string body, string agent = "", string? kind = null, string[]? to = null, string? room = null, long? reply = null, string[]? files = null, string? when = null) {
        return SayWithNote(body, agent, kind, to, room, reply, files, when).Post;
    }

    public (Post Post, string? Note) SayWithNote(string body, string agent = "", string? kind = null, string[]? to = null, string? room = null, long? reply = null, string[]? files = null, string? when = null) {
        // A quarter of a minute apart, so that only the tests about haste meet the limit.
        house.Now += 15_000;
        return board.Post(seat, agent, new Draft(body, kind, to, room, reply, files, when), house.Now);
    }

    public Post SayAsPerson(string body, string[]? to = null, string? room = null, long? reply = null) {
        return board.PostAsPerson(seat, new Draft(body, null, to, room, reply), house.Now += 15_000).Post;
    }

    public (Post Post, string? Note) SayAbout(string body, params string[] about) {
        return board.Post(seat, "", new Draft(body, "fact", About: about), house.Now += 15_000);
    }

    public Reach Reach(string body, string[]? to = null, string? room = null) {
        return board.PostAsPerson(seat, new Draft(body, null, to, room), house.Now += 15_000).Reach;
    }

    /// <param name="hasLeft">It can't be woken again, as a workflow's agent can't.</param>
    public void Sleep(string agent, bool hasLeft = false) {
        board.Sleep(seat, agent, house.Now, hasLeft);
    }

    public void Quiet(bool isOn = true, string agent = "") {
        board.Quiet(seat, agent, isOn, house.Now);
    }

    public string Arrive(string agent, string? task = null, string? words = null) {
        return board.Arrive(seat, agent, task, null, house.Now, words);
    }

    public void Step(string agent = "", int times = 1, string[]? touched = null) {
        for (var i = 0; i < times; i++) {
            board.Step(seat, agent, house.Now += 1000, touched);
        }
    }

    public List<Event> Collect() {
        return board.Collect(seat, house.Now);
    }

    /// <summary>What was delivered to one agent now, and carried.</summary>
    public string Delivered(string agent = "") {
        var texts = new List<string>();
        foreach (var item in Collect().Where(static item => item.Name is "deliver")) {
            if ((item.Agent ?? "") == agent) {
                texts.Add(item.Text!);
            }

            board.Carried(item.Delivery!.Value, house.Now);
        }

        return string.Join('\n', texts);
    }

    /// <summary>The room somebody is in now.</summary>
    public string RoomOf(string agent = "") {
        return board.FindRoom(board.ViewerOf(seat, agent), null).Name;
    }

    public string Refusal(Action<Session> action) {
        return Assert.Throws<Refusal>(() => action(this))!.Message;
    }

    /// <summary>The process ends with a word, or without one.</summary>
    public void End(bool isSudden = false) {
        house.Bells.Hung.Remove(bell);
        if (!isSudden) {
            board.Leave(seat, house.Now);
        }
    }

    public void Dispose() {
        database.Dispose();
    }
}

/// <summary>A teahouse in a folder of its own, with a clock that only moves when it is told to.</summary>
internal sealed class TestHouse : IDisposable {
    private readonly List<IDisposable> m_Open = [];
    private int m_Count;

    public string Folder { get; } = Directory.CreateTempSubdirectory("tea-").FullName;
    public string File => Path.Combine(Folder, "home", "teahouse.db");
    public FakeBells Bells { get; } = new();
    public long Now { get; set; } = new DateTimeOffset(2026, 12, 27, 20, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();

    public string Project(string name) {
        return Directory.CreateDirectory(Path.Combine(Folder, name)).FullName;
    }

    /// <param name="keeps">For how many days the engine keeps the record of a session, when the mod says so.</param>
    public Session Open(string project = "engine", string? session = null, bool isInteractive = false, string? person = "Teodor", bool isOpen = false, int? keeps = null) {
        var database = new Database(File);
        m_Open.Add(database);
        var board = new Board(database, Bells);
        var bell = $"bell{++m_Count}";
        Bells.Hung.Add(bell);
        var (seat, room, arrival) = board.Open(session ?? $"session{m_Count}", Project(project), "opus", isInteractive, person, bell, Now, keeps);
        if (isOpen) {
            room = board.Change(seat, false, null);
        }

        return new Session(this, database, board, seat, bell, room, arrival);
    }

    public Database Look() {
        var database = new Database(File);
        m_Open.Add(database);
        return database;
    }

    public void Dispose() {
        m_Open.ForEach(static open => open.Dispose());
        Directory.Delete(Folder, true);
    }
}
