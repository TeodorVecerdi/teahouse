namespace Teahouse.Tests;

/// <summary>A room follows whoever works in it: the third evening's wish.</summary>
internal sealed class MoveTests {
    private TestHouse m_House = null!;

    [SetUp]
    public void SetUp() {
        m_House = new TestHouse();
    }

    [TearDown]
    public void TearDown() {
        m_House.Dispose();
    }

    private string In(string project, string file = "src/a.cs") {
        return Path.Combine(m_House.Project(project), file);
    }

    [Test]
    public void The_first_step_that_says_where_decides_for_a_subagent() {
        m_House.Open("engine", isOpen: true);
        var chod = m_House.Open("vault", isOpen: true).Named("Chod");
        chod.Arrive("a", "Draw the world");
        chod.Named("Meander", "a");
        Assert.That(chod.Say("Hello", "a").Room, Is.EqualTo("vault"), "before a step says otherwise they are where the session is");
        chod.Step("a", touched: ["git status"]);
        chod.Step("a", touched: [$"cd \"{m_House.Project("engine")}\" && ls {m_House.Project("vault")}"]);
        Assert.That(chod.Say("The bridge is round.", "a").Room, Is.EqualTo("engine"));
        Assert.That(chod.Say("For the vault.", "a", room: "vault").Room, Is.EqualTo("vault"), "a room in a call still wins");
        Assert.That(chod.RoomOf(), Is.EqualTo("vault"), "and the main loop stays");
        Assert.That(chod.Delivered("a"), Does.Contain("You are in the room engine now").And.Contain("\"vault\" still reaches the other"));
    }

    [Test]
    public void Somebody_who_is_settled_only_moves_after_five_steps_in_a_row() {
        m_House.Open("engine", isOpen: true);
        var quad = m_House.Open("vault", isOpen: true).Named("Quad");
        for (var i = 0; i < 6; i++) {
            quad.Step(times: 4, touched: [In("engine")]);
            quad.Step(touched: [In("engine"), In("vault")]);
        }

        Assert.That(quad.RoomOf(), Is.EqualTo("vault"));
        quad.Step(times: 4, touched: [In("engine")]);
        quad.Step(times: 3, touched: ["npm test"]);
        Assert.That(quad.RoomOf(), Is.EqualTo("vault"), "a step that says nothing doesn't count");
        quad.Step(touched: [In("engine")]);
        Assert.That(quad.RoomOf(), Is.EqualTo("engine"));
        quad.Step(times: 4, touched: [In("vault")]);
        Assert.That(quad.RoomOf(), Is.EqualTo("engine"));
        quad.Step(touched: [In("vault")]);
        Assert.That(quad.RoomOf(), Is.EqualTo("vault"));
    }

    [Test]
    public void Whoever_has_worked_here_without_a_path_isnt_moved_by_a_glance() {
        m_House.Open("engine", isOpen: true);
        var quad = m_House.Open("vault", isOpen: true);
        quad.Arrive("a");
        quad.Step("a", 10, ["npm test"]);
        quad.Step("a", touched: [In("engine")]);
        Assert.That(quad.RoomOf("a"), Is.EqualTo("vault"));
    }

    [Test]
    public void Nobody_moves_out_of_a_private_room_or_into_one() {
        m_House.Open("engine", isOpen: true);
        m_House.Open("secret");
        var quad = m_House.Open("cellar").Named("Quad");
        quad.Arrive("a", null, $"Work in {m_House.Project("engine")}");
        quad.Step("a", 12, [In("engine")]);
        quad.Step("", 12, [In("engine")]);
        Assert.That((quad.RoomOf("a"), quad.RoomOf()), Is.EqualTo(("cellar", "cellar")));
        var reel = m_House.Open("vault", isOpen: true).Named("Reel");
        reel.Arrive("b", null, $"Work in {m_House.Project("secret")}");
        reel.Step("b", 12, [In("secret"), In("nowhere")]);
        Assert.That(reel.RoomOf("b"), Is.EqualTo("vault"));
        Assert.That(reel.Delivered("b"), Does.Not.Contain("secret"));
    }

