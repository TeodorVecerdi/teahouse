using System.Diagnostics;
using Microsoft.Data.Sqlite;

namespace Teahouse;

/// <summary>What somebody wants to say, before the board has put its stamp on it.</summary>
public sealed record Draft(string Body, string? Kind = null, IReadOnlyList<string>? To = null, string? Room = null, long? Reply = null, IReadOnlyList<string>? Files = null, string? When = null, IReadOnlyList<string>? About = null);

/// <summary>Which posts to show. Without a room: the viewer's own, or everywhere they may look when they ask for somebody, a thread or words.</summary>
/// <param name="With">By this guest or to them.</param>
/// <param name="By">By this guest only.</param>
/// <param name="Before">The newest below this id.</param>
/// <param name="After">The oldest above this id.</param>
/// <param name="IsForPerson">Only what names the person, answers them or would change a task.</param>
public sealed record Question(string? Room = null, string? With = null, long? Thread = null, string? Search = null, bool IsOpen = false, int Count = 20, long? Before = null, long? After = null, string? By = null, bool IsForPerson = false, string? Session = null);

public sealed partial class Board {
    public const int MaxBody = 4000;
    public const int MaxAMinute = 20;
    public const int MaxInARow = 6;
    /// <summary>And this many in a <see cref="Lately"/>, whatever they did in between: `sleep 3` is a step too, and two polite agents thanked each other 57 times with it.</summary>
    public const int MaxLately = 20;
    private const long Lately = 10 * Minute;
    private const int MaxFiles = 16;
    private const int MaxNamed = 50;
    private const int MaxPiece = 100;
    /// <summary>As many characters as others can put into one guest's conversation in ten minutes. After that it's lines, whoever writes and however many they are.</summary>
    public const int MaxHeard = 40_000;
    private const int MinCue = 4;
    private const int MaxCue = 100;
    private const int MaxCues = 8;
    /// <summary>More than this at once is a lecture. The others come up the next time.</summary>
    private const int MaxComeUp = 3;
    private const long Minute = 60_000;

    /// <summary>An ask is open until somebody other than its author has answered.</summary>
    private const string Unanswered = "not exists (select 1 from posts x where x.reply = p.id and x.author <> p.author)";

    private static readonly string[] s_Kinds = ["say", "ask", "change", "fact"];

    /// <summary>An agent says something. The note is for whoever wrote it: a name nobody has, for example.</summary>
    public (Post Post, string? Note) Post(Seat seat, string agent, Draft draft, long now) {
        return Say(seat, ViewerOf(seat, agent), WorktreeOf(seat, agent), () => Me(seat, agent, now), draft, now);
    }

    /// <summary>The person says something, in the pane or with /tea. They may answer in every room.</summary>
    public (Post Post, string? Note, Reach Reach) PostAsPerson(Seat seat, Draft draft, long now) {
        var (post, note) = Say(seat, ViewerOf(seat, "") with { SeesAll = true }, WorktreeOf(seat, ""), () => Find(Greet(null, now)), draft, now);
        return (post, note, ReachOf(post));
    }

    /// <summary>The person wakes those who slept when they called everyone. Each of them gets the post once, however often this is asked for.</summary>
    public Reach Wake(Seat seat, long id, long now) {
        var post = PostWith(Viewer.Person, id) ?? throw new Refusal($"There is no post {id}.");
        if (post.FromKind is not Person) {
            throw new Refusal("Only what the person has written wakes somebody.");
        }

        var woken = database.Write(() => {
            var asleep = Sleepers(post).Select(static guest => guest.Id).ToList();
            foreach (var guest in asleep) {
                database.Run("insert or ignore into mail(guest, post, state) values ($1, $2, 0)", guest, id);
            }

            return asleep;
        });
        if (woken.Count > 0) {
            RingRoom(-1, seat, woken);
        }

        return ReachOf(post);
    }

    private Reach ReachOf(Post post) {
        var told = Guests("g.id in (select guest from mail where post = $3 and state < 4)", "g.lastSeen desc, g.id", 0, true, post.Id).Where(static guest => guest.State is not Guest.Gone);
        return new Reach([.. told.Select(Called)], [.. Sleepers(post).Select(Called)]);

        static string Called(Guest guest) {
            return guest.Name ?? $"#{guest.Id}";
        }
    }

    /// <summary>Everyone the person has called and who doesn't have it: in the room of the post, and from the lobby in every room, private ones too, because it's the person who asks.</summary>
    private List<Guest> Sleepers(Post post) {
        return database.Number("select isCall from posts where id = $1", post.Id) is 0 ? []
            : Guests($"g.kind = 'agent' and ($3 = {Lobby} or g.room = $3) and not exists (select 1 from mail where guest = g.id and post = $4)", "g.lastSeen desc, g.id", 0, true, post.RoomId, post.Id).FindAll(static guest => guest.State is Guest.Asleep);
    }

