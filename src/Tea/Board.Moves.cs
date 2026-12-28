namespace Teahouse;

/// <summary>A guest's room follows where they work, and not where their session was started.</summary>
/// <remarks>
/// The numbers are from the transcripts of 27 December: sent through this once more, all 109 posts of the evening's agents come to the right room, and of 120 agents of other weeks who
/// worked at home none moves.
/// </remarks>
public sealed partial class Board {
    /// <summary>The word for every room in which somebody of the asking session is.</summary>
    public const string OfSession = "session";
    /// <summary>So many steps in a row in another project, and it's no longer a visit.</summary>
    public const int StepsToMove = 5;
    /// <summary>At the beginning the first step that says anything decides. After so many without one, a guest is at home.</summary>
    private const int StepsToSettle = 10;
    private const int MaxNews = 5;

    private Roots? m_Roots;
    /// <summary>For each guest, where they have worked since they last worked in their own room, and how often.</summary>
    private readonly Dictionary<long, Dictionary<long, int>> m_Away = [];
    /// <summary>The worktree each guest was in last.</summary>
    private readonly Dictionary<long, (string Folder, long Room)> m_Worktrees = [];

    /// <summary>Only open rooms count. Whoever is in a private one stays, and nobody gets into one because they have read a file in it.</summary>
    private Roots Places => m_Roots ??= new Roots(() => database.All($"select p.path, p.room from places p join rooms r on r.id = p.room where r.isPrivate = 0 and r.id <> {Lobby} order by p.path", static row => (row.GetString(0), row.GetInt64(1))));

    /// <summary>What somebody sees from where they are now. For the person that is where the main loop beside them is.</summary>
    public Viewer ViewerOf(Seat seat, string agent) {
        return seat.Session is null ? seat.Viewer : new Viewer(Find(seat.Session, agent)?.Room ?? seat.Room);
    }

    /// <param name="worked">Where the step was done.</param>
    /// <summary>Says which room the guest belongs to after it.</summary>
    private Row Follow(Seat seat, Row me, List<(string Folder, long Room)> worked) {
        var settled = Math.Min(me.Settled + 1, StepsToSettle);
        if (worked.Count > 0) {
            m_Worktrees[me.Id] = worked[^1];
            if (worked.Exists(one => one.Room == me.Room)) {
                m_Away.Remove(me.Id);
                settled = StepsToSettle;
            } else if (!FindRoom(seat.Room).IsPrivate && !FindRoom(me.Room).IsPrivate) {
                var before = m_Away.GetValueOrDefault(me.Id);
                var away = worked.Select(static one => one.Room).Distinct().ToDictionary(static room => room, room => (before?.GetValueOrDefault(room) ?? 0) + 1);
                m_Away[me.Id] = away;
                var (room, steps) = away.MaxBy(static one => one.Value);
                // Somebody who has just begun is where they begin. The main loop has begun with a person, who opened it somewhere on purpose.
                if (steps >= (me.Settled < StepsToSettle && me.Agent is not "" ? 1 : StepsToMove)) {
                    return Move(me, room);
                }
            }
        }

        if (settled != me.Settled) {
            database.Run("update guests set settled = $2 where id = $1", me.Id, settled);
        }

        return me;
    }

    /// <summary>Takes a guest to another room, with everything that waits for them, and tells them what they need to know there.</summary>
    private Row Move(Row me, long to) {
        // What was said where they were, and hasn't been told: it comes along as the lines it is.
        database.Run($"insert into mail(guest, post, state) select $1, p.id, 5 from posts p where {Unseen} order by p.id desc limit 50", me.Id, me.Room, me.Seen);
        database.Run("insert into visits(guest, room, seen) values ($1, $2, $3) on conflict(guest, room) do update set seen = $3", me.Id, me.Room, LastPost);
        const string isNew = "p.author <> $1 and p.room = $2 and p.id > $3 and not exists (select 1 from mail where guest = $1 and post = p.id)";
        var news = database.One("select seen from visits where guest = $1 and room = $2", static row => row.MaybeNumber(0), me.Id, to) is { } seen
            ? Posts(isNew, "p.id desc limit 12", me.Id, to, seen)
            : [.. Posts($"{isNew} and p.kind = 'ask' and {Unanswered}", $"p.id desc limit {MaxNews}", me.Id, to, 0), .. Facts.Rank(Posts($"{isNew} and p.kind = 'fact'", "p.id desc limit 40", me.Id, to, 0), me.Task, to).Take(MaxNews)];
        foreach (var post in news) {
            database.Run("insert or ignore into mail(guest, post, state) values ($1, $2, 5)", me.Id, post.Id);
        }

        database.Run("update guests set room = $2, seen = $3, settled = $4 where id = $1", me.Id, to, LastPost, StepsToSettle);
        m_Away.Remove(me.Id);
        var here = Guests("g.room = $3 and $1 is not null and $2 is not null and g.id <> $4 and g.isAsleep = 0 and g.name is not null", "g.lastSeen desc limit 12", to, false, to, me.Id).Where(static guest => guest.IsHere).Select(static guest => guest.Name!).ToList();
        Tell(me.Id, Texts.Moved(FindRoom(to).Name, FindRoom(me.Room).Name, here), true);
        return Find(me.Id);
    }