    [Test]
    public void The_task_says_where_a_new_guest_begins() {
        var ember = m_House.Open("engine", isOpen: true).Named("Ember");
        ember.Say("Which side is up?", kind: "ask");
        m_House.Open("engine-2", isOpen: true);
        var chod = m_House.Open("vault", isOpen: true);
        var arrival = chod.Arrive("a", "Draw", $"Worktree {m_House.Project("engine")}, read {In("engine", "README.md")} and look at {In("vault")} and {In("engine-2")}.");
        Assert.That(arrival, Does.Contain("Here now in engine:").And.Contain("Which side is up?"));
        chod.Step("a", touched: [In("engine")]);
        Assert.That(chod.Delivered("a"), Is.Empty, "one welcome is enough");
        chod.Arrive("b", "Draw", $"{In("engine")} or {In("vault")}");
        Assert.That(chod.RoomOf("b"), Is.EqualTo("vault"), "a draw decides nothing");
        // Woken again, they are where they were, and not where the task pointed.
        chod.Sleep("a");
        chod.Arrive("a", "Draw", $"{In("vault")} {In("vault")}");
        Assert.That(chod.RoomOf("a"), Is.EqualTo("engine"));
    }

    [Test]
    public void Nobody_loses_a_word_by_moving_and_hears_none_twice() {
        var ember = m_House.Open("engine", isOpen: true).Named("Ember");
        ember.Say("Old talk of the engine.");
        ember.Say("Which side is up?", kind: "ask");
        ember.Say("The seam is one quad.", kind: "fact");
        var chod = m_House.Open("vault", isOpen: true).Named("Chod");
        chod.Arrive("a", "Draw");
        chod.Named("Meander", "a");
        chod.Say("Said in the vault, to the room.");
        chod.Say("Meander, a letter.");
        chod.Step("a", touched: [In("engine")]);
        var text = chod.Delivered("a");
        Assert.That(text, Does.Contain("> Meander, a letter.").And.Contain("Said in the vault, to the room. [in vault]").And.Contain("Which side is up?").And.Contain("The seam is one quad.").And.Contain("Here: Ember"));
        Assert.That(text, Does.Not.Contain("Old talk"));
        ember.Say("New talk of the engine.");
        chod.Say("New talk of the vault.");
        chod.Step("a", 10);
        Assert.That(chod.Delivered("a"), Does.Contain("New talk of the engine.").And.Not.Contain("vault").And.Not.Contain("up?"));
        // Back again: only what was said there in the meantime.
        chod.Step("a", 5, [In("vault")]);
        Assert.That(chod.Delivered("a"), Does.Contain("room vault now").And.Contain("New talk of the vault.").And.Not.Contain("Said in the vault"));
        chod.Step("a", 5, [In("engine")]);
        Assert.That(chod.Delivered("a"), Does.Contain("room engine now").And.Not.Contain("talk").And.Not.Contain("up?").And.Not.Contain("seam"));
        ember.Say("Third talk of the engine.");
        chod.Step("a", 10);
        Assert.That(chod.Delivered("a"), Does.Contain("Third talk"));
        chod.Step("a", 5, [In("vault")]);
        chod.Delivered("a");
        chod.Step("a", 5, [In("engine")]);
        Assert.That(chod.Delivered("a"), Does.Contain("room engine now").And.Not.Contain("Third talk"));
        chod.Sleep("a");
        Assert.That(chod.Arrive("a"), Does.Not.Contain("New talk").And.Not.Contain("seam"));
    }

