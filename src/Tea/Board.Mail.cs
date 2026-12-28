namespace Teahouse;

public sealed partial class Board {
    public const int StepsUntilLines = 10;
    private const int MaxLines = 12;
    private const int MaxDelivery = 8000;
    /// <summary>What one step can have touched, and how much of each is looked at.</summary>
    private const int MaxTouched = 32;
    private const int MaxThing = 4000;
    /// <summary>Somebody whose process was lost for less than this has not been away: the mod starts it again.</summary>
    private const long Blink = 10 * Minute;

    /// <summary>A batch of tool calls is done: the guest has worked. True when that is news to the others, who thought they were free, wanted quiet or worked elsewhere.</summary>
    /// <param name="touched">The commands and paths of the batch. They are compared with what the facts are about, and not kept.</param>
    public bool Step(Seat seat, string agent, long now, IReadOnlyList<string>? touched = null) {
        touched = [.. (touched ?? []).Take(MaxTouched).Select(static thing => Texts.Cut(thing, MaxThing, ""))];
        var worked = touched.Count is 0 ? [] : Places.Of(touched);
        var (rooms, released) = database.Write(() => {
            var me = Me(seat, agent, now);
            var before = me.Room;
            me = Follow(seat, me, worked);
            database.Run("delete from talks where one = $1 or other = $1", me.Id);
            ComeUp(me, touched, worked, now);
            var released = new List<long>();
            foreach (var (guest, author) in database.All("select distinct m.guest, p.author from mail m indexed by resting join posts p on p.id = m.post where m.state = 3 and (m.guest = $1 or p.author = $1)", static row => (row.GetInt64(0), row.GetInt64(1)), me.Id)) {
                if (!IsHurried(guest, author, now)) {
                    database.Run("update mail as m set state = 0 where state = 3 and guest = $1 and (select author from posts where id = m.post) = $2", guest, author);
                    released.Add(guest);
                }
            }

            var isNews = me.IsFree || me.Room != before;
            if (me.IsQuiet && (now - me.QuietSince >= MaxQuiet || HasCommitted(touched))) {
                EndQuiet(me, true);
                me = Find(me.Id);
                isNews = true;
            }

            // With nothing unseen, the next look starts from here and not from the last delivery, which may be a year of the guest's own posts ago.
            // In quiet there may be some that they weren't told of.
            var hasLines = HasLines(me);
            database.Run("update guests set lastSeen = $2, isFree = 0, isWoken = 0, waited = $3, seen = $4 where id = $1", me.Id, now,
                !hasLines ? 0 : HasLines(me, "and (p.kind = 'ask' or p.isUrgent)") ? StepsUntilLines : me.Waited + 1, hasLines || me.IsQuiet ? me.Seen : LastPost);
            return (isNews ? (long[])[before, me.Room] : [], released);
        });
        foreach (var room in rooms.Distinct()) {
            RingRoom(room, seat);
        }

        if (released.Count > 0) {
            RingRoom(-1, seat, released);
        }

        return rooms.Length > 0;
    }

    /// <summary>The text has reached the agent.</summary>
    public void Carried(long delivery, long now) {
        database.Write(() => {
            database.Run("update deliveries set carriedAt = $2 where id = $1", delivery, now);
            database.Run("update mail set state = 2 where delivery = $1", delivery);
            database.Run("update notes set state = 2 where delivery = $1", delivery);
        });
    }

    /// <summary>What the board itself has to tell a guest.</summary>
    private void Tell(long guest, string text, bool isUrgent) {
        database.Run("insert into notes(guest, text, isUrgent) values ($1, $2, $3)", guest, text, isUrgent);
    }