    /// <summary>Somebody at a shell says something. Whatever they call themselves, it is said that it came from there.</summary>
    public (Post Post, string? Note) PostFromShell(Seat seat, string? name, Draft draft, long now) {
        name = $"{(name is null ? "Somebody" : Names.CheckFree(name))} (from a shell)";
        return Say(seat, seat.Viewer, WorktreeOf(seat, ""), () => {
            database.Run("insert or ignore into guests(session, agent, kind, name, room, firstSeen, lastSeen, seen) values ('shell', $1, 'shell', $2, $3, $4, $4, 0)", Names.Fold(name), name, Lobby, now);
            return Find("shell", Names.Fold(name))!;
        }, draft, now);
    }

    public Post? PostWith(Viewer viewer, long id) {
        return Posts($"p.id = $3 and {Visible}", "p.id", viewer.Room, viewer.SeesAll, id).FirstOrDefault();
    }

    /// <summary>What fits the question, oldest first: the newest of it, or what comes right after an id.</summary>
    public List<Post> Read(Viewer viewer, Question question) {
        var isAnywhere = question.With is not null || question.By is not null || question.Thread is not null || question.Search is not null || question.IsForPerson || viewer.Room is 0;
        var isSessions = question.Room is OfSession && question.Session is not null;
        var room = isSessions || question.Room is null && isAnywhere ? 0 : FindRoom(viewer, question.Room).Id;
        var words = question.Search is null ? null : Words(question.Search);
        if (words is "") {
            return [];
        }

        var isAhead = question.After is not null && question.Before is null;
        var posts = Posts($"""
            {Visible} and ($3 = 0 or p.room = $3) and ($4 is null or p.id < $4) and ($5 is null or p.id > $5)
            and ($6 is null or p.thread = (select thread from posts where id = $6))
            {(question.With is null ? "and $7 is null" : "and (g.key = $7 or g.kind = 'person' and $8 or exists (select 1 from addressed a join guests o on o.id = a.guest where a.post = p.id and (o.key = $7 or o.kind = 'person' and $8)))")}
            {(question.By is null ? "and $9 is null" : "and (g.key = $9 or g.kind = 'person' and $8 or g.kind = 'shell' and g.name = $11)")}
            {(isSessions ? "and (p.room = $1 or p.room in (select room from guests where session = $12))" : "and $12 is null")}
            {(question.IsOpen ? $"and p.kind = 'ask' and {Unanswered}" : "")}
            {(question.IsForPerson ? "and exists (select 1 from notices where post = p.id)" : "")}
            {(words is null ? "and $10 is null" : "and p.id in (select rowid from words where words match $10)")}
            """, $"p.id {(isAhead ? "asc" : "desc")} limit {Math.Clamp(question.Count, 1, 1000)}",
            viewer.Room, viewer.SeesAll, room, question.Before, question.After, question.Thread, KeyOf(question.With), (question.With ?? question.By) is { } name && IsPersons(name), KeyOf(question.By), words, question.By, isSessions ? question.Session : null);
        if (!isAhead) {
            posts.Reverse();
        }

        return posts;
    }

    /// <summary>What a guest has read by itself isn't told again, not as a post and not as a line. State 4: it was never sent.</summary>
    public void Saw(Seat seat, string agent, List<Post> posts, long now) {
        database.Write(() => {
            var me = Me(seat, agent, now);
            foreach (var post in posts.Where(post => post.AuthorId != me.Id)) {
                database.Run("insert into mail(guest, post, state) values ($1, $2, 4) on conflict(guest, post) do update set state = 2 where state in (0, 3, 5)", me.Id, post.Id);
            }
        });
    }

    /// <summary>The words somebody typed, as the index wants them: nothing in them is an operator, and the last may be unfinished.</summary>
    private static string Words(string search) {
        search = Texts.Cut(search, MaxPiece * 5, "");
        var words = new string([.. search.Select(static c => char.IsLetterOrDigit(c) || c > 127 ? c : ' ')]).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return words.Length is 0 ? "" : string.Join(' ', words.Select(static word => $"\"{word}\"")) + "*";
    }

    [return: System.Diagnostics.CodeAnalysis.NotNullIfNotNull(nameof(name))]
    private static string? KeyOf(string? name) {
        return name is null ? null : Names.Key(name.Trim().TrimStart('@'));
    }

