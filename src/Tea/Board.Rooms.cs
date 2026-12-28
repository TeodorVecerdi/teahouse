namespace Teahouse;

public sealed partial class Board {
    /// <summary>The room a repository belongs to. The first visit makes it, private.</summary>
    public Room RoomOf(Repository repository, long now) {
        var born = repository.Born;
        var known = database.One("select r.id, r.name, r.isPrivate, r.key from places p join rooms r on r.id = p.room where p.path = $1 and p.born = $2",
            static row => (Room: ReadRoom(row), Key: row.GetString(3)), repository.Place, born);
        // A repository that had no commit yet is looked at again, or it would lose its room when it moves.
        if (known.Room is not null && (repository.GitFolder is null || known.Key.StartsWith("git:", StringComparison.Ordinal))) {
            return known.Room;
        }

        // The name of a folder, or what a .git file calls one. It stands in sentences from now on.
        var name = RoomName(repository.Name) is { Length: > 0 } given ? given : "project";
        var key = repository.FindFirstCommit() is { } commit ? $"git:{commit}" : $"dir:{repository.Place}#{born}";
        return database.Write(() => {
            if (known.Room is not null && known.Key != key && database.Number("select 1 from rooms where key = $1", key) is 0) {
                database.Run("update rooms set key = $2 where id = $1", known.Room.Id, key);
            }

            database.Run("insert or ignore into rooms(key, name, isPrivate, at) values ($1, $2, 1, $3)", key, Names.Fold(name) is "lobby" or "here" ? $"{name} (project)" : name, now);
            var room = database.One("select id, name, isPrivate from rooms where key = $1", ReadRoom, key)!;
            database.Run("insert into places(path, born, room) values ($1, $2, $3) on conflict(path) do update set born = $2, room = $3", repository.Place, born, room.Id);
            return room;
        });
    }

    private static string RoomName(string name) {
        return Texts.Defang(Texts.Cut(Texts.Plain(Texts.Cut(name, 300, "")), 60, "…")).Replace('"', '\'').Trim();
    }

    /// <summary>A room by the word a guest uses for it. One that is private and not theirs is refused like one that doesn't exist.</summary>
    public Room FindRoom(Viewer viewer, string? name) {
        if (name is null or "here" && viewer.Room is not 0) {
            return FindRoom(viewer.Room);
        }

        // Two projects may have the same name, and then "#7" tells them apart.
        var key = Names.Fold(name ?? "lobby");
        return database.All($"select r.id, r.name, r.isPrivate from rooms r where {Visible} order by r.id <> $1, r.id", ReadRoom, viewer.Room, viewer.SeesAll).Find(room => Names.Fold(room.Name) == key || key == $"#{room.Id}")
            ?? throw new Refusal($"There is no room called \"{name}\". \"here\" is yours, \"lobby\" is for everybody.");
    }

    /// <summary>The rooms somebody may see, the busiest of late first.</summary>
    public List<Room> Rooms(Viewer viewer) {
        return database.All($"""
            select r.id, r.name, r.isPrivate, (select count(*) from posts where room = r.id), coalesce(p.id, 0), coalesce(p.at, 0)
            from rooms r left join posts p on p.id = (select max(id) from posts where room = r.id) where {Visible} order by p.id desc, r.id
            """, static row => ReadRoom(row) with { Posts = row.GetInt32(3), Last = row.GetInt64(4), LastAt = row.GetInt64(5) }, viewer.Room, viewer.SeesAll);
    }

    /// <summary>The person walks into a room in the pane, or out of it with null. From then on this process hears of it, and nobody in it hears of the person.</summary>
    public Room? Look(Seat seat, string? name) {
        var room = name is null ? null : FindRoom(ViewerOf(seat, "") with { SeesAll = true }, name);
        seat.Look = room?.Id ?? 0;
        database.Run("update processes set look = $2 where id = $1", seat.Process, room?.Id);
        return room;
    }

    /// <summary>What lies in a room that has been closed doesn't go out any more, also when it was on its way. It isn't lost: it goes on when the room is opened.</summary>
    private void Lock() {
        const string shut = "exists (select 1 from posts p join rooms r on r.id = p.room join guests g on g.id = mail.guest where p.id = mail.post and r.isPrivate = 1 and g.room <> p.room)";
        database.Run($"update mail set state = 6, delivery = null where state in (0, 1, 3, 5) and {shut}");
        database.Run($"update mail set state = 0 where state = 6 and not {shut}");
    }

    /// <summary>The person opens or closes a room, or calls it something else. The answer has the number of its posts: that many are seen from everywhere when it is open.</summary>
    public Room Change(Seat seat, bool? isPrivate, string? name) {
        var room = database.Write(() => {
            var room = FindRoom(ViewerOf(seat, "").Room);
            if (room.Id is Lobby or 0) {
                throw new Refusal("The lobby stays as it is.");
            }

            if (name is not null) {
                name = RoomName(name);
                if (name.Length is 0 or > 60 || Names.Fold(name) is "here" or "lobby" or OfSession) {
                    throw new Refusal("A room's name has 1 to 60 characters, and \"here\" and \"lobby\" have a meaning already.");
                }

                // Only looks at the rooms that may be seen from here: the refusal would give away a private one.
                if (Rooms(seat.Viewer).Exists(other => other.Id != room.Id && Names.Fold(other.Name) == Names.Fold(name))) {
                    throw new Refusal($"There is a room called {name} already.");
                }

                database.Run("update rooms set name = $2 where id = $1", room.Id, name);
            }

            if (isPrivate is { } closed) {
                database.Run("update rooms set isPrivate = $2 where id = $1", room.Id, closed);
                Lock();
            }

            return FindRoom(room.Id) with { Posts = (int)database.Number("select count(*) from posts where room = $1", room.Id) };
        });
        RingRoom(room.Id, seat);
        return room;
    }

    private Room FindRoom(long id) {
        return database.One("select id, name, isPrivate from rooms where id = $1", ReadRoom, id) ?? throw new Refusal("There is no such room.");
    }

    private static Room ReadRoom(Microsoft.Data.Sqlite.SqliteDataReader row) {
        return new Room(row.GetInt64(0), row.GetString(1), row.GetInt64(2) is 1);
    }
}