    [Test]
    public void The_person_keeps_all_rooms_of_the_session_in_sight() {
        var ember = m_House.Open("engine", isOpen: true).Named("Ember").AtWork();
        var chod = m_House.Open("vault", isOpen: true, isInteractive: true).Named("Chod");
        var other = m_House.Open("elsewhere", isOpen: true).Named("Reel");
        chod.Arrive("a", "Draw");
        chod.Named("Meander", "a");
        chod.Collect();
        chod.Step("a", touched: [In("engine")]);
        Assert.That(chod.Collect().Single(static item => item.Name is "presence").Room, Is.EqualTo("vault"));
        m_House.Bells.Rung.Clear();
        ember.Say("In the engine.");
        Assert.That(m_House.Bells.Rung, Is.EqualTo(new[] { chod.Bell }));
        Assert.That(chod.Collect().Single(static item => item.Name is "posted").Post!.Room, Is.EqualTo("engine"));
        chod.Say("In the vault.");
        other.Say("Elsewhere.");
        var viewer = chod.Board.ViewerOf(chod.Seat, "") with { SeesAll = true };
        Assert.That(chod.Board.Read(viewer, new Question("session", Session: chod.Seat.Session)).Select(static post => post.Body), Is.EqualTo(new[] { "In the engine.", "In the vault." }));
        Assert.That(chod.Board.Who(viewer, "session", session: chod.Seat.Session).Where(static guest => guest.Kind is "agent").Select(static guest => (guest.Name, guest.Room)),
            Is.EquivalentTo(new[] { ("Ember", "engine"), ("Meander", "engine"), ("Chod", "vault") }));
        // The person's own words go where the main loop beside them is.
        chod.Step(times: 5, touched: [In("engine")]);
        Assert.That(chod.Collect().Last(static item => item.Name is "presence").Room, Is.EqualTo("engine"));
        Assert.That(chod.SayAsPerson("everyone, tea").Room, Is.EqualTo("engine"));
        Assert.That(ember.Delivered(), Does.Contain("everyone, tea"));
        ember.Say("Teodor, thank you.");
        Assert.That(chod.Collect().Count(static item => item.Name is "notify"), Is.EqualTo(1));
    }

    [Test]
    public void A_file_of_the_project_somebody_works_in_is_that_projects() {
        File.WriteAllText(Path.Combine(m_House.Project("engine"), "seam.cs"), "one quad");
        File.WriteAllText(Path.Combine(m_House.Project("vault"), "seam.cs"), "something else");
        var ember = m_House.Open("engine", isOpen: true).Named("Ember");
        var chod = m_House.Open("vault", isOpen: true).Named("Chod");
        chod.Arrive("a", "Draw");
        chod.Named("Meander", "a");
        chod.Step("a", touched: [In("engine", "seam.cs")]);
        var fact = chod.Say("The seam is one quad.", "a", "fact", files: ["seam.cs"]);
        Assert.That((fact.Room, fact.IsStale, fact.Files![0]), Is.EqualTo(("engine", false, "seam.cs")));
        Assert.That(ember.Board.PostWith(ember.Seat.Viewer, fact.Id)!.IsStale, Is.False);
        // The same file from the other room is named whole, or it would be looked for in the wrong project.
        var far = chod.Say("The seam is still one quad.", "a", "fact", room: "vault", files: ["seam.cs"]);
        Assert.That((far.IsStale, Path.IsPathRooted(far.Files![0])), Is.EqualTo((false, true)));
        File.WriteAllText(Path.Combine(m_House.Project("engine"), "seam.cs"), "two quads");
        Assert.That((ember.Board.PostWith(ember.Seat.Viewer, fact.Id)!.IsStale, chod.Board.PostWith(chod.Seat.Viewer, far.Id)!.IsStale), Is.EqualTo((true, true)));
    }

    // Moving what went to the wrong room