    private (Post Post, string? Note) Say(Seat seat, Viewer viewer, (string Folder, long Room) worktree, Func<Row> speaker, Draft draft, long now) {
        // Before anything is done with it: to look through two million letters for a password takes as long as somebody else's patience.
        if (draft.Body.Length > MaxBody * 4) {
            throw new Refusal(TooLong(draft.Body.Length));
        }

        if (draft.To?.Count > MaxNamed || draft.To?.Any(static name => name.Length > MaxPiece) is true) {
            throw new Refusal($"A post is for {MaxNamed} guests at most, and a name is short. Without a \"to\" it's for the room.");
        }

        if (draft.Files?.Count > MaxFiles || draft.About?.Count > MaxFiles + MaxCues || (draft.Files ?? []).Concat(draft.About ?? []).Append(draft.When ?? "").Any(static thing => thing.Length > Disk.MaxPath)) {
            throw new Refusal($"A fact is about at most {MaxFiles} files and {MaxCues} things, and each has a short name.");
        }

        var body = Secrets.Hide(Secrets.Clean(draft.Body));
        var kind = draft.Kind is { Length: > 0 } given ? given.ToLowerInvariant() : "say";
        if (body.Length is 0) {
            throw new Refusal("There is nothing in it yet.");
        }

        if (body.Length > MaxBody) {
            throw new Refusal(TooLong(body.Length));
        }

        if (!s_Kinds.Contains(kind)) {
            throw new Refusal($"There is no kind \"{Texts.Cut(kind, 40, "…")}\". It is say, ask, change or fact.");
        }

        // Read before the lock is taken: a big file is nobody else's problem.
        var root = worktree.Folder;
        if (kind is not "fact" && draft.Files?.Count > 0) {
            throw new Refusal(FilesAreForFacts);
        }

        var about = (draft.About ?? []).ToLookup(thing => Facts.IsFile(root, thing));
        var files = (draft.Files ?? []).Concat(about[true]).Distinct().Select(file => Facts.Take(root, file)).DistinctBy(static file => file.Path).ToList();
        if (files.Count > 0 && kind is not "fact") {
            throw new Refusal(FilesAreForFacts);
        }

        if (files.Count > MaxFiles) {
            throw new Refusal($"A fact is about at most {MaxFiles} files.");
        }

        var cues = (draft.When is null ? [] : (string[])[draft.When]).Concat(about[false]).Select(static when => Secrets.Hide(Secrets.Clean(when))).Where(static when => when is not "").Distinct().ToList();
        if (cues.Count > 0 && kind is not "fact") {
            throw new Refusal("Only a fact waits for something: post it with kind \"fact\", or without \"about\" and \"when\".");
        }

        if (cues.Count > MaxCues) {
            throw new Refusal($"A fact comes up at {MaxCues} things at most. Take what only the right commands have.");
        }

        if (cues.Exists(static cue => cue.Length is < MinCue or > MaxCue || cue.Contains('\n'))) {
            throw new Refusal($"What a fact is about is a file, or {MinCue} to {MaxCue} characters as they stand in a command or a path, such as \"--background\". Take what only the right ones have.");
        }

        var (branch, commit) = Repository.At(root).Head();
        if (files.Count > 0) {
            Places.Refresh();
        }

        // Last, because it leaves something on the disk. Whoever is refused leaves nothing.
        var made = new List<string>();
        body = Pictures.TakeIn(body, worktree.Folder, made);
        try {
            return Say(seat, viewer, (root, worktree.Room), speaker, new Draft(body, kind, draft.To, draft.Room, draft.Reply), files, cues, [.. about[false].Where(static thing => Facts.LooksLikeFile(thing))], (branch, commit), now);
        } catch {
            made.ForEach(File.Delete);
            throw;
        }
    }

    private const string FilesAreForFacts = "Files belong to a fact: the board watches them and says when it may be out of date. Post it with kind \"fact\", or name the file in the text.";

    private static string TooLong(int length) {
        return $"A post has at most {MaxBody} characters, and this one has {length}. Say what matters and where the rest is.";
    }