    /// <summary>Where a new guest is going to work, as far as their task says it by its paths. Null when it doesn't, or names two as often.</summary>
    private long? Destination(Seat seat, string? words) {
        if (words is null || FindRoom(seat.Room).IsPrivate) {
            return null;
        }

        var rooms = Places.Named(words).CountBy(static room => room).OrderByDescending(static one => one.Value).ToList();
        return rooms.Count is 0 || rooms.Count > 1 && rooms[0].Value == rooms[1].Value ? null : rooms[0].Key;
    }

    /// <summary>The worktree somebody works in, for the stamp and for the names of files.</summary>
    private (string Folder, long Room) WorktreeOf(Seat seat, string agent) {
        var home = (seat.Repository?.Root ?? Directory.GetCurrentDirectory(), seat.Room);
        if (seat.Session is null || Find(seat.Session, agent) is not { } me) {
            return home;
        }

        return m_Worktrees.TryGetValue(me.Id, out var last) && last.Room == me.Room ? last : me.Room == seat.Room ? home : MainFolder(me.Room) is { } folder ? (folder, me.Room) : home;
    }

    /// <remarks>Goes by the last look at <see cref="Places"/>, which has to be from before the transaction.</remarks>
    /// <summary>A file of a fact as it is kept in this room: below its project when it is that room's, so that it means the same in every worktree, and whole otherwise.</summary>
    private (string Path, string Root) Keep(string path, string root, long rootRoom, long room) {
        var whole = Path.GetFullPath(path, root).Replace('\\', '/');
        if (Path.IsPathRooted(path)) {
            return Places.In(whole) is { Room: not 0 } at && at.Room == room && whole.Length > at.Folder.Length ? (whole[(at.Folder.Length + 1)..], whole[..at.Folder.Length]) : (path, root);
        }

        return rootRoom == room || room is Lobby ? (path, root) : (whole, root);
    }

    /// <summary>
    /// Takes threads that went to the wrong room to another. Nobody is told again what they have been told, and nobody misses what they haven't.
    /// Without <paramref name="isMeant"/> it only says what it would do.
    /// </summary>
    /// <param name="from">The first post.</param>
    /// <param name="to">The last. The threads are those that have a post between the two in the room of the first.</param>
    public (List<Post> Threads, int Count, Room From, Room To) MoveThreads(Viewer viewer, long from, long to, string room, bool isMeant) {
        var target = FindRoom(viewer, room);
        var first = PostWith(viewer, from) ?? throw new Refusal($"There is no post {from} that you can see from here.");
        var source = FindRoom(first.RoomId);
        if (source.IsPrivate || target.IsPrivate) {
            throw new Refusal("Nothing is moved into a private room or out of one.");
        }

        if (source.Id == target.Id) {
            throw new Refusal($"It is in {target.Name} already.");
        }

        Places.Refresh();

        return database.Write(() => {
            var threads = Posts("p.id in (select min(id) from posts where room = $1 and thread in (select thread from posts where room = $1 and id between $2 and $3) group by thread)", "p.id", source.Id, from, to);
            var ids = threads.SelectMany(thread => database.All("select id from posts where room = $1 and thread = $2 order by id", static row => row.GetInt64(0), source.Id, thread.Thread)).ToList();
            foreach (var id in isMeant ? ids : []) {
                // Whoever is in the old room, or was in it, has been told up to where they had read. The rest still comes to them, as the line it is.
                database.Run("""
                    insert or ignore into mail(guest, post, state) select g.id, $1, iif($1 <= coalesce(iif(g.room = $2, g.seen, v.seen), 0), 4, 5)
                    from guests g left join visits v on v.guest = g.id and v.room = $2 where g.kind = 'agent' and (g.room = $2 or v.guest is not null) and g.id <> (select author from posts where id = $1)
                    """, id, source.Id);
                database.Run("update posts set room = $2 where id = $1", id, target.Id);
                foreach (var (path, root) in database.All("select path, root from files where post = $1", static row => (row.GetString(0), row.GetString(1)), id)) {
                    var kept = Keep(path, root, source.Id, target.Id);
                    database.Run("update files set path = $3, root = $4 where post = $1 and path = $2", id, path, kept.Path, kept.Root);
                }
            }

            return (threads, ids.Count, source, target);
        });
    }
}
