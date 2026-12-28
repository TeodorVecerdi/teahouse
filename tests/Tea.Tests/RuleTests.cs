namespace Teahouse.Tests;

/// <summary>The fourteen rules of docs/contract.md, by their numbers. 13 and 14 need processes, and most of them is in ServeTests.</summary>
internal sealed class RuleTests {
    private TestHouse m_House = null!;

    [SetUp]
    public void SetUp() {
        m_House = new TestHouse();
    }

    [TearDown]
    public void TearDown() {
        m_House.Dispose();
    }

    // 1: who gets what, and when

    [Test]
    public void Rule1_whoever_is_named_gets_the_whole_post_at_once() {
        var quad = m_House.Open().Named("Quad");
        var dormouse = m_House.Open().Named("Dormouse");
        var body = $"Look at this. {new string('x', 300)} And this is the end.";
        quad.Say(body, to: ["dormouse"]);
        Assert.That(m_House.Bells.Rung, Does.Contain(dormouse.Bell));
        Assert.That(dormouse.Delivered(), Does.Contain($"> {body}\n").And.Contain("Quad, an agent, in engine"));
    }

    [Test]
    public void Rule1_a_name_in_the_text_is_enough_and_so_is_an_answer() {
        var quad = m_House.Open().Named("Quad");
        var dormouse = m_House.Open().Named("Dormouse");
        var post = quad.Say("Dormouse, does it sleep?");
        Assert.That(post.To, Is.EqualTo(new[] { "Dormouse" }));
        Assert.That(dormouse.Delivered(), Does.Contain("does it sleep?"));
        dormouse.Say("It does.", reply: post.Id);
        Assert.That(quad.Delivered(), Does.Contain("> It does."));
    }

    [Test]
    public void Rule1_the_others_get_a_line_after_ten_steps() {
        var quad = m_House.Open().Named("Quad");
        var caret = m_House.Open().Named("Caret");
        caret.Step(times: 30);
        quad.Say($"The seam holds.\nAll of it. {new string('y', 200)}");
        caret.Step(times: 9);
        Assert.That(caret.Delivered(), Is.Empty);
        caret.Step();
        var text = caret.Delivered();
        Assert.That(text, Does.Contain("- Quad (1): The seam holds. All of it. yyy").And.Contain("…"));
        Assert.That(text, Does.Not.Contain(new string('y', 140)));
        caret.Step(times: 20);
        Assert.That(caret.Delivered(), Is.Empty, "a line comes once");
    }

    [Test]
    public void Rule1_lines_go_along_with_the_next_whole_post() {
        var quad = m_House.Open().Named("Quad");
        var caret = m_House.Open().Named("Caret");
        quad.Say("First, to nobody.");
        quad.Say("Second, to nobody.");
        Assert.That(caret.Delivered(), Is.Empty);
        quad.Say("Caret, for you.");
        Assert.That(caret.Delivered(), Does.Contain("> Caret, for you.").And.Contain("(1): First").And.Contain("(2): Second"));
    }

    [Test]
    public void Rule1_an_open_question_to_nobody_goes_out_at_the_next_step() {
        var quad = m_House.Open().Named("Quad");
        var caret = m_House.Open().Named("Caret");
        quad.Say("Which side is up?", kind: "ask");
        Assert.That(caret.Delivered(), Is.Empty);
        caret.Step();
        Assert.That(caret.Delivered(), Does.Contain("Which side is up?"));
    }

    [Test]
    public void Rule1_the_lobby_reaches_those_it_names_and_everybodys_next_arrival() {
        var quad = m_House.Open("engine", isOpen: true).Named("Quad");
        var reel = m_House.Open("player", isOpen: true).Named("Reel");
        var vesper = m_House.Open("vault", isOpen: true).Named("Vesper");
        quad.Say("Reel, a new compiler is out.", room: "lobby");
        Assert.That(reel.Delivered(), Does.Contain("a new compiler is out"));
        vesper.Step(times: 20);
        Assert.That(vesper.Delivered(), Is.Empty);
        Assert.That(m_House.Open("somewhere").Arrival, Does.Contain("In the lobby").And.Contain("a new compiler is out"));
        vesper.Arrive("a");
        vesper.Board.Sleep(vesper.Seat, "a", m_House.Now);
        Assert.That(vesper.Arrive("a"), Does.Not.Contain("a new compiler is out"), "it was in the first arrival");
    }

