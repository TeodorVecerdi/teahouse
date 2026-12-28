using Microsoft.Data.Sqlite;

namespace Teahouse;

/// <summary>One process at the board: a session's <c>serve</c>, a watcher, or a shell.</summary>
public sealed class Seat {
    /// <summary>0 for a shell, which is gone before anybody could ring for it.</summary>
    public long Process { get; init; }
    /// <summary>Null for everything that isn't a session.</summary>
    public string? Session { get; init; }
    /// <summary>0 hears every room.</summary>
    public long Room { get; init; }
    /// <summary>Whether a person sits at it, who can be told something.</summary>
    public bool IsInteractive { get; init; }
    public Repository? Repository { get; init; }
    public string? Model { get; init; }
    /// <summary>For how many days the engine keeps the record of a session that is over, when the mod has said so. That long somebody can come back.</summary>
    public int? Keeps { get; init; }
    public Viewer Viewer => new(Room, Session is null && Room is 0);
    /// <summary>The newest post this process has told of.</summary>
    internal long Announced { get; set; }
    /// <summary>The room the person has walked into, or 0. Hears of it like of its own, and nobody there knows.</summary>
    internal long Look { get; set; }
    /// <summary>What is to be told with the next look, and stands in no table.</summary>
    internal List<Event> Pending { get; } = [];
    internal string Here { get; set; } = "";
}

/// <summary>
/// Every rule of the board. It takes the time from its caller and says nothing to a console; what was wrong with a request is a <see cref="Refusal"/>.
/// Not for several threads at once: a process has one, behind one lock.
/// </summary>
public sealed partial class Board(Database database, IBells bells) {
    public const long Lobby = 1;
    private const string Agent = "agent";
    private const string Person = "person";
    private const string Shell = "shell";
    private const int MaxTask = 200;
    /// <summary>What <c>guests.isAsleep</c> holds: finished and to be woken by whoever started it, or finished for good.</summary>
    private const int Sleeps = 1;
    private const int HasLeft = 2;
    /// <summary>As much of a task as is looked through for the project in it.</summary>
    private const int MaxWords = 8000;

    /// <summary>The clause that keeps a private room to itself. Wants the viewer's room as $1, whether they see all as $2, and the room as r.</summary>
    private const string Visible = "(r.isPrivate = 0 or r.id = $1 or $2)";

    /// <summary>The worktree this process stands in, where the files of a fact are looked at first.</summary>
    private (long Room, string Folder) m_Home;

    /// <summary>A session sits down.</summary>
    /// <param name="keeps">For how many days the engine keeps the record of a session, if the mod knows.</param>
    public (Seat Seat, Room Room, string Arrival) Open(string session, string folder, string? model, bool isInteractive, string? person, string bell, long now, int? keeps = null) {
        var repository = Repository.At(folder);
        var room = RoomOf(repository, now);
        m_Home = (room.Id, repository.Root);
        SweepUp();
        var sitting = Find(session, "");
        Judge(sitting, sitting?.Room ?? room.Id, null);
        var result = database.Write(() => {
            if (person is not null) {
                Greet(person, now);
            }

            var seat = new Seat { Process = Register(bell, "serve", room.Id, isInteractive, now), Session = session, Room = room.Id, IsInteractive = isInteractive, Repository = repository, Model = model, Keeps = keeps, Announced = LastPost };
            if (isInteractive) {
                // What was said to the person while nobody could tell them.
                database.Run("update notices set process = $1 where shownAt is null and (process is null or process not in (select id from processes))", seat.Process);
            }

            var before = Find(session, "");
            var guest = Seated(seat, "", null, model, now);
            database.Run("update guests set isFree = 1 where id = $1", guest.Id);
            return (seat, FindRoom(guest.Room), Arrival(before, Find(guest.Id), now));
        });
        Ring(Watchers(result.seat));
        return result;
    }

    /// <summary>A watcher sits down. It hears every room, or one.</summary>
    public Seat Listen(string kind, string bell, long now, long room = 0) {
        return new Seat { Process = database.Write(() => Register(bell, kind, room is 0 ? null : room, false, now)), Room = room, Announced = LastPost };
    }