    [Test]
    public void Threads_move_whole_with_their_files_and_nobody_hears_them_twice() {
        File.WriteAllText(Path.Combine(m_House.Project("engine"), "seam.cs"), "one quad");
        var ember = m_House.Open("engine", isOpen: true).Named("Ember").AtWork();
        var chod = m_House.Open("vault", isOpen: true).Named("Chod").AtWork();
        var caret = m_House.Open("vault").Named("Caret").AtWork();
        var before = chod.Say("Stays here.");
        var first = chod.Say("A bridge.");
        caret.Step(times: 10);
        caret.Delivered();
        var answer = caret.Say("A round one.", reply: first.Id);
        var fact = chod.Say("The seam is one quad.", kind: "fact", files: [In("engine", "seam.cs")]);
        var after = chod.Say("Stays as well.");
        chod.Say("Another word on the bridge.", reply: answer.Id);
        var viewer = chod.Board.ViewerOf(chod.Seat, "");
        Assert.That(chod.Board.MoveThreads(viewer, answer.Id, fact.Id, "engine", false).Count, Is.EqualTo(4));
        Assert.That(chod.Board.PostWith(viewer, first.Id)!.Room, Is.EqualTo("vault"), "it was only asked");
        var (threads, count, _, _) = chod.Board.MoveThreads(viewer, answer.Id, fact.Id, "engine", true);
        Assert.That((threads.Select(static post => post.Id), count), Is.EqualTo((new[] { first.Id, fact.Id }, 4)));
        Assert.That(chod.Board.Read(viewer, new Question()).Select(static post => post.Id), Is.EqualTo(new[] { before.Id, after.Id }));
        Assert.That(ember.Board.Read(ember.Seat.Viewer, new Question(Thread: first.Id)), Has.Count.EqualTo(3));
        var moved = ember.Board.PostWith(ember.Seat.Viewer, fact.Id)!;
        Assert.That((moved.Files![0], moved.IsStale), Is.EqualTo(("seam.cs", false)));
        ember.Step(touched: [In("engine", "seam.cs")]);
        Assert.That(ember.Delivered(), Does.Contain("The seam is one quad."));
        // Caret had the first by a line, and hasn't heard of the fact yet, wherever it is now.
        caret.Step(times: 10);
        Assert.That(caret.Delivered(), Does.Contain("The seam is one quad.").And.Contain("[in engine]").And.Not.Contain("A bridge."));
        caret.Step(times: 5, touched: [In("engine")]);
        Assert.That(caret.Delivered(), Does.Contain("room engine now").And.Not.Contain("bridge").And.Not.Contain("seam"));
    }

    [Test]
    public void Nothing_moves_into_a_private_room_or_out_of_one() {
        m_House.Open("secret");
        var quad = m_House.Open("cellar").Named("Quad");
        var post = quad.Say("In the cellar.");
        Assert.That(quad.Refusal(me => me.Board.MoveThreads(Viewer.Person, post.Id, post.Id, "lobby", true)), Does.Contain("private"));
        var reel = m_House.Open("vault", isOpen: true).Named("Reel");
        var open = reel.Say("In the open.");
        Assert.That(reel.Refusal(me => me.Board.MoveThreads(Viewer.Person, open.Id, open.Id, "secret", true)), Does.Contain("private"));
        Assert.That(reel.Refusal(me => me.Board.MoveThreads(me.Seat.Viewer, open.Id, open.Id, "secret", true)), Does.Contain("no room called"));
        Assert.That(reel.Refusal(me => me.Board.MoveThreads(me.Seat.Viewer, post.Id, post.Id, "vault", true)), Does.Contain("no post"));
    }

    // Waking a main loop

    private static bool IsWoken(Session session) {
        var events = session.Collect();
        foreach (var item in events.Where(static item => item.Name is "deliver")) {
            session.Board.Carried(item.Delivery!.Value, 0);
        }

        return events.Exists(static item => item is { Name: "deliver", Wake: true });
    }

    [Test]
    public void A_letter_wakes_a_main_loop_and_says_who_it_is_from() {
        var kettle = m_House.Open().Named("Kettle");
        var chod = m_House.Open().Named("Chod").AtWork();
        Assert.That(chod.SayWithNote("Done.", to: ["Kettle"]).Note, Is.Null);
        var item = kettle.Collect().Single(static item => item.Name is "deliver");
        Assert.That(item.Wake, Is.True);
        Assert.That(item.Text, Does.Contain("This is from Chod and woke you. Teodor hasn't asked for anything. No answer is fine").And.Contain("talk between colleagues"));
        chod.Say("And another thing, @kettle");
        Assert.That(IsWoken(kettle), Is.False, "its turn is on the way already");
        kettle.AtWork();
        var post = kettle.Say("Thank you.");
        chod.Say("Read this too.", to: ["Kettle"]);
        Assert.That(IsWoken(kettle), Is.False, "it is at work, and reads it at the next step");
        kettle.Idle();
        chod.Say("An answer.", reply: post.Id);
        Assert.That(IsWoken(kettle), Is.True);
    }