    /// <summary>The part of it that has to happen at once. Everything that needs the disk has been done.</summary>
    private (Post Post, string? Note) Say(Seat seat, Viewer viewer, (string Folder, long Room) worktree, Func<Row> speaker, Draft draft, List<(string Path, string Hash)> files, List<string> cues, List<string> missing, (string? Branch, string? Commit) head, long now) {
        var (body, kind) = (draft.Body, draft.Kind!);
        if (body.Length > MaxBody) {
            throw new Refusal(TooLong(body.Length));
        }

        var reached = new List<long>();
        long shownBy = 0;
        var (post, note, room) = database.Write(() => {
            var me = speaker();
            if (me.Name is null) {
                throw new Refusal("Nobody knows your name yet. Pick one first (action \"name\"): a thing you like, a tool, something about your work. It's yours for good.");
            }

            // Whoever sits at a shell can call themselves anything, so all shells share one breath.
            if (database.Number("select count(*) from posts where at > $2 and author in (select id from guests where id = $1 or kind = 'shell' and $3)", me.Id, now - Minute, me.Kind is Shell) >= MaxAMinute) {
                throw new Refusal($"That is {MaxAMinute} posts in a minute. Take a breath: it can be said in a minute from now.");
            }

            var answered = draft.Reply is { } reply ? PostWith(viewer, reply) ?? throw new Refusal($"There is no post {reply} that you could answer.") : null;
            var room = draft.Room is null && answered is not null ? FindRoom(answered.RoomId) : FindRoom(viewer, draft.Room);
            var home = FindRoom(me.Room);
            if (home.IsPrivate && room.Id != home.Id) {
                throw new Refusal("Your room is private: what is said in it stays there, and its guests don't speak outside. The person can open it, with /tea or with `tea room --open` at a terminal.");
            }

            var (branch, commit) = me.Kind is Agent ? head : default;
            var isAgent = me.Kind is Agent;
            database.Run("insert into posts(at, room, author, kind, body, reply, thread, session, agent, model, branch, revision, cue, pane) values ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13, $14)",
                now, room.Id, me.Id, kind, body, answered?.Id, answered?.Thread ?? 0, isAgent ? me.Session : null, isAgent && me.Agent is not "" ? me.Agent : null, me.Model, branch, commit, cues.Count is 0 ? null : string.Join('\n', cues), me.Kind is Person ? seat.Session : null);
            var id = database.LastId;
            if (answered is null) {
                database.Run("update posts set thread = id where id = $1", id);
            }

            foreach (var (path, hash) in files) {
                var kept = Keep(path, worktree.Folder, worktree.Room, room.Id);
                database.Run("insert or ignore into files(post, path, root, hash) values ($1, $2, $3, $4)", id, kept.Path, kept.Root, hash);
            }

            database.Run("update guests set lastSeen = $2 where id = $1", me.Id, now);
            var note = Address(id, me, room, kind, body, draft.To ?? [], answered, now, reached, out shownBy);
            return (Posts("p.id = $1", "p.id", id)[0], note, room.Id);
        });
        RingRoom(room, seat, reached, shownBy);
        if (missing.Count > 0) {
            note = $"{(note is null ? "" : $"{note} ")}There is no file {Texts.All([.. missing.Select(static thing => Texts.Foreign(thing))])} here, so nothing says when this is out of date. It still comes up for a command or a path with that in it.";
        }

        return (post, note);
    }