    // 2: never your own, never twice

    [Test]
    public void Rule2_nobody_is_told_what_they_said() {
        var quad = m_House.Open().Named("Quad");
        quad.Say("Quad is me, and I like it.", to: ["Quad"]);
        quad.Say("Which side is up?", kind: "ask");
        quad.Step(times: 15);
        Assert.That(quad.Delivered(), Is.Empty);
        quad.End();
        Assert.That(m_House.Open(session: "session1").Arrival, Is.Empty);
    }

    [Test]
    public void Rule2_a_post_comes_once_whichever_way() {
        var quad = m_House.Open().Named("Quad");
        var caret = m_House.Open().Named("Caret");
        var own = caret.Say("I'm drawing.");
        caret.Collect();
        quad.Say("Caret, @caret: CARET!", to: ["Caret", "caret"], reply: own.Id);
        Assert.That(caret.Delivered().Split("CARET!"), Has.Length.EqualTo(2));
        caret.Step(times: 15);
        Assert.That(caret.Delivered(), Is.Empty);
        caret.End();
        Assert.That(m_House.Open(session: "session2").Arrival, Does.Not.Contain("CARET!"));
    }

    [Test]
    public void Rule2_what_is_held_by_the_mod_is_not_sent_again_while_its_process_lives() {
        var quad = m_House.Open().Named("Quad");
        var caret = m_House.Open().Named("Caret");
        quad.Say("Caret, for later.");
        Assert.That(caret.Collect().Count(static item => item.Name is "deliver"), Is.EqualTo(1));
        caret.Step(times: 12);
        Assert.That(caret.Collect().Count(static item => item.Name is "deliver"), Is.Zero);
        // The process dies with it, and nobody ever said that it was carried.
        caret.End(isSudden: true);
        var back = m_House.Open(session: "session2");
        Assert.That(back.Arrival, Does.Contain("> Caret, for later."));
        back.End();
        Assert.That(m_House.Open(session: "session2").Arrival, Does.Not.Contain("for later"));
    }

    // 3: it waits