    /// <summary>Everything this process has to tell now. Empty when nothing is new.</summary>
    /// <param name="hasPresence">False to leave out who is here, which nothing but a coming or going changes.</param>
    public List<Event> Collect(Seat seat, long now, bool hasPresence = true) {
        var events = new List<Event>(seat.Pending);
        seat.Pending.Clear();
        foreach (var post in Posts($"p.id > $1 and ($2 = 0 or p.room in ($2, {Lobby}, $4) or p.room in (select room from guests where session = $3))", "p.id", seat.Announced, seat.Room, seat.Session, seat.Look)) {
            events.Add(new Event("posted") { Post = post });
            seat.Announced = post.Id;
        }

        if (seat.Session is not null) {
            Notify(seat, now, events);
            // Somebody who wants quiet hears the person and a change. Somebody asleep, or whose process is lost, is only sent for by the person, and somebody who has left by nobody.
            foreach (var guest in database.All($"""
                select {RowColumns} from guests g where process = $1 and isAsleep = 0
                    and (waited >= {StepsUntilLines} or iif(quietSince > 0, exists (select 1 from mail m indexed by waiting join posts p on p.id = m.post where m.guest = g.id and m.state < 2 and m.state = 0 and {Passing}),
                        exists (select 1 from mail indexed by waiting where guest = g.id and state < 2 and state = 0) or exists (select 1 from notes where guest = g.id and state < 2 and state = 0 and isUrgent)))
                    or session = $2 and agent <> '' and isAsleep <> {HasLeft} and (isAsleep = {Sleeps} or process is null or process <> $1)
                    and exists (select 1 from mail m indexed by waiting join posts p on p.id = m.post join guests a on a.id = p.author where m.guest = g.id and m.state < 2 and m.state = 0 and a.kind = 'person')
                """, ReadRow, seat.Process, seat.Session)) {
                Judge(guest);
                events.AddRange(database.Write(() => Deliver(seat, guest, now)));
            }
        }

        if (hasPresence) {
            var guests = Guests("$1 = 0 and $2 or g.room = $3 or g.session = $4 or g.room = $5 or g.room in (select room from guests where session = $4)", "g.id", 0, seat.Room is 0, seat.Room, seat.Session, seat.Look).FindAll(static guest => guest.State is not Guest.Gone);
            var key = string.Join('\n', guests.Select(static guest => $"{guest.Id} {guest.Name} {guest.State} {guest.Quiet} {guest.RoomId}"));
            if (key != seat.Here) {
                seat.Here = key;
                // Where the main loop is, which is what the pane beside it shows first.
                var room = seat.Room is 0 ? new Room(0, "", false) : FindRoom(ViewerOf(seat, "").Room);
                events.Add(new Event("presence") { Room = room.Name, RoomId = room.Id is 0 ? null : room.Id, Here = [.. guests.Where(guest => guest is { IsHere: true, Name: not null } && (seat.Room is 0 || guest.RoomId == room.Id)).Select(static guest => guest.Name!).Order(StringComparer.OrdinalIgnoreCase)] });
            }
        }

        return events;
    }

    private void Notify(Seat seat, long now, List<Event> events) {
        var posts = Posts("p.id in (select post from notices where process = $1 and shownAt is null)", "p.id", seat.Process);
        if (posts.Count is 0) {
            return;
        }

        database.Run("update notices set shownAt = $2 where process = $1 and shownAt is null", seat.Process, now);
        events.Add(posts is [var post]
            ? new Event("notify") { Title = $"{post.From} in {Texts.Foreign(post.Room, 60)}", Text = Texts.Cut(post.Body.Replace('\n', ' '), 200, "…"), Post = post }
            : new Event("notify") { Title = "Teahouse", Text = $"{posts.Count} posts for you, from {string.Join(", ", posts.Select(static post => post.From).Distinct())}" });
    }

    private List<Event> Deliver(Seat seat, Row guest, long now) {
        var isKept = guest.QuietSince is 0;
        var (posts, rest) = Waiting(guest, isKept ? MaxKept : MaxDelivery);
        if (!isKept) {
            // They follow at the next step.
            rest = [];
        }

        var notes = guest.IsQuiet ? [] : Notes(guest);
        var (lines, more) = Lines(guest, MaxLines);
        // Whoever has just been told what this is needs only a reminder. After an hour much has been said, or forgotten.
        var isKnown = database.Number("select exists (select 1 from (select guest, at from deliveries order by id desc limit 500) where guest = $1 and at > $2)", guest.Id, now - 60 * Minute) is 1;
        var isCall = posts.Count > 0 && database.Number("select isCall from posts where id = $1", posts[^1].Id) is 1;
        // The person sits beside this very chat, and would read the same answer in two places.
        var neighbour = guest.Agent is "" ? posts.Find(post => post.FromKind is Person && database.Number("select 1 from posts where id = $1 and pane = $2", post.Id, guest.Session) is 1) : null;
        // In quiet nothing may be counted as seen but what is sent.
        var delivery = Hand(guest, [.. posts, .. rest, .. guest.IsQuiet ? lines : []], lines, notes, now);
        var isPersons = posts.Exists(post => IsCalled(guest, post));
        var (caller, isHeldBack) = isPersons ? default : Call(guest, posts);
        var occasion = new Occasion(isKnown, isCall, isKept, neighbour?.From, guest.IsAsleep && guest.Agent is not "", caller, NameOfPerson);
        List<Event> events = [new("deliver") {
            Delivery = delivery,
            Agent = guest.Agent is "" ? null : guest.Agent,
            Text = Texts.Delivery(posts, rest, notes.Select(static note => note.Text), lines, more, guest.Room, occasion, now),
            Wake = isPersons || caller is not null
        }];
        if (isHeldBack) {
            events.AddRange(HeldBack(seat, guest));
        }

        return events;
    }