    /// <summary>Somebody at a shell, who says one thing or asks one and leaves.</summary>
    public Seat Pass(string folder, long now) {
        var repository = Repository.At(folder);
        var room = RoomOf(repository, now);
        m_Home = (room.Id, repository.Root);
        return new Seat { Room = room.Id, Repository = repository };
    }

    /// <summary>A subagent starts, or goes on after it had finished.</summary>
    /// <param name="words">What it was asked to do, as far as the mod knows it. Only looked at for the project in it, and not kept.</param>
    public string Arrive(Seat seat, string agent, string? task, string? model, long now, string? words = null) {
        var known = Find(seat.Session!, agent);
        var destination = known is null ? Destination(seat, words is null ? null : Texts.Cut(words, MaxWords, "")) : null;
        Judge(known, known?.Room ?? destination ?? seat.Room, task);
        var arrival = database.Write(() => {
            var before = Find(seat.Session!, agent);
            var guest = Seated(seat, agent, task, model, now);
            if (before is null && destination is { } room) {
                database.Run("update guests set room = $2 where id = $1", guest.Id, room);
                guest = Find(guest.Id);
            }

            return Arrival(before, guest, now);
        });
        RingRoom(ViewerOf(seat, agent).Room, seat);
        return arrival;
    }

    /// <summary>A subagent has finished, or nothing can be handed to it. What comes for it now waits.</summary>
    /// <param name="hasLeft">Nobody can wake it again, as a workflow's agent when its run is over. Then it is gone, though its session goes on.</param>
    public void Sleep(Seat seat, string agent, long now, bool hasLeft = false) {
        var told = database.Write(() => {
            database.Run("update guests set isAsleep = $4, lastSeen = $3 where session = $1 and agent = $2", seat.Session, agent, now, hasLeft ? HasLeft : Sleeps);
            if (seat.Session is null || Find(seat.Session, agent) is not { } me) {
                return [];
            }

            // Sent while it wrote its last words, and never read. Whoever wrote it thinks that it was.
            var late = database.All("select p.id, p.author from mail m join posts p on p.id = m.post join guests a on a.id = p.author where m.guest = $1 and m.state = 1 and a.kind = 'agent'", static row => (Post: row.GetInt64(0), Author: row.GetInt64(1)), me.Id);
            TakeBack(me.Id, now);
            if (me.QuietSince is not null) {
                EndQuiet(me, false);
            }

            foreach (var posts in late.GroupBy(static one => one.Author)) {
                var ids = posts.Select(static one => $"{one.Post}").ToList();
                var missed = $"{me.Name ?? $"#{me.Id}"} finished before {(ids.Count is 1 ? "post" : "posts")} {Texts.All(ids)} could be read";
                Tell(posts.Key, hasLeft ? $"{missed}, and has left: nobody can wake them. Make do without." : $"{missed}. It waits for them until somebody wakes them. If you can't wait, make do without, or wake them another way.", true);
            }

            return late.Select(static one => one.Author).Distinct().ToList();
        });
        RingRoom(ViewerOf(seat, agent).Room, seat, told);
    }

    /// <summary>A turn begins or ends. Between two of them a guest is free.</summary>
    /// <param name="isPersons">The person has spoken to it, in the chat.</param>
    /// <param name="unread">Deliveries that came during its last words. They lie in its conversation, but nothing has taken them along.</param>
    public void Turn(Seat seat, string agent, bool isOn, long now, bool isPersons = false, IReadOnlyList<long>? unread = null) {
        var me = Me(seat, agent, now);
        if (isPersons) {
            Refresh(me.Id);
        }

        if (me.IsFree == isOn || me.IsWoken) {
            database.Run("update guests set isFree = $2, isWoken = 0, lastSeen = $3 where id = $1", me.Id, !isOn, now);
        }

        if (me.IsFree == isOn) {
            RingRoom(me.Room, seat);
        }

        if (!isOn && unread is { Count: > 0 }) {
            seat.Pending.AddRange(database.Write(() => Missed(seat, Find(me.Id), unread)));
        }
    }