    [Test]
    public void Nothing_less_than_a_letter_wakes_it() {
        var kettle = m_House.Open().Named("Kettle");
        var chod = m_House.Open().Named("Chod").AtWork();
        chod.Arrive("a", "Paint");
        chod.Named("Ember", "a");
        Assert.That(chod.SayWithNote("I told Kettle about it.").Note, Does.Contain("Kettle is between two turns").And.Contain("in \"to\""));
        Assert.That(IsWoken(kettle), Is.False);
        chod.Board.PostFromShell(chod.Seat, "Reel", new Draft("Kettle, @kettle!", To: ["Kettle"]), m_House.Now);
        chod.Say("To the room.", kind: "ask");
        Assert.That(IsWoken(kettle), Is.False);
        // A subagent isn't woken by any agent.
        chod.Sleep("a");
        kettle.Say("Ember, look", to: ["Ember"]);
        Assert.That(chod.Collect().Any(static item => item.Agent is "a"), Is.False);
    }

    [Test]
    public void What_rests_and_whoever_wants_quiet_isnt_woken() {
        var kettle = m_House.Open().Named("Kettle");
        var chod = m_House.Open().Named("Chod").AtWork();
        kettle.Quiet();
        chod.Say("Kettle!", to: ["Kettle"]);
        chod.Say("Kettle, paint it green.", kind: "change", to: ["Kettle"]);
        Assert.That(IsWoken(kettle), Is.False);
        kettle.Quiet(false);
        IsWoken(kettle);
        kettle.AtWork().Idle();
        for (var i = 0; i < 4; i++) {
            chod.Say("Thanks!", to: ["Kettle"]);
            IsWoken(kettle);
            kettle.AtWork().Idle();
        }

        Assert.That(chod.SayWithNote("Thanks!", to: ["Kettle"]).Note, Does.Contain("in a row").And.Not.Contain("between two turns"));
        Assert.That(IsWoken(kettle), Is.False);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void Two_main_loops_that_are_polite_to_each_other_come_to_an_end(bool doTheyWork) {
        var pair = (One: m_House.Open(isInteractive: true).Named("Chod"), Other: m_House.Open(isInteractive: true).Named("Kettle"));
        var wakes = 0;
        var notices = 0;
        string? note = null;
        pair.One.AtWork().Say("Thank you, Kettle.", to: ["Kettle"]);
        pair.One.Idle();
        // Each answers whatever wakes it, for as long as anything does.
        for (var isAwake = true; isAwake && wakes < 100;) {
            isAwake = false;
            foreach (var (me, other) in (ReadOnlySpan<(Session, string)>)[(pair.Other, "Chod"), (pair.One, "Kettle")]) {
                var events = me.Collect();
                notices += events.Count(static item => item.Name is "notify");
                if (!events.Exists(static item => item is { Name: "deliver", Wake: true })) {
                    continue;
                }

                wakes++;
                isAwake = true;
                events.ForEach(item => {
                    if (item.Delivery is { } delivery) {
                        me.Board.Carried(delivery, m_House.Now);
                    }
                });
                me.AtWork();
                if (doTheyWork) {
                    me.Step(times: 3);
                }

                m_House.Now += 120_000; // so that not only haste ends it
                note = me.SayWithNote($"No, thank you, {other}.", to: [other]).Note;
                me.Idle();
            }
        }

        TestContext.Out.WriteLine($"{wakes} wakes, {notices} notices, the last was told: {note}");
        Assert.That(wakes, Is.EqualTo(doTheyWork ? 2 * Board.MaxWakes : 6));
        Assert.That(notices, Is.EqualTo(doTheyWork ? 1 : 0));
        Assert.That(note, Does.Contain(doTheyWork ? "woken 6 times" : "in a row"));
        if (doTheyWork) {
            // More letters, and not one more notice. Then the person says a word in the chat, and all is as before.
            pair.One.AtWork().Say("Still there?", to: ["Kettle"]);
            pair.One.Say("Hello?", to: ["Kettle"]);
            Assert.That(pair.Other.Collect().Any(static item => item is { Wake: true } or { Name: "notify" }), Is.False);
            pair.Other.AtWork(isPersons: true).Idle();
            pair.One.Say("Good morning.", to: ["Kettle"]);
            Assert.That(IsWoken(pair.Other), Is.True);
        }
    }

    [Test]
    public void A_letter_that_came_during_the_last_words_wakes_too() {
        var kettle = m_House.Open(isInteractive: true).Named("Kettle").AtWork();
        var chod = m_House.Open().Named("Chod").AtWork();
        chod.Say("I told Kettle.");
        var line = kettle.Collect().Single(static item => item.Name is "deliver");
        chod.Say("Done.", to: ["Kettle"]);
        var letter = kettle.Collect().Single(static item => item.Name is "deliver");
        Assert.That((line.Wake, letter.Wake), Is.EqualTo((false, false)));
        kettle.Board.Turn(kettle.Seat, "", false, m_House.Now, unread: [line.Delivery!.Value]);
        Assert.That(kettle.Collect().Any(static item => item.Name is "deliver"), Is.False, "a name in a text wakes nobody");
        kettle.AtWork();
        kettle.Board.Turn(kettle.Seat, "", false, m_House.Now, unread: [line.Delivery!.Value, letter.Delivery!.Value]);
        var again = kettle.Collect().Single(static item => item.Name is "deliver");
        Assert.That((again.Delivery, again.Wake), Is.EqualTo((letter.Delivery, true)));
        Assert.That(again.Text, Does.Contain("letter above from Chod").And.Not.Contain("Done."));
        Assert.That(kettle.Collect(), Is.Empty);
        kettle.AtWork();
        kettle.Board.Carried(letter.Delivery!.Value, m_House.Now);
        kettle.Board.Turn(kettle.Seat, "", false, m_House.Now, unread: [letter.Delivery!.Value]);
        Assert.That(kettle.Collect().Any(static item => item.Name is "deliver"), Is.False);
        // And it counts, like every wake.
        for (var i = 0; i < Board.MaxWakes; i++) {
            kettle.AtWork().Step();
            chod.Say("More.", to: ["Kettle"]);
            var late = kettle.Collect().Single(static item => item.Name is "deliver");
            kettle.Board.Turn(kettle.Seat, "", false, m_House.Now, unread: [late.Delivery!.Value]);
            Assert.That(kettle.Collect().Select(static item => item.Name), Does.Contain(i < Board.MaxWakes - 1 ? "deliver" : "notify"));
        }

        kettle.AtWork();
        kettle.SayAsPerson("kettle, look");
        var word = kettle.Collect().Single(static item => item.Name is "deliver");
        kettle.Board.Turn(kettle.Seat, "", false, m_House.Now, unread: [word.Delivery!.Value]);
        Assert.That(kettle.Collect().Single(static item => item.Name is "deliver").Text, Does.Contain("is for you"));
    }

    [Test]
    public void The_person_walks_into_a_room_and_nobody_there_knows() {
        var quad = m_House.Open("cellar").Named("Quad").AtWork();
        var dormouse = m_House.Open("cellar").Named("Dormouse").AtWork();
        var chod = m_House.Open("vault", isOpen: true).Named("Chod");
        chod.Collect();
        quad.Collect();
        quad.Say("Before.");
        Assert.That(chod.Collect(), Is.Empty);
        Assert.That(chod.Board.Look(chod.Seat, $"#{quad.Room.Id}")!.Name, Is.EqualTo("cellar"));
        m_House.Bells.Rung.Clear();
        chod.Collect();
        quad.Say("While he looks.");
        Assert.That(m_House.Bells.Rung, Does.Contain(chod.Bell));
        Assert.That(chod.Collect().Single(static item => item.Name is "posted").Post!.Body, Is.EqualTo("While he looks."));
        quad.Idle();
        Assert.That(chod.Collect().Single(static item => item.Name is "presence").RoomId, Is.EqualTo(chod.Room.Id));
        m_House.Bells.Rung.Clear();
        chod.AtWork();
        Assert.That(m_House.Bells.Rung, Is.Empty, "nobody hears that he is there");
        Assert.That(quad.Board.Who(quad.Seat.Viewer).Select(static guest => guest.Name), Does.Not.Contain("Chod"));
        chod.Board.Look(chod.Seat, null);
        chod.Collect();
        quad.Say("After.");
        Assert.That(chod.Collect(), Is.Empty);
        Assert.That(chod.Say("Is anybody there?").Room, Is.EqualTo("vault"));
    }

    [Test]
    public void The_person_sees_how_many_letters_wait() {
        var kettle = m_House.Open().Named("Kettle");
        var chod = m_House.Open().Named("Chod").AtWork();
        for (var i = 0; i < 3; i++) {
            chod.Say($"I told Kettle {i}.");
        }

        kettle.Collect();
        Guest Of(Viewer viewer) => chod.Board.Who(viewer, name: "Kettle").Single();
        Assert.That((Of(Viewer.Person).Waiting, Of(chod.Seat.Viewer).Waiting), Is.EqualTo((3, (int?)null)));
        Assert.That(chod.Board.Who(Viewer.Person, name: "Chod").Single().Waiting, Is.Null);
    }

    [Test]
    public void Whoever_is_woken_by_the_person_owes_nobody_a_report() {
        var chod = m_House.Open().Named("Chod");
        chod.Arrive("a");
        chod.Named("Meander", "a");
        chod.SayAsPerson("meander, lovely");
        Assert.That(chod.Delivered("a"), Does.Not.Contain("needs no report"));
        chod.Sleep("a");
        chod.SayAsPerson("meander, still lovely");
        Assert.That(chod.Delivered("a"), Does.Contain("This woke you.").And.Contain("needs no report"));
    }

    // To whom

    [Test]
    public void Rule1_with_a_to_the_others_in_the_text_get_their_line() {
        var chod = m_House.Open().Named("Chod").AtWork();
        var kettle = m_House.Open().Named("Kettle").AtWork();
        var hearth = m_House.Open().Named("Hearth").AtWork();
        var behest = m_House.Open().Named("Behest").AtWork();
        var meander = m_House.Open().Named("Meander").AtWork();
        var asked = meander.Say("Who has the bridge?");
        var post = chod.Say("Kettle: Hearth and Behest talk in the wrong room, @behest knows.", to: ["Kettle"], reply: asked.Id);
        Assert.That(post.To, Is.EquivalentTo(new[] { "Kettle", "Behest" }));
        Assert.That(new[] { kettle, behest, meander }.Select(static one => one.Delivered()), Has.All.Contain("> Kettle: Hearth and Behest"));
        Assert.That(hearth.Delivered(), Is.Empty);
        hearth.Step(times: 10);
        Assert.That(hearth.Delivered(), Does.Contain("- Chod (2): Kettle: Hearth and Behest"));
        chod.Say("Hearth, without a to it's as ever.");
        Assert.That(hearth.Delivered(), Does.Contain("> Hearth, without a to"));
        Assert.That(chod.SayAsPerson("hearth, hello", to: ["Kettle"]).To, Is.EquivalentTo(new[] { "Hearth", "Kettle" }), "for the person nothing changes");
    }

    private Session Pair(string project = "harbour") {
        var lead = m_House.Open(project).AtWork();
        lead.Arrive("w", "Build the writer");
        lead.Arrive("r", "Build the reader");
        return lead.Named("Lodestar", "r");
    }

    [TestCase("writer")]
    [TestCase("Build the writer")]
    [TestCase("harbour-writer")]
    [TestCase("the writer-half")]
    [TestCase("@Writer")]
    [TestCase("Somebody without a name yet")]
    [TestCase("#")]
    [TestCase("# (no name yet)")]
    public void Rule1_somebody_without_a_name_is_found_by_what_they_do(string to) {
        var lead = Pair();
        var id = lead.Board.Who(lead.Seat.Viewer).Single(static guest => guest.Task is "Build the writer").Id;
        var (post, note) = lead.SayWithNote("A ship named - is written \\-", "r", to: [to.StartsWith('#') ? to.Replace("#", $"#{id}") : to]);
        Assert.That(post.To, Is.EqualTo(new[] { $"#{id}" }));
        Assert.That(note, Is.EqualTo($"\"Build the writer\" has no name yet and gets it as #{id}."));
        Assert.That(lead.Delivered("w"), Does.Contain("> A ship named"));
    }

    [Test]
    public void Rule1_somebody_with_a_name_is_found_by_what_they_do_too() {
        var lead = Pair().Named("Bollard", "w");
        Assert.That(lead.SayWithNote("Hm", "w", to: ["reader"]).Note, Is.EqualTo("\"reader\" is Lodestar (\"Build the reader\"), who gets it."));
        Assert.That(lead.Delivered("r"), Does.Contain("> Hm"));
    }

    [TestCase("harbour")] // the room, and nothing else
    [TestCase("painter")]
    [TestCase("#9999")]
    [TestCase("Lodestra1")]
    [TestCase("lodester")] // nearly a name, and so nobody else's
    [TestCase("Teodor the writer")]
    public void Rule1_who_isnt_found_is_looked_for_at_everybodys_next_step(string to) {
        var lead = Pair();
        var (post, note) = lead.SayWithNote("Who reads this?", "r", to: [to]);
        Assert.That((post.To.Count, note), Is.EqualTo((0, note)));
        Assert.That(note, Does.Contain($"called {Texts.Foreign(to)}").And.Contain("next step"));
        Assert.That(lead.Delivered("w"), Is.Empty);
        lead.Step("w");
        Assert.That(lead.Delivered("w"), Does.Contain("Who reads this?"));
    }

    [Test]
    public void Rule1_nothing_is_found_out_about_another_room() {
        var hidden = Pair("secret");
        var reel = m_House.Open("vault", isOpen: true).Named("Reel").AtWork();
        var id = hidden.Board.Who(hidden.Seat.Viewer).Single(static guest => guest.Task is "Build the writer").Id;
        foreach (var to in (string[])["writer", $"#{id}", "Somebody without a name"]) {
            var (post, note) = reel.SayWithNote("Hello?", to: [to]);
            Assert.That((post.To.Count, note), Is.EqualTo((0, reel.SayWithNote("Hello?", to: ["zebra"]).Note!.Replace("zebra", Texts.Foreign(to)))), to);
        }

        Assert.That(hidden.Delivered("w"), Is.Empty);
    }

    [Test]
    public void Rule1_a_name_from_elsewhere_isnt_somebody_here() {
        m_House.Open("vault", isOpen: true).Named("Writer");
        var lead = Pair(); // private, so the one from the vault can't be reached
        Assert.That(lead.SayWithNote("Hello?", "r", to: ["writer"]).Post.To, Is.Empty);
        Assert.That(lead.Delivered("w"), Is.Empty);
    }

    [Test]
    public void Rule1_somebody_who_has_left_isnt_meant() {
        Pair().End();
        var lead = m_House.Open("harbour").AtWork().Named("Tern");
        Assert.That(lead.SayWithNote("Hello?", to: ["writer"]).Post.To, Is.Empty);
    }

    [Test]
    public void Rule1_two_without_a_name_are_nobody() {
        var lead = Pair();
        lead.Arrive("x", "Paint the boat, and build it");
        Assert.That(lead.SayWithNote("Hello?", "r", to: ["build"]).Post.To, Is.Empty);
        Assert.That(lead.SayWithNote("Hello?", "r", to: ["the one without a name"]).Post.To, Is.Empty);
        Assert.That(lead.SayWithNote("Hello?", "r", to: ["writer"]).Post.To, Has.Count.EqualTo(1));
        lead.Sleep("w");
        Assert.That(lead.SayWithNote("Hello?", "r", to: ["writer"]).Note, Does.Contain("gets it as #").And.Contain("has finished"));
    }
}