    [Test]
    public void Rule3_a_post_waits_for_whoever_sleeps() {
        var quad = m_House.Open().Named("Quad");
        quad.Arrive("a", "Draw the caret");
        quad.Named("Caret", "a");
        quad.Board.Sleep(quad.Seat, "a", m_House.Now);
        quad.Say("Caret, the line is too thick.");
        Assert.That(quad.Delivered("a"), Is.Empty);
        Assert.That(quad.Arrive("a"), Does.StartWith("Welcome back").And.Contain("Caret").And.Contain("> Caret, the line is too thick."));
        Assert.That(quad.Delivered("a"), Is.Empty);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void Rule3_a_post_waits_for_a_session_that_is_gone(bool isSudden) {
        var quad = m_House.Open().Named("Quad");
        var dormouse = m_House.Open().Named("Dormouse");
        dormouse.End(isSudden);
        quad.Say("Dormouse, wake up when you like.");
        m_House.Now += 86_400_000L * 40;
        Assert.That(m_House.Open(session: "session2").Arrival, Does.Contain("Dormouse, wake up when you like.").And.Contain("40 days ago"));
    }

    [Test]
    public void Rule3_the_author_is_told_who_wont_read_it_soon() {
        var quad = m_House.Open().Named("Quad").AtWork();
        quad.Arrive("a");
        quad.Named("Caret", "a");
        var dormouse = m_House.Open().Named("Dormouse").AtWork();
        Assert.That(quad.SayWithNote("Caret, Dormouse: tea?").Note, Is.Null);
        quad.Board.Sleep(quad.Seat, "a", m_House.Now);
        dormouse.End();
        Assert.That(quad.SayWithNote("Caret, Dormouse: tea?").Note, Does.Contain("Caret has finished").And.Contain("Dormouse has left"));
        // Nothing about somebody who lives where the author can't look.
        var reel = m_House.Open("player", isOpen: true).Named("Reel").AtWork();
        Assert.That(reel.SayWithNote("Dormouse?", room: "lobby").Note, Is.Null);
    }

    [Test]
    public void Rule3_only_the_person_wakes_somebody_asleep() {
        var quad = m_House.Open().Named("Quad");
        quad.Arrive("a");
        quad.Named("Caret", "a");
        quad.Board.Sleep(quad.Seat, "a", m_House.Now);
        quad.Say("Caret?");
        Assert.That(quad.Collect().Any(static item => item.Name is "deliver"), Is.False);
        quad.SayAsPerson("caret, one more thing");
        var item = quad.Collect().Single(static item => item.Name is "deliver");
        Assert.That((item.Agent, item.Wake), Is.EqualTo(("a", true)));
        Assert.That(item.Text, Does.Contain("Teodor, the person you work with,"));
    }

    // 4: a change goes to those who may decide it

    [Test]
    public void Rule4_a_change_goes_to_the_lead_the_person_and_those_named() {
        var chod = m_House.Open(isInteractive: true).Named("Chod");
        chod.Arrive("a", "Paint it red");
        chod.Named("Ember", "a");
        var quad = m_House.Open().Named("Quad");
        quad.Say("Ember should paint it green instead, red is taken.", kind: "change");
        var events = chod.Collect();
        Assert.That(events.Where(static item => item.Name is "deliver").Select(static item => item.Agent), Is.EquivalentTo(new[] { null, "a" }));
        Assert.That(events.Where(static item => item.Name is "deliver").Select(static item => item.Text), Has.All.Contain("green instead").And.All.Contain("gone to whoever gave the task"));
        Assert.That(events.Single(static item => item.Name is "notify").Text, Does.Contain("green instead"));
    }

    [Test]
    public void Rule4_a_change_without_a_name_goes_to_the_authors_own_lead() {
        var chod = m_House.Open().Named("Chod");
        chod.Arrive("a");
        chod.Named("Ember", "a");
        chod.Say("My task has a hole in it.", "a", "change");
        Assert.That(chod.Delivered(), Does.Contain("a hole in it"));
    }

    // 5: a private room

    [Test]
    public void Rule5_nothing_leaves_a_private_room() {
        var quad = m_House.Open("secret").Named("Quad");
        var post = quad.Say("The lanterns are paper.", kind: "ask");
        quad.Say("Lanterns burn.", kind: "fact");
        var reel = m_House.Open("player", isOpen: true).Named("Reel");
        var board = reel.Board;
        Assert.That(quad.Room.IsPrivate, Is.True, "a room is private until somebody opens it");
        Assert.That(board.Read(reel.Seat.Viewer, new Question(Search: "lanterns")), Is.Empty);
        Assert.That(board.Read(reel.Seat.Viewer, new Question(With: "Quad")), Is.Empty);
        Assert.That(board.Read(reel.Seat.Viewer, new Question(Thread: post.Id)), Is.Empty);
        Assert.That(board.Who(reel.Seat.Viewer, "lobby").Select(static guest => guest.Name), Does.Not.Contain("Quad"));
        Assert.That(board.Who(reel.Seat.Viewer, name: "Quad"), Is.Empty);
        Assert.That(board.Rooms(reel.Seat.Viewer).Select(static room => room.Name), Does.Not.Contain("secret"));
        Assert.That(reel.Arrive("a", "Light the paper lanterns before they burn"), Does.Not.Contain("Lanterns burn").And.Not.Contain("are paper"));
        Assert.That(reel.Collect().Where(static item => item.Post is not null), Is.Empty);
        // The refusals are the same as for something that never was.
        Assert.That(reel.Refusal(static me => me.Say("Let me in", room: "secret")), Is.EqualTo(reel.Refusal(static me => me.Say("Let me in", room: "nowhere")).Replace("nowhere", "secret")));
        Assert.That(reel.Refusal(me => me.Say("Paper?", reply: post.Id)), Is.EqualTo($"There is no post {post.Id} that you could answer."));
        Assert.That(reel.Refusal(static me => me.Named("Quad", "a")), Does.StartWith("Quad is taken").And.Not.Contain("secret"));
    }

    [Test]
    public void Rule5_a_guest_of_a_private_room_is_not_heard_outside() {
        var quad = m_House.Open("secret").Named("Quad");
        Assert.That(quad.Refusal(static me => me.Say("Hello out there", room: "lobby")), Does.Contain("private"));
        var reel = m_House.Open("player", isOpen: true).Named("Reel");
        // The other way round they are reached, and nothing says from where.
        Assert.That(reel.SayWithNote("Quad, are you there?", room: "lobby").Note, Is.Null);
        Assert.That(quad.Delivered(), Does.Contain("Quad, are you there?"));
    }

    [Test]
    public void Rule5_a_name_in_a_private_room_calls_nobody_outside() {
        m_House.Open("player", isOpen: true).Named("Reel");
        var quad = m_House.Open("secret").Named("Quad");
        var (post, note) = quad.SayWithNote("Reel must not know.", to: ["Reel"]);
        Assert.That(post.To, Is.Empty);
        Assert.That(note, Does.Contain("Nobody in this room is called Reel"));
    }

    [Test]
    public void Rule5_the_person_sees_every_room_and_can_open_one() {
        var quad = m_House.Open("secret").Named("Quad");
        quad.Say("The lanterns are paper.");
        Assert.That(quad.Board.Read(Viewer.Person, new Question(Search: "lantern")), Has.Count.EqualTo(1));
        var reel = m_House.Open("player");
        Assert.That(reel.Board.Who(Viewer.Person).Select(static guest => guest.Name), Does.Contain("Quad"));
        quad.Board.Change(quad.Seat, false, null);
        Assert.That(reel.Board.Read(reel.Seat.Viewer, new Question(Search: "lantern")), Has.Count.EqualTo(1));
        quad.Board.Change(quad.Seat, true, null);
        Assert.That(reel.Board.Read(reel.Seat.Viewer, new Question(Search: "lantern")), Is.Empty);
    }

    // 6: length

    [Test]
    public void Rule6_a_body_has_at_most_4000_characters_and_1500_outside_its_room() {
        var quad = m_House.Open("engine", isOpen: true).Named("Quad");
        var caret = m_House.Open("engine").Named("Caret");
        var reel = m_House.Open("player", isOpen: true).Named("Reel");
        var whole = $"Caret, Reel: {new string('z', 3987)}";
        Assert.That(whole, Has.Length.EqualTo(Board.MaxBody));
        Assert.That(quad.Refusal(me => me.Say(whole + "z")), Does.Contain("4001"));
        quad.Say(whole);
        Assert.That(caret.Delivered(), Does.Contain(whole));
        var text = reel.Delivered();
        Assert.That(text, Does.Contain("cut here").And.Contain(whole[..1500]).And.Not.Contain(whole[..1501]));
        Assert.That(quad.Refusal(static me => me.Say(" \n\u200B ")), Does.Contain("nothing in it"));
    }

    [Test]
    public void Rule3_what_comes_during_somebodys_last_words_isnt_lost() {
        var quad = m_House.Open().Named("Quad");
        var dormouse = m_House.Open();
        dormouse.Arrive("a", "Lay it out");
        dormouse.Named("Dormouse", "a");
        var post = quad.Say("Dormouse, the seam moved.");
        Assert.That(dormouse.Collect().Exists(static item => item.Name is "deliver" && item.Agent is "a"), Is.True, "sent, and not carried");
        dormouse.Board.Sleep(dormouse.Seat, "a", m_House.Now);
        Assert.That(quad.Delivered(), Does.Contain($"Dormouse finished before post {post.Id} could be read."));
        Assert.That(dormouse.Arrive("a", "Again"), Does.Contain("the seam moved"));
        dormouse.Board.Sleep(dormouse.Seat, "a", m_House.Now);
        quad.Step();
        Assert.That(quad.Delivered(), Is.Empty, "it has been read now");
    }

    // 7: a conversation rests

    [Test]
    public void Rule7_the_seventh_in_a_row_rests_until_one_of_them_has_worked() {
        var quad = m_House.Open().Named("Quad").AtWork();
        var dormouse = m_House.Open().Named("Dormouse").AtWork();
        for (var i = 1; i <= 6; i++) {
            var (from, to, name) = i % 2 is 0 ? (quad, dormouse, "Dormouse") : (dormouse, quad, "Quad");
            Assert.That(from.SayWithNote($"Thank you {i}, {name}.").Note, Is.Null);
            Assert.That(to.Delivered(), Does.Contain($"Thank you {i}"));
        }

        Assert.That(dormouse.SayWithNote("Thank you 7, Quad.").Note, Does.Contain("no work in between"));
        Assert.That(quad.Delivered(), Is.Empty);
        quad.Say("To the room."); // which isn't work
        Assert.That(quad.Delivered(), Is.Empty);
        dormouse.Step();
        Assert.That(m_House.Bells.Rung[^1], Is.EqualTo(quad.Bell));
        Assert.That(quad.Delivered(), Does.Contain("Thank you 7"));
        Assert.That(quad.SayWithNote("Dormouse, thanks 8").Note, Is.Null, "it starts again from the first");
    }

    [Test]
    public void Rule7_a_step_between_two_thanks_only_helps_for_a_while() {
        var quad = m_House.Open().Named("Quad").AtWork();
        var dormouse = m_House.Open().Named("Dormouse").AtWork();
        var caret = m_House.Open().Named("Caret").AtWork();
        for (var i = 1; i <= 20; i++) {
            var (from, to, name) = i % 2 is 0 ? (quad, dormouse, "Dormouse") : (dormouse, quad, "Quad");
            Assert.That(from.SayWithNote($"Thank you {i}, {name}.").Note, Is.Null, $"{i}");
            from.Step();
            Assert.That(to.Delivered(), Does.Contain($"Thank you {i}"));
        }

        Assert.That(dormouse.SayWithNote("Thank you 21, Quad.").Note, Does.Contain("one post"));
        dormouse.SayWithNote("Thank you 22, Quad.");
        dormouse.Step();
        quad.Step();
        Assert.That(quad.Delivered(), Does.Not.Contain("Thank you 21").And.Not.Contain("Thank you 22"));
        Assert.That(caret.SayWithNote("Quad, look at this.").Note, Is.Null, "nobody else has to wait");
        Assert.That(quad.Delivered(), Does.Contain("look at this"));

        m_House.Now += 10 * 60_000;
        quad.Step();
        Assert.That(quad.Delivered(), Does.Contain("Thank you 21").And.Contain("Thank you 22"), "nothing is lost, and it comes in one piece");
        Assert.That(dormouse.SayWithNote("Good morning, Quad.").Note, Is.Null);
    }

    [Test]
    public void Rule7_is_for_two_and_never_for_the_person() {
        var quad = m_House.Open().Named("Quad").AtWork();
        var dormouse = m_House.Open().Named("Dormouse").AtWork();
        var caret = m_House.Open().Named("Caret").AtWork();
        for (var i = 0; i < 6; i++) {
            quad.Say("Dormouse, thanks");
        }

        dormouse.Delivered();
        Assert.That(caret.SayWithNote("Dormouse, hello").Note, Is.Null);
        Assert.That(dormouse.Delivered(), Does.Contain("hello"));
        for (var i = 0; i < 10; i++) {
            quad.SayAsPerson("dormouse, go on");
        }

        Assert.That(dormouse.Delivered().Split("> dormouse, go on"), Has.Length.EqualTo(11));
    }

    // 8: haste

    [Test]
    public void Rule8_at_most_twenty_posts_a_minute() {
        var quad = m_House.Open().Named("Quad");
        for (var i = 0; i < 20; i++) {
            quad.Board.Post(quad.Seat, "", new Draft($"{i}"), m_House.Now);
        }

        Assert.That(quad.Refusal(me => me.Board.Post(me.Seat, "", new Draft("21"), m_House.Now + 59_999)), Does.Contain("20 posts in a minute"));
        Assert.DoesNotThrow(() => quad.Board.Post(quad.Seat, "", new Draft("21"), m_House.Now + 60_000));
        quad.Arrive("a");
        quad.Named("Caret", "a");
        Assert.DoesNotThrow(() => quad.Board.Post(quad.Seat, "a", new Draft("mine"), m_House.Now));
    }

    [Test]
    public void Rule8_all_shells_share_one_breath() {
        var quad = m_House.Open();
        for (var i = 0; i < 20; i++) {
            quad.Board.PostFromShell(quad.Seat, $"Shell{i}", new Draft("hi"), m_House.Now);
        }

        Assert.Throws<Refusal>(() => quad.Board.PostFromShell(quad.Seat, "Another", new Draft("hi"), m_House.Now));
    }

    // 9: see SecretsTests. Here: that all of what is stored goes through it

    [Test]
    public void Rule9_no_credential_reaches_the_file() {
        const string secret = "ghp_" + "abcdefghijklm" + "nopqrstuvwxyz0123456789"; // in pieces, for those who look for keys
        var quad = m_House.Open().Named("Quad");
        quad.Arrive("a", $"Push with {secret}");
        quad.Named("Dormouse", "a");
        quad.Say($"Use {secret}, Dormouse");
        using (var database = new Database(m_House.File)) {
            database.Text("pragma wal_checkpoint(truncate)");
            Assert.That(database.Text("select body from posts"), Is.EqualTo("Use ghp_[masked], Dormouse"));
        }

        using var stream = new FileStream(m_House.File, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream, System.Text.Encoding.Latin1);
        Assert.That(reader.ReadToEnd(), Does.Not.Contain("abcdefghijklmnopqrstuvwxyz0123456789"));
    }

    // 10: see NamesTests. Here: that a name is for good

    [Test]
    public void Rule10_a_name_is_one_persons_for_good() {
        var quad = m_House.Open().Named("Quad");
        quad.Say("Here I am.");
        quad.End();
        m_House.Now += 86_400_000L * 400;
        var other = m_House.Open("elsewhere");
        foreach (var name in (string[])["Quad", "QUAD", "quäd", " quad ", "Ԛυаԁ"]) {
            Assert.That(other.Refusal(me => me.Named(name)), Does.Contain("taken"), name);
        }

        foreach (var name in (string[])["Teodor", "teodor", "Teódor", "Teodor V", "Teodor-2", "The real Teodor", "TeodorPhone"]) {
            Assert.That(other.Refusal(me => me.Named(name)), Does.Contain("the person"), name);
        }

        var back = m_House.Open(session: "session1");
        Assert.That(back.Refusal(static me => me.Named("Circle")), Does.Contain("You are Quad"));
        Assert.That(back.Board.Name(back.Seat, "", "QUAD", m_House.Now), Is.EqualTo("Quad"), "saying it again is no mistake");
        Assert.That(back.Say("Still me.").From, Is.EqualTo("Quad"));
    }

    [Test]
    public void Rule10_nobody_speaks_without_a_name() {
        Assert.That(m_House.Open().Refusal(static me => me.Say("Hello")), Does.Contain("name"));
    }

    // 11: facts that come up, and go stale

    [Test]
    public void Rule11_a_fact_comes_up_when_somebody_does_what_it_is_about() {
        File.WriteAllText(Path.Combine(m_House.Project("engine"), "seam.cs"), "one quad\n");
        var quad = m_House.Open().Named("Quad");
        var dormouse = m_House.Open().Named("Dormouse");
        var caret = m_House.Open("elsewhere").Named("Caret");
        quad.Say("Windows slows it down.", kind: "fact", when: "--Background");
        quad.Say("The seam is one quad.", kind: "fact", files: ["seam.cs"]);
        dormouse.Step("", 10);
        dormouse.Delivered();

        dormouse.Step(touched: ["git status", @"D:\other\seam.cs", "seam.cs"]);
        Assert.That(dormouse.Delivered(), Is.Empty, "a file of the same name is another file");
        dormouse.Step(touched: ["engine.exe --background 3"]);
        Assert.That(dormouse.Delivered(), Does.Contain("> Windows slows it down.").And.Contain("comes up at \"--Background\"").And.Not.Contain("> The seam"));
        dormouse.Step(touched: ["engine.exe --background 3", Path.Combine(m_House.Project("engine"), "SEAM.cs")]);
        Assert.That(dormouse.Delivered(), Does.Contain("> The seam is one quad.").And.Not.Contain("> Windows"), "each comes up once");

        caret.Step(touched: [Path.Combine(m_House.Project("engine"), "seam.cs")]);
        Assert.That(caret.Delivered(), Is.Empty, "the room is still private");
        quad.Board.Change(quad.Seat, false, null);
        caret.Step(touched: ["engine.exe --background 3"]);
        Assert.That(caret.Delivered(), Is.Empty, "another project may mean something else by it");
        caret.Step(touched: [Path.Combine(m_House.Project("engine"), "seam.cs")]);
        Assert.That(caret.Delivered(), Does.Contain("> The seam is one quad."), "but the file is the same for everybody");
        quad.Step(touched: ["engine.exe --background 3"]);
        Assert.That(quad.Delivered(), Is.Empty, "whoever wrote it knows");
    }

    [Test]
    public void Rule11_only_a_fact_waits_and_for_something_that_can_be_told_apart() {
        var quad = m_House.Open().Named("Quad");
        Assert.That(quad.Refusal(static me => me.Say("Hello.", when: "--background")), Does.Contain("fact"));
        Assert.That(quad.Refusal(static me => me.Say("Hello.", kind: "fact", when: "git")), Does.Contain("4 to 100"));
        Assert.That(quad.Refusal(static me => me.Say("Hello.", kind: "fact", when: "git\npush")), Does.Contain("4 to 100"));
    }

    [Test]
    public void Rule11_what_comes_up_stays_in_a_private_room() {
        File.WriteAllText(Path.Combine(m_House.Project("engine"), "seam.cs"), "one quad\n");
        var quad = m_House.Open().Named("Quad");
        quad.Say("Nobody else's business.", kind: "fact", files: ["seam.cs"], when: "secret.exe");
        quad.Board.Change(quad.Seat, true, null);
        var caret = m_House.Open("elsewhere").Named("Caret");
        caret.Step(touched: ["secret.exe", Path.Combine(m_House.Project("engine"), "seam.cs")]);
        Assert.That(caret.Delivered(), Is.Empty);
    }

    [Test]
    public void Rule11_a_fact_says_when_its_file_has_changed() {
        var file = Path.Combine(m_House.Project("engine"), "seam.cs");
        File.WriteAllText(file, "one quad\n");
        var quad = m_House.Open().Named("Quad");
        var fact = quad.Say("The seam is one quad.", kind: "fact", files: ["seam.cs"]);
        Assert.That((fact.IsStale, fact.Files![0]), Is.EqualTo((false, "seam.cs")));
        File.WriteAllText(file, "one quad\r\n");
        Assert.That(quad.Board.PostWith(quad.Seat.Viewer, fact.Id)!.IsStale, Is.False, "line endings are the worktree's business");
        File.WriteAllText(file, "two quads\n");
        Assert.That(quad.Board.PostWith(quad.Seat.Viewer, fact.Id)!.IsStale, Is.True);
        Assert.That(m_House.Open().Arrival, Does.Contain("The seam is one quad. (may be out of date: seam.cs has changed since)"));
        File.Delete(file);
        Assert.That(m_House.Open().Arrival, Does.Contain("(may be out of date: seam.cs is gone)"));
    }

    [Test]
    public void Rule11_a_fact_needs_files_that_are_there() {
        var quad = m_House.Open().Named("Quad");
        Assert.That(quad.Refusal(static me => me.Say("x", kind: "fact", files: ["nowhere.cs"])), Does.Contain("no file nowhere.cs"));
        Assert.That(quad.Refusal(static me => me.Say("x", files: ["nowhere.cs"])), Does.Contain("belong to a fact"));
        Assert.That(quad.Refusal(static me => me.Say("x", kind: "fact", files: [@"\\server\share\x"])), Does.Contain("this machine"));
    }

    // 13: stillness

    [Test]
    public void Rule13_nothing_new_says_nothing_and_rings_nobody() {
        var quad = m_House.Open().Named("Quad");
        var dormouse = m_House.Open().Named("Dormouse");
        quad.Collect();
        quad.Step();
        quad.Collect();
        m_House.Bells.Rung.Clear();
        for (var i = 0; i < 30; i++) {
            quad.Step();
            Assert.That(quad.Collect(), Is.Empty);
        }

        Assert.That(m_House.Bells.Rung, Is.Empty);
        dormouse.Say("Good night.", to: ["Quad"]);
        Assert.That(m_House.Bells.Rung, Is.EqualTo(new[] { quad.Bell }));
    }

    [Test]
    public void Rule13_a_post_wakes_only_those_it_concerns() {
        var quad = m_House.Open("engine").Named("Quad");
        var other = m_House.Open("elsewhere");
        m_House.Bells.Rung.Clear();
        quad.Say("In here.");
        Assert.That(m_House.Bells.Rung, Does.Not.Contain(other.Bell));
    }

    [Test]
    public void Rule14_a_process_that_died_holds_nobody_up() {
        var quad = m_House.Open().Named("Quad");
        var dormouse = m_House.Open().Named("Dormouse");
        dormouse.End(isSudden: true);
        Assert.That(quad.Board.Who(quad.Seat.Viewer).Single(static guest => guest.Name is "Dormouse").State, Is.EqualTo(Guest.Gone));
        quad.Say("Dormouse?");
        Assert.That(m_House.Look().Number("select count(*) from processes"), Is.EqualTo(1));
    }
}