    /// <summary>The process ends and says so.</summary>
    public void Leave(Seat seat, long now) {
        var others = seat.Session is null ? [] : Watchers(seat);
        database.Write(() => {
            database.Run("update guests set process = null, lastSeen = $2 where process = $1", seat.Process, now);
            database.Run("delete from processes where id = $1", seat.Process);
        });
        Ring(others);
    }

    /// <summary>For how many days after its session is over a name that nothing on the board carries is kept for a subagent. To come back it would have to be woken in a session that was resumed.</summary>
    public const int DaysForSubagent = 7;
    /// <summary>The same for a session: for as long as the engine keeps its record, which the mod says at <c>open</c>. This is Claude Code's <c>cleanupPeriodDays</c> where nobody has set it.</summary>
    public const int DaysForSession = 30;

    /// <summary>A guest picks a name, once. It is for good as soon as the board carries it.</summary>
    public string Name(Seat seat, string agent, string name, long now) {
        name = Names.Check(name);
        var key = Names.Key(name);
        long? emptied = null;
        var isNew = database.Write(() => {
            var me = Me(seat, agent, now);
            if (me.Name is not null && Names.Key(me.Name) == key) {
                // Whoever says their own name again means nothing by it.
                name = me.Name;
                return false;
            }

            if (me.Name is not null) {
                throw new Refusal($"You are {me.Name}, and a name is for good. Go on as {me.Name}.");
            }

            Names.CheckFree(name);
            if (IsPersons(name) || SoundsLikePerson(name)) {
                throw new Refusal($"{name} would be taken for the person you work with. Pick a name that is only yours.");
            }

            // Doesn't say where: the other one may live in a private room.
            if (database.One($"select {RowColumns} from guests where key = $1", ReadRow, key) is { } holder) {
                if (Held(seat, holder, name, now) is { } why) {
                    throw new Refusal($"{why} Pick another: a thing you like, a tool, something about your work.");
                }

                // Nothing was ever said under it, and whoever had it can't come back. If they do after all, they hear of it and pick another.
                database.Run("update guests set name = null, key = null where id = $1", holder.Id);
                Tell(holder.Id, $"The name {holder.Name}, under which you never said anything, has gone to somebody else while you were away. Pick another when you have something to say.", false);
                emptied = holder.Room;
            }

            database.Run("update guests set name = $2, key = $3, lastSeen = $4 where id = $1", me.Id, name, key, now);
            return true;
        });
        if (isNew) {
            RingRoom(ViewerOf(seat, agent).Room, seat);
        }

        if (emptied is { } room) {
            RingRoom(room, seat);
        }

        return name;
    }