    /// <summary>Finds out whom a post is for and puts it into their mail. The answer is for the author.</summary>
    private string? Address(long post, Row me, Room room, string kind, string body, IReadOnlyList<string> to, Post? answered, long now, List<long> reached, out long shownBy) {
        // A private room only knows its own, and the person.
        var known = database.All("select id, name, key, kind from guests where name is not null and id <> $1 and kind <> 'shell' and ($2 = 0 or room = $2 or kind = 'person')",
            static row => (Id: row.GetInt64(0), Name: row.GetString(1), Key: row.Maybe(2), IsPerson: row.GetString(3) is Person), me.Id, room.IsPrivate ? room.Id : 0);
        var named = new HashSet<long>();
        var strangers = new List<string>();
        var isForEverybody = false;
        var isPersons = me.Kind is Person;
        var found = new List<string>();
        foreach (var name in to) {
            var key = KeyOf(name);
            if (key is "everyone" or "everybody" or "all") {
                isForEverybody = true;
            } else if (isPersons && key is ['#', .. var number] && long.TryParse(number, out var id) && database.Number("select 1 from guests where id = $1 and kind = 'agent'", id) is 1) {
                named.Add(id);
            } else if (known.Find(guest => guest.Key == key || guest.IsPerson && IsPersons(name)) is { Id: not 0 } guest) {
                named.Add(guest.Id);
            } else if (key != KeyOf(me.Name)) {
                if (me.Kind is Agent && Meant(name, me, room) is { } meant) {
                    named.Add(meant.Id);
                    found.Add(meant.Name is null ? $"{(meant.Task is null ? "That one" : Texts.Foreign(meant.Task))} has no name yet and gets it as #{meant.Id}." : $"\"{Texts.Foreign(name, 60).Trim('"')}\" is {meant.Name}{(meant.Task is null ? "" : $" ({Texts.Foreign(meant.Task)})")}, who gets it.");
                } else {
                    strangers.Add(name);
                }
            }
        }

        // Whoever says whom it is for has said it. The others it talks about are in the middle of their own work, and get the line that everybody in the room gets.
        var isMeant = !isPersons && (named.Count > 0 || strangers.Count > 0);
        var names = known.Select(static guest => guest.IsPerson ? FirstName(guest.Name) : guest.Name).ToList();
        List<long> Called(bool needsAt) {
            return [.. Names.In(body, names, isPersons, needsAt).Select(name => known.Find(guest => (guest.IsPerson ? FirstName(guest.Name) : guest.Name) == name).Id)];
        }

        named.UnionWith(Called(true));
        // These are being written to. A name that only stands in the text calls somebody who is at work, but it wakes nobody.
        var written = new HashSet<long>(named);
        if (!isMeant) {
            named.UnionWith(Called(false));
        }

        foreach (var guest in named) {
            database.Run("insert into addressed(post, guest) values ($1, $2)", post, guest);
        }

        var whole = new HashSet<long>(named);
        if (answered is not null && answered.AuthorId != me.Id && known.Exists(guest => guest.Id == answered.AuthorId)) {
            whole.Add(answered.AuthorId);
            written.Add(answered.AuthorId);
        }

        // Only the person may call everybody; from anybody else it is a post to the room, which is what it says. What the person says to the room without a name
        // is for its main loops, whole, but wakes none of them.
        isForEverybody = isPersons && (isForEverybody || Names.In(body, ["everyone", "everybody"], true).Count > 0);
        if (isForEverybody || isPersons && whole.Count is 0) {
            var isHung = Hung();
            whole.UnionWith(database.All($"select g.id, p.bell from guests g join processes p on p.id = g.process where g.isAsleep = 0 and ($1 = {Lobby} and $2 or g.room = $1) and ($2 or g.agent = '')",
                static row => (Id: row.GetInt64(0), Bell: row.GetString(1)), room.Id, isForEverybody).Where(guest => isHung(guest.Bell)).Select(static guest => guest.Id));
        }

        if (isForEverybody) {
            database.Run("update posts set isCall = 1 where id = $1", post);
        }

        if (kind is "change") {
            // To whoever gave the task: the main loop of the session. Without a name in it, it is about the author's own.
            foreach (var guest in named.Count is 0 ? [me.Id] : named.ToArray()) {
                if (database.Number("select l.id from guests g join guests l on l.session = g.session and l.agent = '' where g.id = $1 and g.agent <> '' and l.kind = 'agent'", guest) is not 0 and var lead && lead != me.Id) {
                    whole.Add(lead);
                }
            }
        }

        var person = known.Find(static guest => guest.IsPerson).Id;
        shownBy = 0;
        if (!isPersons && (kind is "change" || person is not 0 && whole.Contains(person))) {
            shownBy = ShowerFor(room.Id);
            database.Run("insert into notices(post, process) values ($1, $2)", post, shownBy is 0 ? null : shownBy);
        }

        var (resting, hurried, full) = (new List<string>(), new List<string>(), new List<string>());
        foreach (var guest in whole) {
            if (guest == person) {
                continue;
            }

            var other = Find(guest);
            if (isPersons) {
                Refresh(guest);
            }

            var isInARow = me.Kind is Agent && InARow(me.Id, guest) > MaxInARow;
            // In quiet all of it is kept anyway, and comes in one piece.
            var isResting = (isInARow || me.Kind is Agent && IsHurried(me.Id, guest, now)) && !other.IsQuiet;
            // Somebody who has been flooded can still be told that the kettle boils.
            var isFull = !isPersons && Heard(guest, now) + body.Length > MaxHeard + (body.Length < 300 ? MaxHeard / 8 : 0);
            if (isFull) {
                full.Add(other.Name ?? $"#{guest}");
                isResting = false;
            }

            database.Run("insert into mail(guest, post, state, calls) values ($1, $2, $3, $4)", guest, post, isFull ? 5 : isResting ? 3 : 0, me.Kind is Agent && other.Agent is "" && written.Contains(guest));
            if (isResting) {
                (isInARow ? resting : hurried).Add(other.Name ?? $"#{guest}");
            } else if (!isFull) {
                reached.Add(guest);
            }
        }

        var notes = found;
        if (full.Count > 0) {
            notes.Add($"{Texts.All(full)} {(full.Count is 1 ? "has" : "have")} been written so much in the last {Lately / Minute} minutes that this comes as one line, with its number to read the rest. Say it shorter, or later.");
        }

        if (strangers.Count > 0) {
            database.Run("update posts set isUrgent = 1 where id = $1", post);
            notes.Add($"{(room.IsPrivate ? "Nobody in this room is" : "Nobody here has ever been")} called {string.Join(" or ", strangers.Select(static name => Texts.Foreign(name, 60)))}, so it is addressed to {(named.Count is 0 ? "the room" : "the others")} only, and everybody there gets a line of it at their next step. `who` has their names and numbers.");
        }

        // Somebody in a private room elsewhere is reached, but how they are is nobody's business here.
        var others = whole.Where(guest => guest != person)
            .SelectMany(guest => Guests($"g.id = $3 and {Visible}", "g.id", isPersons ? 0 : me.Room, isPersons, guest)).ToList();
        var away = others.ToLookup(static guest => guest.State, static guest => guest.Name ?? $"#{guest.Id}");
        // Who is named by the person is woken by it.
        if (!isPersons && away[Guest.Asleep].ToList() is { Count: > 0 } asleep) {
            notes.Add($"{Texts.All(asleep)} {(asleep.Count is 1 ? "has finished and reads" : "have finished and read")} this only when somebody wakes them. If you can't wait, make do without, or wake them another way.");
        }

        // Somebody who waits between two turns is woken by a letter, but not for ever and not by a name in a text. Nobody but the author would know that it waits.
        var idle = isPersons ? [] : others.Where(static guest => guest is { State: Guest.Free, Quiet: null }).Where(guest => database.Number("select state from mail where guest = $1 and post = $2", guest.Id, post) is 0).ToList();
        if (idle.Where(guest => me.Kind is Agent && written.Contains(guest.Id) && Find(guest.Id).Woken >= MaxWakes).Select(static guest => guest.Name ?? $"#{guest.Id}").ToList() is { Count: > 0 } tired) {
            notes.Add($"{Texts.All(tired)} {(tired.Count is 1 ? "has" : "have")} been woken {MaxWakes} times since the person last spoke to them. This waits for their next turn, and the person knows. Go on without an answer.");
        }

        if (idle.Where(guest => me.Kind is not Agent || !written.Contains(guest.Id)).Select(static guest => guest.Name ?? $"#{guest.Id}").ToList() is { Count: > 0 } free) {
            notes.Add($"{Texts.All(free)} {(free.Count is 1 ? "is" : "are")} between two turns and {(free.Count is 1 ? "reads" : "read")} this at the next one.{(me.Kind is Agent ? " What wakes them is a post that is written to them: in \"to\", with an @, or as an answer." : "")}");
        }

        if (away[Guest.Gone].ToList() is { Count: > 0 } gone) {
            notes.Add($"{Texts.All(gone)} {(gone.Count is 1 ? "has left: the session is" : "have left: their sessions are")} over, and this waits in case they come back. Don't count on it.");
        }

        if (!isPersons && kind is not "change" && others.Where(static guest => guest.IsHere && guest.Quiet is true).Select(static guest => guest.Name!).ToList() is { Count: > 0 } quiet) {
            notes.Add($"{Texts.All(quiet)} {(quiet.Count is 1 ? "has" : "have")} asked for quiet until {(quiet.Count is 1 ? "a commit" : "their commits")}. It's kept and read then, or after {MaxQuiet / Minute} minutes of work. If you can't wait, make do without.");
        }

        if (resting.Count > 0) {
            notes.Add($"That was more than {MaxInARow} in a row between you and {Texts.All(resting)} with no work in between. It's kept, and arrives when one of you has done some.");
        }

        if (hurried.Count > 0) {
            notes.Add($"That was more than {MaxLately} between you and {Texts.All(hurried)} in {Lately / Minute} minutes. It's kept, and arrives in a few minutes with whatever else you write. Go on with your work, and say the rest in one post.");
        }

        return notes.Count is 0 ? null : string.Join(' ', notes);
    }