    /// <summary>The first posts in a guest's mail, as many as fit and at least one, and the others.</summary>
    private (List<Post> Posts, List<Post> Later) Waiting(Row guest, int length) {
        var posts = Posts($"p.id in (select post from mail where guest = $1 and state = 0) {(guest.IsQuiet ? $"and {Passing}" : "")}", $"p.id limit {(guest.QuietSince is 0 ? 500 : 50)}", guest.Id);
        var count = 0;
        while (count < posts.Count && (length -= posts[count].Body.Length + 100) >= 0 || count is 0 && posts.Count > 0) {
            count++;
        }

        return (posts[..count], posts[count..]);
    }

    private List<(long Id, string Text)> Notes(Row guest) {
        return database.All("select id, text from notes where guest = $1 and state = 0 order by id", static row => (row.GetInt64(0), row.GetString(1)), guest.Id);
    }

    /// <summary>Notes that these posts and all lines are on their way.</summary>
    private long Hand(Row guest, List<Post> posts, List<Post> lines, List<(long Id, string Text)> notes, long now) {
        database.Run("insert into deliveries(guest, at, seenBefore) values ($1, $2, $3)", guest.Id, now, guest.Seen);
        var delivery = database.LastId;
        foreach (var post in posts) {
            database.Run("insert into mail(guest, post, state, delivery) values ($1, $2, 1, $3) on conflict(guest, post) do update set state = 1, delivery = $3", guest.Id, post.Id, delivery);
        }

        foreach (var (id, _) in notes) {
            database.Run("update notes set state = 1, delivery = $2 where id = $1", id, delivery);
        }

        foreach (var line in lines) {
            database.Run("update mail set state = 1, delivery = $3 where guest = $1 and post = $2 and state = 5", guest.Id, line.Id, delivery);
        }

        database.Run("update guests set seen = $2, waited = 0, quietSince = $3 where id = $1", guest.Id, guest.IsQuiet ? guest.Seen : LastPost, guest.IsQuiet ? guest.QuietSince : null);
        return delivery;
    }

    /// <summary>What was said in the room, but not to this guest, since they were last told. Wants the guest as $1, the room as $2 and the last they saw as $3.</summary>
    private const string Unseen = "p.room = $2 and p.id > $3 and p.author <> $1 and not exists (select 1 from mail m where m.guest = $1 and m.post = p.id)";

    /// <summary>The same from the rooms they were in before, and what they need to know where they have come to.</summary>
    private const string Brought = "p.id in (select post from mail indexed by linesWaiting where guest = $1 and state = 5)";

    /// <summary>The newest of it, and how many more there were.</summary>
    private (List<Post> Lines, long More) Lines(Row guest, int count) {
        var unseen = $"({Unseen} or {Brought}){(guest.IsQuiet ? $" and {Passing}" : "")}";
        var lines = Posts(unseen, $"p.id desc limit {count}", guest.Id, guest.Room, guest.Seen);
        lines.Reverse();
        return (lines, lines.Count < count ? 0 : database.Number($"select count(*) from posts p where {unseen}", guest.Id, guest.Room, guest.Seen) - count);
    }

    /// <summary>An ask that names nobody is a line like the others, but it goes out at the next step: whoever asks is stuck now, and may not know a name to call.</summary>
    private bool HasLines(Row guest, string which = "") {
        return database.Number($"select exists (select 1 from posts p where {Unseen} {which} {(guest.IsQuiet ? $"and {Passing}" : "")}) or exists (select 1 from posts p where {Brought} {which} {(guest.IsQuiet ? $"and {Passing}" : "")}) {(which is "" && !guest.IsQuiet ? "or exists (select 1 from notes where guest = $1 and state = 0)" : "")}", guest.Id, guest.Room, guest.Seen) is 1;
    }

    /// <summary>Puts what was sent and never carried back into the mailbox. False when there was nothing.</summary>
    private bool TakeBack(long guest, long now) {
        if (database.All("select min(seenBefore) from deliveries where guest = $1 and carriedAt is null", static row => row.MaybeNumber(0), guest)[0] is not { } seen) {
            return false;
        }

        database.Run("update guests set seen = min(seen, $2) where id = $1", guest, seen);
        database.Run("update mail set state = 0, delivery = null where guest = $1 and state = 1", guest);
        database.Run("update notes set state = 0, delivery = null where guest = $1 and state = 1", guest);
        database.Run("update deliveries set carriedAt = $2 where guest = $1 and carriedAt is null", guest, now);
        return true;
    }