    /// <summary>
    /// Why a name can't be had from the guest who has it, or null when it can. It is theirs for good once the board carries it: they posted, or a post is written
    /// to them or names them, so that nothing anybody wrote comes to mean somebody else. Until then it is kept for as long as they can come back.
    /// </summary>
    private string? Held(Seat seat, Row holder, string name, long now) {
        var isCarried = database.Number("select exists (select 1 from posts where author = $1) or exists (select 1 from addressed where guest = $1) or exists (select 1 from words where words match $2)", holder.Id, $"\"{holder.Name!.Replace('"', ' ')}\"") is 1;
        if (holder.Kind is not Agent || isCarried) {
            return $"{name} is taken for good: the name stands on the board, in a post of theirs or in one that is written to them or names them, and stays theirs even when they are gone.";
        }

        if (database.Number("select isAsleep from guests where id = $1", holder.Id) is HasLeft) {
            return null;
        }

        var kept = $"{name} is taken, by somebody who has said nothing under it yet. It is kept for them while they can come back, and comes free";
        var lead = holder.Agent is "" ? holder : Find(holder.Session, "") ?? holder;
        var days = Math.Clamp(seat.Keeps ?? DaysForSession, 1, 36500);
        days = holder.Agent is "" ? days : Math.Min(days, DaysForSubagent);
        if (lead.Process is { } process && database.Text("select bell from processes where id = $1", process) is { } bell && bells.IsHung(bell)) {
            return $"{kept} {days} days after their session is over, unless they speak before.";
        }

        // A subagent goes when its session does, however long ago it finished.
        var free = Math.Max(holder.LastSeen, lead.LastSeen) + days * 24 * 60 * Minute;
        return now >= free ? null : $"{kept} on {DateTimeOffset.FromUnixTimeMilliseconds(free).ToLocalTime().ToString("d MMMM", System.Globalization.CultureInfo.InvariantCulture)}, unless they come back before.";
    }

    /// <summary>
    /// Who is in a room and who has been, those who are here first. The lobby, and no room for the person, is everywhere they may look. Somebody without a name
    /// is in the list while they are here: they may not want to talk, but nobody at work is invisible.
    /// </summary>
    /// <param name="session">Whose rooms "session" means. Everybody of that session is in it, wherever they are.</param>
    public List<Guest> Who(Viewer viewer, string? room = null, string? name = null, int count = 50, string? session = null) {
        var isSessions = room is OfSession && session is not null;
        var id = name is not null || isSessions || viewer.SeesAll && room is null ? Lobby : FindRoom(viewer, room).Id;
        var guests = Guests(viewer.SeesAll, $"{Visible} and ($3 = {Lobby} or g.room = $3) and ($4 is null or g.key = $4 or g.kind = 'person' and $5) and (g.name is not null or p.id is not null and g.isAsleep = 0) {(isSessions ? "and (g.session = $6 or g.room = $1 or g.room in (select room from guests where session = $6))" : "and $6 is null")}", $"p.id is null, g.lastSeen desc limit {count}",
            [viewer.Room, viewer.SeesAll, id, name is null ? null : KeyOf(name), name is not null && IsPersons(name), isSessions ? session : null]);
        // Whoever never said a word is here while they work. After that there is nothing to know them by, and the many of them take no place among the few that a list has room for.
        guests.RemoveAll(static guest => guest is { Name: null, State: Guest.Gone or Guest.Asleep });
        return [.. guests.OrderBy(static guest => guest.State switch { Guest.Working => 0, Guest.Free => 1, Guest.Asleep => 2, _ => 3 })];
    }

    /// <summary>The place of the last post, whoever wrote it.</summary>
    internal long LastPost => database.Number("select max(id) from posts");

    /// <param name="IsAsleep">It has finished, to be woken or for good.</param>
    private sealed record Row(long Id, string Session, string Agent, string Kind, string? Name, long Room, string? Task, string? Model, long? Process, bool IsAsleep, long Seen, long Waited, long Greeted, bool IsFree, long LastSeen, long? QuietSince, long Settled, long Woken, bool IsWoken) {
        public bool IsQuiet => QuietSince > 0;
    }

    private const string RowColumns = "id, session, agent, kind, name, room, task, model, process, isAsleep, seen, waited, greeted, isFree, lastSeen, quietSince, settled, woken, isWoken";

    private static Row ReadRow(SqliteDataReader row) {
        return new Row(row.GetInt64(0), row.GetString(1), row.GetString(2), row.GetString(3), row.Maybe(4), row.GetInt64(5), row.Maybe(6), row.Maybe(7), row.MaybeNumber(8), row.GetInt64(9) is not 0, row.GetInt64(10), row.GetInt64(11), row.GetInt64(12), row.GetInt64(13) is 1, row.GetInt64(14), row.MaybeNumber(15), row.GetInt64(16), row.GetInt64(17), row.GetInt64(18) is 1);
    }

    /// <summary>The guests a clause finds. It has the viewer's room as $1 and whether they see all as $2.</summary>
    private List<Guest> Guests(string where, string order, params object?[] values) {
        return Guests(false, where, order, values);
    }

    /// <param name="hasCounts">Counting what waits for each is only worth it for the person, who sees it on the page of all rooms.</param>
    private List<Guest> Guests(bool hasCounts, string where, string order, object?[] values) {
        var isHung = Hung();
        // The person is here while one of their windows is open.
        var isPersonHere = new Lazy<bool>(() => database.All("select bell from processes where isInteractive = 1", static row => row.GetString(0)).Exists(bell => isHung(bell)));
        return database.All($"""
            select g.id, g.name, g.kind, r.name, g.task, g.model, g.lastSeen, g.isAsleep, g.isFree, p.bell,
                iif(g.agent = '', null, (select q.bell from guests l join processes q on q.id = l.process where l.session = g.session and l.agent = '')), g.session, g.agent, g.quietSince,
                {(hasCounts ? "(select count(*) from mail indexed by waiting where guest = g.id and state < 2) + (select count(*) from mail indexed by resting where guest = g.id and state = 3)" : "0")}, g.room
            from guests g join rooms r on r.id = g.room left join processes p on p.id = g.process
            where {where} order by {order}
            """, row => {
                // A subagent without a process of its own is only gone when its session is: whoever started it can still wake it. Unless it has left.
                var state = row.GetString(2) is Person ? isPersonHere.Value ? Guest.Free : Guest.Gone : row.GetInt64(7) is HasLeft ? Guest.Gone : !isHung(row.Maybe(9)) ? isHung(row.Maybe(10)) ? Guest.Asleep : Guest.Gone : row.GetInt64(7) is not 0 ? Guest.Asleep : row.GetInt64(8) is 1 ? Guest.Free : Guest.Working;
                return new Guest(row.Maybe(1), row.GetString(2), row.GetString(3), row.Maybe(4), row.Maybe(5), state, row.GetInt64(6)) {
                    Id = row.GetInt64(0), RoomId = row.GetInt64(15), Session = row.GetString(11), Agent = row.GetString(12), Quiet = state is not Guest.Gone && row.MaybeNumber(13) > 0 ? true : null, Waiting = row.GetInt32(14) is > 0 and var waiting ? waiting : null
                };
            }, values);
    }

    private Row? Find(string session, string agent) {
        return database.One($"select {RowColumns} from guests where session = $1 and agent = $2", ReadRow, session, agent);
    }

    private Row Find(long id) {
        return database.One($"select {RowColumns} from guests where id = $1", ReadRow, id)!;
    }

    /// <summary>Whoever speaks through this seat. An agent nobody announced is still somebody.</summary>
    private Row Me(Seat seat, string agent, long now) {
        return Find(seat.Session!, agent) is { Process: { } process, IsAsleep: false } row && process == seat.Process ? row : Seated(seat, agent, null, null, now);
    }

    /// <summary>Makes the guest or finds the one who was here before, and ties them to this process.</summary>
    private Row Seated(Seat seat, string agent, string? task, string? model, long now) {
        var before = Find(seat.Session!, agent);
        task = task is null ? null : Texts.Cut(Texts.Plain(Texts.Cut(task, MaxTask * 10, "")), MaxTask, "…");
        database.Run("""
            insert into guests(session, agent, kind, room, task, model, process, firstSeen, lastSeen, seen) values ($1, $2, 'agent', $3, $4, $5, $6, $7, $7, $8)
            on conflict(session, agent) do update set room = iif((select max(isPrivate) from rooms where id in (room, $3)) = 1, $3, room), isWoken = 0, task = coalesce($4, task), model = coalesce($5, model), process = $6, isAsleep = 0, isFree = 0, lastSeen = $7
            """, seat.Session, agent, seat.Room, task is "" ? null : task, model ?? (agent is "" ? seat.Model : null), seat.Process, now, LastPost);
        var me = Find(seat.Session!, agent)!;
        if (before is not null && before.Room != me.Room) {
            Lock();
        }

        return me;
    }

    private long Greet(string? name, long now) {
        database.Run("insert or ignore into guests(session, agent, kind, name, room, firstSeen, lastSeen, seen) values ('person', '', 'person', 'the person', $1, $2, $2, 0)", Lobby, now);
        if (name is not null && Secrets.Clean(Texts.Cut(name, 100, "")).Replace('\n', ' ') is { Length: > 0 } known) {
            database.Run("update guests set name = $1 where session = 'person' and name <> $1", known);
        }

        return database.Number("select id from guests where session = 'person'");
    }

    /// <summary>The person's whole name or the first of it.</summary>
    private bool IsPersons(string name) {
        var key = KeyOf(name);
        return key is "theperson" or "person" || database.Text("select name from guests where session = 'person'") is { } person && (Names.Key(person) == key || Names.Key(FirstName(person)) == key);
    }

    /// <summary>"Teodor V" and "TeodorPhone" aren't the person's name, and an agent that read a post of theirs told of "a post under your name".</summary>
    private bool SoundsLikePerson(string name) {
        if (database.Text("select name from guests where session = 'person'") is not { } person || person is "the person") {
            return false;
        }

        var first = Names.Key(FirstName(person));
        // Al has to leave Alma her name.
        return name.Split(' ', '-').Any(word => Names.Key(word) == first) || first.Length > 3 && Names.Key(name).Contains(first, StringComparison.Ordinal);
    }

    private static string FirstName(string person) {
        return person is "the person" ? person : person.Split(' ')[0];
    }

    private long Register(string bell, string kind, long? room, bool isInteractive, long now) {
        database.Run("insert into processes(bell, pid, kind, room, isInteractive, at) values ($1, $2, $3, $4, $5, $6)", bell, Environment.ProcessId, kind, room, isInteractive, now);
        return database.LastId;
    }

    /// <summary>Forgets the processes that died without a word.</summary>
    private void SweepUp() {
        foreach (var (id, bell) in database.All("select id, bell from processes", static row => (row.GetInt64(0), row.GetString(1)))) {
            if (!bells.IsHung(bell)) {
                database.Run("delete from processes where id = $1", id);
            }
        }
    }

    /// <summary>Looks at each bell once for each question, because a room's guests share a few of them.</summary>
    private Func<string?, bool> Hung() {
        var known = new Dictionary<string, bool>();
        return name => {
            if (name is null) {
                return false;
            }

            if (!known.TryGetValue(name, out var isHung)) {
                known.Add(name, isHung = bells.IsHung(name));
            }

            return isHung;
        };
    }

    /// <summary>
    /// Wakes who watches this room, who hears everything, and who carries for these guests. A session watches the room it was started in and every room one of its guests
    /// is in; the lobby is everybody's. Never the one who asks for it: they look at the board after each of their own requests.
    /// </summary>
    private void RingRoom(long room, Seat? from, IEnumerable<long>? guests = null, long process = 0) {
        var wanted = guests is null ? [] : guests.SelectMany(guest => database.All("select process from guests where id = $1 or agent = '' and session = (select session from guests where id = $1)", static row => row.MaybeNumber(0) ?? 0, guest)).ToHashSet();
        Ring(database.All($"select id, bell, room is null or $1 = {Lobby} or {Watches} from processes p", static row => (Id: row.GetInt64(0), Bell: row.GetString(1), IsWatching: row.GetInt64(2) is 1), room)
            .Where(one => one.Id != from?.Process && (one.IsWatching || one.Id == process || wanted.Contains(one.Id))).Select(static one => (one.Id, one.Bell)));
    }

    /// <summary>Everybody who shares a room with this session.</summary>
    private List<(long Id, string Bell)> Watchers(Seat seat) {
        return [.. RoomsOf(seat).SelectMany(room => database.All($"select id, bell from processes p where id <> $2 and (room is null or {Watches})", static row => (row.GetInt64(0), row.GetString(1)), room, seat.Process)).Distinct()];
    }

    private const string Watches = "(p.room = $1 or p.look is $1 or exists (select 1 from guests m join guests g on g.session = m.session where m.process = p.id and m.agent = '' and g.room = $1))";

    /// <summary>The room a session was started in and those its guests are in. For a watcher of everything only 0, which is every room.</summary>
    private List<long> RoomsOf(Seat seat) {
        return seat.Session is null ? [seat.Room] : [.. database.All("select distinct room from guests where session = $1", static row => row.GetInt64(0), seat.Session).Append(seat.Room).Distinct()];
    }

    private void Ring(IEnumerable<(long Id, string Bell)> processes) {
        foreach (var (id, bell) in processes) {
            if (!bells.Ring(bell)) {
                // It died without a word.
                database.Run("delete from processes where id = $1", id);
            }
        }
    }
}

internal static class Rows {
    extension(SqliteDataReader row) {
        public string? Maybe(int column) {
            return row.IsDBNull(column) ? null : row.GetString(column);
        }

        public long? MaybeNumber(int column) {
            return row.IsDBNull(column) ? null : row.GetInt64(column);
        }
    }
}