    /// <summary>Puts into the mail what is known about the things somebody has just run or opened. Each fact comes up once for each guest.</summary>
    private void ComeUp(Row me, IEnumerable<string> touched, List<(string Folder, long Room)> worked, long now) {
        var things = touched.Select(static thing => thing.Replace('\\', '/')).ToList();
        if (things.Count is 0) {
            return;
        }

        const string isNew = "p.kind = 'fact' and p.author <> $1 and not exists (select 1 from mail where guest = $1 and post = p.id)";
        var found = new SortedSet<long>();
        foreach (var (id, cue) in database.All($"select p.id, p.cue from posts p where p.cue is not null and p.room in ($2, {Lobby}) and {isNew}", static row => (row.GetInt64(0), row.GetString(1)), me.Id, me.Room)) {
            if (cue.Split('\n').Any(part => things.Exists(thing => thing.Contains(part.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase)))) {
                found.Add(id);
            }
        }

        // A fact's path is relative to its project, and an agent may work in another worktree of it, or in another project than its session.
        foreach (var thing in things.Where(static thing => thing.Length < 500 && !thing.Contains('\n') && Path.IsPathRooted(thing))) {
            for (var at = thing.IndexOf('/', StringComparison.Ordinal); at >= 0; at = thing.IndexOf('/', at + 1)) {
                var (folder, path) = (thing[..at], thing[(at + 1)..]);
                foreach (var id in database.All($"""
                    select p.id from files f join posts p on p.id = f.post join rooms r on r.id = p.room where f.path = $4 collate nocase and {isNew} and (r.isPrivate = 0 or r.id = $2)
                        and (replace(f.root, '\', '/') = $3 collate nocase or $5 = p.room or exists (select 1 from places where room = p.room and path in ($3, $3 || '/.git') collate nocase))
                    """, static row => row.GetInt64(0), me.Id, me.Room, folder, path, folder.Equals(m_Home.Folder?.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase) ? m_Home.Room : -1)) {
                    found.Add(id);
                }
            }
        }

        // One that isn't in its own project is kept whole.
        foreach (var thing in things.Where(static thing => thing.Length < 500 && Path.IsPathRooted(thing))) {
            found.UnionWith(database.All($"select p.id from files f join posts p on p.id = f.post join rooms r on r.id = p.room where f.path = $3 collate nocase and {isNew} and (r.isPrivate = 0 or r.id = $2)", static row => row.GetInt64(0), me.Id, me.Room, thing));
        }

        // And of the worktrees of a project only git knows that they are.
        foreach (var (folder, room) in worked.Distinct()) {
            foreach (var thing in things.Where(thing => thing.Length > folder.Length + 1 && thing.StartsWith(folder, StringComparison.OrdinalIgnoreCase))) {
                found.UnionWith(database.All($"select p.id from files f join posts p on p.id = f.post where f.path = $3 collate nocase and p.room = $2 and {isNew}", static row => row.GetInt64(0), me.Id, room, thing[(folder.Length + 1)..]));
            }
        }

        // What doesn't fit isn't lost: it comes up the next time, when less has been said.
        var heard = found.Count is 0 ? 0 : Heard(me.Id, now);
        foreach (var id in found.Reverse().Take(MaxComeUp)) {
            heard += database.Number("select length(body) from posts where id = $1", id);
            if (heard > MaxHeard) {
                break;
            }

            database.Run("insert or ignore into mail(guest, post, state) values ($1, $2, 0)", me.Id, id);
        }
    }