    /// <summary>What a guest reads first, or an empty string when there is nothing to tell.</summary>
    private string Arrival(Row? before, Row guest, long now) {
        // What was sent to a process that is gone, and never carried, is new again.
        if (TakeBack(guest.Id, now)) {
            guest = Find(guest.Id);
        }

        if (guest.IsQuiet && before is { IsAsleep: false } && now - before.LastSeen < Blink) {
            // Only the process is new, and they are still in the middle of it. What may be said follows this.
            return "";
        }

        if (guest.QuietSince is not null) {
            EndQuiet(guest, false);
            guest = Find(guest.Id);
        }

        var isBack = before is { IsAsleep: false, Process: not null } && now - before.LastSeen < Blink;
        var viewer = new Viewer(guest.Room);
        // A guest who only lost their process knows who is here.
        var here = isBack ? [] : Guests($"g.room = $3 and {Visible} and g.id <> $4 and g.isAsleep = 0", "g.name is null, g.lastSeen desc limit 40", viewer.Room, viewer.SeesAll, guest.Room, guest.Id).FindAll(static other => other.IsHere && (other.Name ?? other.Task) is not null);
        // Their own room's posts have been shown to somebody who was here, at least as lines.
        var known = before is null ? 0 : Math.Max(guest.Greeted, guest.Seen);
        var asks = Posts($"p.kind = 'ask' and {Unanswered} and p.id > iif(p.room = $1, $5, $4) and p.author <> $3 and p.room in ($1, {Lobby}) and $2 is not null and not exists (select 1 from mail where guest = $3 and post = p.id)", "p.id desc limit 20", viewer.Room, false, guest.Id, guest.Greeted, known);
        var facts = Facts.Rank(FactsFor(guest, known), guest.Task, guest.Room).Take(8).ToList();
        // A post in the lobby is for everybody's next arrival. It's old news after a few days.
        var lobby = Posts($"p.room = {Lobby} and p.kind not in ('ask', 'fact') and p.id > $2 and p.at > $3 and p.author <> $1 and not exists (select 1 from mail where guest = $1 and post = p.id)", "p.id desc limit 5", guest.Id, guest.Greeted, now - 7 * 24 * 60 * Minute);
        var (lines, more) = before is null ? ([], 0) : Lines(guest, 5);
        lines.RemoveAll(line => asks.Exists(post => post.Id == line.Id) || facts.Exists(post => post.Id == line.Id));
        var (waiting, _) = Waiting(guest, int.MaxValue);
        var notes = Notes(guest);
        // Whoever started a subagent is the one it has most to say to, and without a name of its own it is known by its number.
        var lead = guest.Agent is "" ? null : Find(guest.Session, "") is { } starter ? starter.Name ?? $"#{starter.Id}" : null;
        var arrival = new Arrival(guest.Name, before is not null, database.Text("select name from guests where kind = 'person'"), FindRoom(guest.Room), here, waiting, [.. notes.Select(static note => note.Text)], asks, facts, lobby, lines, more, now) { Number = guest.Id, Lead = lead };
        var text = arrival.Write(out var taken);
        // What didn't fit follows at once, whole.
        var delivery = Hand(guest, waiting[..taken], lines, notes, now);
        Carried(delivery, now);
        if (text is "") {
            // It was told nothing, so it doesn't know yet what the teahouse is.
            database.Run("delete from deliveries where id = $1", delivery);
        }

        database.Run("update guests set greeted = $2 where id = $1", guest.Id, LastPost);
        return text;
    }

    /// <summary>The newest facts of the room and the lobby, and those from open rooms that speak of the same things as the task.</summary>
    private List<Post> FactsFor(Row guest, long known) {
        const string isNew = "p.kind = 'fact' and p.id > iif(p.room = $1, $5, $4) and p.author <> $3 and not exists (select 1 from mail where guest = $3 and post = p.id)";
        var facts = Posts($"{isNew} and p.room in ($1, {Lobby}) and $2 is not null", "p.id desc limit 40", guest.Room, false, guest.Id, guest.Greeted, known);
        var words = Facts.Words(guest.Task).Take(16).Select(static word => $"\"{word}\"").ToList();
        if (words.Count > 0) {
            facts.AddRange(Posts($"{isNew} and {Visible} and p.room not in ($1, {Lobby}) and p.id in (select rowid from words where words match $6)", "p.id desc limit 40", guest.Room, false, guest.Id, guest.Greeted, known, string.Join(" OR ", words)));
        }

        return facts;
    }
}