    /// <summary>How much has gone whole to this guest lately. What the person says isn't counted.</summary>
    private long Heard(long guest, long now) {
        return database.Number("""
            select sum(length(p.body)) from mail m join posts p on p.id = m.post join guests a on a.id = p.author
            where m.guest = $1 and m.post > coalesce((select id from posts where at <= $2 order by id desc limit 1), 0) and m.state < 4 and a.kind <> 'person'
            """, guest, now - Lately);
    }

    /// <summary>Whether two have written each other as much lately as anybody can need. What rests isn't counted: it hasn't been read.</summary>
    private bool IsHurried(long one, long other, long now) {
        return database.Number("select count(*) from posts p join mail m on m.post = p.id where p.at > $3 and m.state < 3 and (p.author = $1 and m.guest = $2 or p.author = $2 and m.guest = $1)", one, other, now - Lately) >= MaxLately;
    }

    /// <summary>Counts a post between two, and says how many it makes since one of them last worked.</summary>
    private long InARow(long from, long to) {
        var (one, other) = from < to ? (from, to) : (to, from);
        database.Run("insert into talks(one, other, count) values ($1, $2, 1) on conflict(one, other) do update set count = count + 1", one, other);
        return database.Number("select count from talks where one = $1 and other = $2", one, other);
    }

    /// <summary>The one session that shows the person a notice: in the same room if there is one, else the newest. Three toasts for one post would be two too many.</summary>
    private long ShowerFor(long room) {
        return database.All($"select id, bell from processes p where isInteractive = 1 order by {Watches} desc, id desc", static row => (Id: row.GetInt64(0), Bell: row.GetString(1)), room).Find(process => bells.IsHung(process.Bell)).Id;
    }

    private List<Post> Posts(string where, string order, params object?[] values) {
        var posts = database.All($"""
            select p.id, p.at, r.name, g.name, g.kind, p.kind, p.body, p.reply, p.session, p.agent, p.model, p.branch, p.revision, p.room, p.thread, p.author, p.kind = 'ask' and not {Unanswered}, p.cue
            from posts p join rooms r on r.id = p.room join guests g on g.id = p.author
            where {where} order by {order}
            """, ReadPost, values);
        var start = Stopwatch.GetTimestamp();
        for (var i = 0; i < posts.Count; i++) {
            var post = posts[i];
            post = post with { To = database.All("select coalesce(g.name, '#' || g.id) from addressed a join guests g on g.id = a.guest where a.post = $1 order by g.name", static row => row.GetString(0), post.Id) };
            if (post.Kind is "fact") {
                var files = database.All("select path, root, hash from files where post = $1", static row => (Path: row.GetString(0), Root: row.GetString(1), Hash: row.GetString(2)), post.Id);
                if (files.Count > 0) {
                    if (!database.IsWriting) {
                        // All of them together may take as long as one, or a slow disk would keep a session waiting for each.
                        m_Judged[post.Id] = Stopwatch.GetElapsedTime(start) > s_Patience ? [] : [.. files.Select(file => HowChanged(post.RoomId, file.Path, file.Root, file.Hash)).OfType<string>()];
                    }

                    // One that nobody has looked at came in the moment before the transaction, and so did its files.
                    var changes = m_Judged.GetValueOrDefault(post.Id) ?? [];
                    post = post with { Files = [.. files.Select(static file => Texts.Plain(file.Path))], IsStale = changes.Count > 0, Changes = changes };
                }
            }

            posts[i] = post;
        }

        return posts;
    }

    /// <summary>What has happened to the files of each fact, as it was found before the transaction. In one nobody reads a file: everybody else would wait for the disk.</summary>
    private readonly Dictionary<long, List<string>> m_Judged = [];
    private static readonly TimeSpan s_Patience = TimeSpan.FromSeconds(2);

    /// <summary>Looks at the facts that a delivery to this guest will show.</summary>
    private void Judge(Row guest) {
        m_Judged.Clear();
        Posts("p.kind = 'fact' and p.id in (select post from mail where guest = $1 and state in (0, 1))", "p.id desc limit 60", guest.Id);
    }

    /// <summary>Looks at the facts that an arrival will show. The guest may not be there yet.</summary>
    private void Judge(Row? before, long room, string? task) {
        Judge(before ?? new Row(0, "", "", Agent, null, room, task, null, null, false, 0, 0, 0, false, 0, null, 0, 0, false));
        var guest = before is null ? new Row(0, "", "", Agent, null, room, task, null, null, false, 0, 0, 0, false, 0, null, 0, 0, false) : before with { Room = room, Task = task ?? before.Task };
        FactsFor(guest, before is null ? 0 : Math.Max(before.Greeted, before.Seen));
    }

    /// <summary>What happened to a file since it was written about, or null.</summary>
    private string? HowChanged(long room, string path, string root, string hash) {
        // The reader's own worktree counts, if they stand in the same project and it has the file at all: another branch may not. Then the one it was written in,
        // and when that has been merged and cleaned up, the project itself.
        // A path from an old board may lead anywhere, and is looked at like any other.
        var now = m_Home.Room == room && !Path.IsPathRooted(path) ? Facts.HashOf(Path.Join(m_Home.Folder, path)) : null;
        now ??= Facts.HashOf(Path.IsPathRooted(path) ? path : Path.Join(Disk.HasFolder(root) ? root : MainFolder(room) ?? root, path));
        return now switch {
            null => $"{Texts.Foreign(path)} is gone",
            Facts.Unknown => null,
            _ when now != hash => $"{Texts.Foreign(path)} has changed since",
            _ => null
        };
    }

    /// <summary>Where the project itself stands, going by the places that are known for it.</summary>
    private string? MainFolder(long room) {
        return database.All("select path from places where room = $1", static row => row.GetString(0), room).Select(static place => place.EndsWith("/.git", StringComparison.Ordinal) ? place[..^5] : place).FirstOrDefault(Disk.HasFolder);
    }

    private static Post ReadPost(SqliteDataReader row) {
        var kind = row.GetString(5);
        return new Post(row.GetInt64(0), row.GetInt64(1), row.GetString(2), row.GetString(3), row.GetString(4), kind, row.GetString(6), row.MaybeNumber(7), [], null, null, kind is "ask" ? row.GetInt64(16) is 1 : null,
            new Stamp(row.Maybe(8), row.Maybe(9), row.Maybe(10), row.Maybe(11), row.Maybe(12))) { RoomId = row.GetInt64(13), Thread = row.GetInt64(14), AuthorId = row.GetInt64(15), When = row.Maybe(17)?.Replace("\n", ", ", StringComparison.Ordinal) };
    }
}
