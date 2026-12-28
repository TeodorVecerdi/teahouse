namespace Teahouse.Tests;

/// <summary>Who was told, who is woken, who wants quiet, and one answer: what the second evening asked for.</summary>
internal sealed class QuietTests {
    private TestHouse m_House = null!;

    [SetUp]
    public void SetUp() {
        m_House = new TestHouse();
    }

    [TearDown]
    public void TearDown() {
        m_House.Dispose();
    }

    private static int Deliveries(Session session, string agent = "") {
        return session.Collect().Count(item => item.Name is "deliver" && (item.Agent ?? "") == agent);
    }

    // Reach and wake

    [Test]
    public void The_person_is_told_who_has_it_and_who_sleeps() {
        var quad = m_House.Open().Named("Quad");
        foreach (var name in (string[])["Caret", "Ember"]) {
            quad.Arrive(name);
            quad.Named(name, name);
            quad.Sleep(name);
        }

        quad.Arrive("nameless", "Paint");
        quad.Arrive("sleeper", "Sweep");
        quad.Sleep("sleeper");
        var gone = m_House.Open().Named("Reel");
        gone.End();
        m_House.Open("elsewhere").Named("Vesper");
        var ids = quad.Board.Who(quad.Seat.Viewer).Where(static guest => guest is { Name: null, Kind: "agent" }).ToDictionary(static guest => guest.State, static guest => $"#{guest.Id}");
        var reach = quad.Reach("@everyone, do you see this?");
        Assert.That(reach.Told, Is.EquivalentTo(new[] { "Quad", ids[Guest.Working] }));
        Assert.That(ids.Keys, Is.EqualTo(new[] { Guest.Working }), "the one that finished without a word is on no list");
        Assert.That(reach.Asleep, Is.EquivalentTo(new[] { "Caret", "Ember" }));
    }

    [Test]
    public void Everyone_is_the_room_and_from_the_lobby_every_room() {
        var quad = m_House.Open("engine").Named("Quad");
        var reel = m_House.Open("player").Named("Reel"); // private, both of them
        quad.Arrive("a");
        quad.Named("Caret", "a");
        quad.Sleep("a");
        reel.Arrive("b");
        reel.Named("Ember", "b");
        reel.Sleep("b");
        Assert.That(quad.Reach("everyone?").Asleep, Is.EqualTo(new[] { "Caret" }));
        var reach = quad.Reach("everyone?", room: "lobby");
        Assert.That((reach.Told.Order(), reach.Asleep.Order()), Is.EqualTo((new[] { "Quad", "Reel" }, new[] { "Caret", "Ember" })));
    }

    [Test]
    public void Without_a_call_nobody_is_left_to_wake() {
        var quad = m_House.Open().Named("Quad");
        quad.Arrive("a");
        quad.Named("Caret", "a");
        quad.Sleep("a");
        var reach = quad.Reach("The build is green.");
        Assert.That((reach.Told, reach.Asleep.Count), Is.EqualTo((new[] { "Quad" }, 0)));
        // A name wakes by itself, and the note doesn't say otherwise.
        var (_, note, named) = quad.Board.PostAsPerson(quad.Seat, new Draft("Caret, look"), m_House.Now);
        Assert.That((named.Told, named.Asleep.Count, note), Is.EqualTo((new[] { "Caret" }, 0, (string?)null)));
        Assert.That(quad.Collect().Single(static item => item.Agent is "a").Wake, Is.True);
    }

    [Test]
    public void Wake_reaches_each_sleeper_once() {
        var quad = m_House.Open().Named("Quad");
        quad.Arrive("a");
        quad.Named("Caret", "a");
        quad.Sleep("a");
        var (post, _, _) = quad.Board.PostAsPerson(quad.Seat, new Draft("Everyone, tea."), m_House.Now);
        Assert.That(Deliveries(quad, "a"), Is.Zero);
        var pane = m_House.Open("elsewhere");
        m_House.Bells.Rung.Clear();
        var reach = pane.Board.Wake(pane.Seat, post.Id, m_House.Now);
        Assert.That((reach.Told.Order(), reach.Asleep.Count), Is.EqualTo((new[] { "Caret", "Quad" }, 0)));
        Assert.That(m_House.Bells.Rung, Is.EqualTo(new[] { quad.Bell }));
        var item = quad.Collect().Single(static item => item.Name is "deliver");
        Assert.That((item.Agent, item.Wake), Is.EqualTo(("a", true)));
        Assert.That(item.Text, Does.Contain("> Everyone, tea."));
        quad.Board.Carried(item.Delivery!.Value, m_House.Now);
        quad.Arrive("a");
        quad.Sleep("a");
        m_House.Bells.Rung.Clear();
        pane.Board.Wake(pane.Seat, post.Id, m_House.Now);
        Assert.That(m_House.Bells.Rung, Is.Empty);
        Assert.That(Deliveries(quad, "a"), Is.Zero);
    }

    [Test]
    public void Only_what_the_person_wrote_wakes() {
        var quad = m_House.Open().Named("Quad");
        quad.Arrive("a");
        quad.Sleep("a");
        var post = quad.Say("Everyone, look!");
        Assert.That(quad.Refusal(me => me.Board.Wake(me.Seat, post.Id, m_House.Now)), Does.Contain("Only what the person"));
        Assert.That(quad.Refusal(me => me.Board.Wake(me.Seat, 99, m_House.Now)), Does.Contain("no post 99"));
        var calm = quad.SayAsPerson("The build is green.");
        Assert.That(quad.Board.Wake(quad.Seat, calm.Id, m_House.Now).Asleep, Is.Empty);
        Assert.That(Deliveries(quad, "a"), Is.Zero);
    }

    // 15: quiet

    [Test]
    public void Rule15_all_that_was_kept_comes_in_one_piece_after_the_commit() {
        var quad = m_House.Open().Named("Quad");
        var meander = m_House.Open().Named("Meander");
        var file = Path.Combine(m_House.Project("engine"), "shader.hlsl");
        File.WriteAllText(file, "x");
        // From before the quiet: a post that rests, and a line.
        for (var i = 1; i <= 7; i++) {
            quad.Say($"Meander, before {i}");
        }

        meander.Delivered();
        meander.Quiet();
        quad.Say("Shaders like whole numbers.", kind: "fact", files: ["shader.hlsl"]);
        quad.Say("Which side is up?", kind: "ask");
        quad.Say("To the room.");
        for (var i = 1; i <= 7; i++) {
            Assert.That(quad.SayWithNote($"Meander, during {i}").Note, Does.StartWith("Meander has asked for quiet until a commit.").And.Not.Contain("in a row"));
        }

        for (var i = 0; i < 15; i++) {
            meander.Step(touched: [file, "git status && git log --grep commit", "git diff"]);
            quad.Step();
            Assert.That(meander.Collect().Where(static item => item.Name is "deliver"), Is.Empty);
        }

        meander.Step(touched: ["cd D:/x && git add -A && git -C \"D:/my x\" commit -m 'Bow'"]);
        var text = meander.Delivered();
        Assert.That(text, Does.Contain("Your quiet is over").And.Contain("Meander, before 7").And.Contain("Which side is up?").And.Contain("To the room.").And.Contain("Shaders like whole numbers."));
        for (var i = 1; i <= 7; i++) {
            Assert.That(text, Does.Contain($"> Meander, during {i}\n"));
        }

        meander.Step(times: 15, touched: [file]);
        Assert.That(meander.Delivered(), Is.Empty, "it was one piece");
        Assert.That(quad.SayWithNote("Meander, after").Note ?? "", Does.Not.Contain("quiet"));
    }

    [Test]
    public void Rule15_more_than_fits_is_named_and_still_one_piece() {
        var quad = m_House.Open().Named("Quad");
        var meander = m_House.Open().Named("Meander");
        meander.Quiet();
        for (var i = 1; i <= 15; i++) {
            m_House.Now += 60_000;
            quad.Say($"Meander, number {i}. {new string('x', 3000)}");
        }

        meander.Quiet(false);
        var item = meander.Collect().Single(static item => item.Name is "deliver");
        Assert.That(item.Text, Has.Length.LessThan(20_000).And.Contain($"> Meander, number 1. {new string('x', 3000)}\n").And.Contain("- Quad (15): Meander, number 15. xxx").And.Contain("more than fits here"));
        meander.Board.Carried(item.Delivery!.Value, m_House.Now);
        meander.Step(times: 12);
        Assert.That(meander.Delivered(), Is.Empty);
    }

    [Test]
    public void Rule15_the_person_and_a_change_get_through_and_take_nothing_along() {
        var quad = m_House.Open().Named("Quad").AtWork();
        var chod = m_House.Open().Named("Chod").AtWork();
        chod.Arrive("m");
        chod.Named("Meander", "m");
        chod.Quiet(agent: "m");
        quad.Say("Meander, a word.");
        quad.Say("To the room.");
        Assert.That(quad.SayWithNote("Meander should paint it green.", kind: "change").Note, Is.Null);
        Assert.That(chod.Delivered("m"), Does.Contain("paint it green").And.Not.Contain("a word").And.Not.Contain("To the room"));
        Assert.That(quad.Board.PostAsPerson(quad.Seat, new Draft("meander, it's lovely"), m_House.Now).Note, Is.Null);
        var text = chod.Delivered("m");
        Assert.That(text, Does.Contain("it's lovely").And.Not.Contain("a word").And.Not.Contain("To the room"));
        // What the person says to the room is a line to a subagent, after ten steps as ever, and nothing else comes with it.
        quad.SayAsPerson("The build is green.");
        chod.Step("m", 9);
        Assert.That(chod.Delivered("m"), Is.Empty);
        chod.Step("m");
        Assert.That(chod.Delivered("m"), Does.Contain("- Teodor (5): The build is green.").And.Not.Contain("To the room"));
        chod.Step("m", 12);
        Assert.That(chod.Delivered("m"), Is.Empty);
        chod.Quiet(false, "m");
        Assert.That(chod.Delivered("m"), Does.Contain("> Meander, a word.").And.Contain("To the room.").And.Not.Contain("green"));
    }

    [Test]
    public void Rule15_it_ends_at_the_first_step_after_twenty_minutes() {
        var quad = m_House.Open().Named("Quad");
        var meander = m_House.Open().Named("Meander");
        meander.Quiet();
        var start = m_House.Now;
        quad.Say("Meander, tea?");
        m_House.Now = start + Board.MaxQuiet / 2;
        meander.Quiet(); // which doesn't begin the time again
        m_House.Now = start + Board.MaxQuiet - 1001;
        meander.Step();
        Assert.That(meander.Delivered(), Is.Empty);
        m_House.Now = start + Board.MaxQuiet + 60_000;
        Assert.That(meander.Delivered(), Is.Empty, "a step has to see it, there is no clock");
        meander.Step();
        Assert.That(meander.Delivered(), Does.Contain("> Meander, tea?"));
        Assert.That(quad.Board.Who(quad.Seat.Viewer, name: "Meander").Single().Quiet, Is.Null);
    }

    [Test]
    public void Rule15_it_ends_when_the_guest_falls_asleep() {
        var quad = m_House.Open().Named("Quad");
        quad.Arrive("m");
        quad.Named("Meander", "m");
        quad.Quiet(agent: "m");
        quad.Say("Meander, tea?");
        quad.Sleep("m");
        Assert.That(quad.Board.Who(quad.Seat.Viewer, name: "Meander").Single().Quiet, Is.Null);
        Assert.That(quad.Arrive("m"), Does.Contain("> Meander, tea?"));
        quad.Say("Meander, more?");
        Assert.That(quad.Delivered("m"), Does.Contain("more?"));
    }

    [Test]
    public void Rule15_what_rested_before_and_a_single_line_come_with_the_end() {
        var quad = m_House.Open().Named("Quad");
        var meander = m_House.Open().Named("Meander");
        for (var i = 1; i <= 7; i++) {
            quad.Say($"Meander, number {i}");
        }

        Assert.That(meander.Delivered(), Does.Not.Contain("number 7"));
        meander.Quiet();
        meander.Quiet(false);
        Assert.That(meander.Delivered(), Does.Contain("number 7"));
        meander.Quiet();
        quad.Say("To the room.");
        meander.Step(touched: ["git commit"]);
        Assert.That(meander.Delivered(), Does.Contain("To the room."), "not ten steps later");
    }

    [Test]
    public void Rule15_what_gets_through_takes_no_news_of_the_board_along() {
        var quad = m_House.Open().Named("Quad");
        var meander = m_House.Open().Named("Meander");
        quad.Arrive("a", "Paint");
        quad.Named("Ember", "a");
        meander.Say("Ember, which side is up?", to: ["Ember"]);
        meander.Quiet();
        // Handed over and never read, which the author is told.
        quad.Collect();
        quad.Sleep("a");
        quad.SayAsPerson("meander, it's lovely");
        Assert.That(meander.Delivered(), Does.Contain("lovely").And.Not.Contain("finished before"));
        meander.Quiet(false);
        Assert.That(meander.Delivered(), Does.Contain("Ember finished before"));
    }

    [Test]
    public void A_subagent_whose_process_was_lost_is_woken_by_the_person() {
        var chod = m_House.Open(session: "s").Named("Chod");
        chod.Arrive("a");
        chod.Named("Caret", "a");
        chod.End(isSudden: true);
        chod = m_House.Open(session: "s");
        Assert.That(chod.Reach("caret, are you well?").Told, Is.EqualTo(new[] { "Caret" }));
        Assert.That(chod.Collect().Single(static item => item.Name is "deliver").Agent, Is.EqualTo("a"));
    }

    [Test]
    public void Rule15_nothing_was_kept_and_nothing_is_said() {
        var meander = m_House.Open().Named("Meander");
        meander.Quiet();
        meander.Step(touched: ["git commit -m x"]);
        Assert.That(meander.Delivered(), Is.Empty);
        meander.Quiet(false);
        Assert.That(meander.Delivered(), Is.Empty);
    }

    [Test]
    public void Rule15_the_others_see_it_and_a_private_room_keeps_it() {
        var quad = m_House.Open("engine").Named("Quad");
        var meander = m_House.Open("engine").Named("Meander");
        var reel = m_House.Open("player", isOpen: true).Named("Reel");
        quad.Collect();
        meander.Quiet();
        Assert.That(quad.Collect().Select(static item => item.Name), Is.EqualTo(new[] { "presence" }));
        Assert.That(quad.Board.Who(quad.Seat.Viewer, name: "Meander").Single().Quiet, Is.True);
        Assert.That(reel.SayWithNote("Meander?", room: "lobby").Note, Is.Null);
        Assert.That(meander.Delivered(), Is.Empty);
    }

    [TestCase(true)]
    [TestCase(false)]
    public void Rule15_it_outlives_a_lost_process(bool isSudden) {
        var quad = m_House.Open().Named("Quad");
        var chod = m_House.Open(session: "s").Named("Chod");
        chod.Arrive("m");
        chod.Named("Meander", "m");
        chod.Quiet(agent: "m");
        chod.Quiet();
        quad.Say("Meander, Chod: tea?");
        quad.Say("Meander, stop painting.", kind: "change");
        chod.End(isSudden);
        m_House.Now += 2000;
        chod = m_House.Open(session: "s");
        Assert.That((chod.Arrival, chod.Arrive("m")), Is.EqualTo(("", "")));
        Assert.That(chod.Delivered("m"), Does.Contain("stop painting").And.Not.Contain("tea?"));
        chod.Quiet(false, "m");
        Assert.That(chod.Delivered("m"), Does.Contain("tea?"));
        // Not a day later: then they come back to a new piece of work.
        chod.End(isSudden);
        m_House.Now += 86_400_000;
        Assert.That(m_House.Open(session: "s").Arrival, Does.Contain("tea?"));
    }

    [Test]
    public void Rule15_what_was_sent_in_quiet_and_lost_comes_again() {
        var quad = m_House.Open().Named("Quad");
        quad.Arrive("m");
        quad.Named("Meander", "m");
        quad.Quiet(agent: "m");
        quad.SayAsPerson("The build is green.");
        quad.Step("m", 10);
        Assert.That(Deliveries(quad, "m"), Is.EqualTo(1));
        quad.Sleep("m"); // before it was carried
        Assert.That(quad.Arrive("m"), Does.Contain("The build is green."));
    }

    [TestCase("git commit", true)]
    [TestCase("git add . && git commit -F - <<'E'\nx\nE", true)]
    [TestCase("git -c user.name=\"A B\" -C D:/x --no-pager commit --amend", true)]
    [TestCase("\"C:/Program Files/Git/cmd/git.exe\" -C 'D:/my x' commit -q", true)]
    [TestCase("git commit;ls", true)]
    [TestCase("bash -lc \"cd x && git commit -m 'y z'\"", true)]
    [TestCase("$(git commit)", true)]
    [TestCase("git status\ncommit it", false)]
    [TestCase("git commit-tree HEAD^{tree}", false)]
    [TestCase("git log --grep commit", false)]
    [TestCase("git show commit", false)]
    [TestCase("git -C commit status", false)]
    [TestCase("D:/dev/git/commit.cs", false)]
    [TestCase("legit commit", false)]
    public void Rule15_knows_a_commit_when_it_sees_one(string command, bool isCommit) {
        var quad = m_House.Open().Named("Quad");
        quad.Quiet();
        quad.Step(touched: ["ls", command]);
        Assert.That(quad.Board.Who(quad.Seat.Viewer).Single(static guest => guest.Name is "Quad").Quiet, Is.EqualTo(isCommit ? null : (bool?)true));
    }

    [Test]
    public void Rule15_a_very_long_command_takes_no_time() {
        var quad = m_House.Open().Named("Quad");
        quad.Quiet();
        var start = Environment.TickCount64;
        quad.Step(touched: [$"git {string.Concat(Enumerable.Repeat("-C -C ", 50_000))}", string.Concat(Enumerable.Repeat("git -c a=", 30_000)), $"git -C \"{new string('x', 200_000)}", new string('\'', 200_001), string.Concat(Enumerable.Repeat("\"a ' ", 50_000))]);
        Assert.That(Environment.TickCount64 - start, Is.LessThan(1000));
    }

    // 11: about, which is files and pieces of commands in one field

    [Test]
    public void Rule11_about_is_sorted_into_files_and_pieces_of_commands() {
        var folder = m_House.Project("engine");
        Directory.CreateDirectory(Path.Combine(folder, "src"));
        File.WriteAllText(Path.Combine(folder, "src", "seam.cs"), "one quad");
        var quad = m_House.Open().Named("Quad");
        var caret = m_House.Open().Named("Caret");
        var (post, note) = quad.SayAbout("The seam opens in the background.", "src/seam.cs", "--background", "dotnet run");
        Assert.That((post.Files, post.When, note), Is.EqualTo((new[] { "src/seam.cs" }, "--background, dotnet run", (string?)null)));
        caret.Step(touched: ["Browse.exe --BACKGROUND"]);
        Assert.That(caret.Delivered(), Does.Contain("The seam opens in the background."));
        quad.SayAbout("Again.", Path.Combine(folder, "src", "seam.cs"), "npm run");
        caret.Step(touched: [Path.Combine(folder, "src", "seam.cs")]);
        Assert.That(caret.Delivered(), Does.Contain("> Again."));
        quad.SayAbout("The last one counts too.", "first thing", "second thing");
        caret.Step(touched: ["do the second thing now"]);
        Assert.That(caret.Delivered(), Does.Contain("The last one counts too."));
    }

    [Test]
    public void Rule11_a_mistyped_path_doesnt_pass_in_silence() {
        var quad = m_House.Open().Named("Quad");
        var (post, note) = quad.SayAbout("The seam is one quad.", "src/saem.cs", "https://example.com/a.html");
        Assert.That((post.Files, post.When), Is.EqualTo(((IReadOnlyList<string>?)null, "src/saem.cs, https://example.com/a.html")));
        Assert.That(note, Does.Contain("no file src/saem.cs here").And.Not.Contain("example"));
        Assert.That(quad.Refusal(static me => me.SayAbout("x", "ls")), Does.Contain("4 to 100"));
        Assert.That(quad.Refusal(static me => me.SayAbout("x", [.. Enumerable.Range(0, 9).Select(static i => $"thing {i}")])), Does.Contain("8 things"));
        Assert.That(quad.Refusal(me => me.Board.Post(me.Seat, "", new Draft("x", About: ["--background"]), m_House.Now)), Does.Contain("Only a fact"));
        Assert.DoesNotThrow(() => quad.SayAbout("x", @"\\server\share\x.txt"));
    }

    // 16: one answer

    [Test]
    public void Rule16_the_loop_beside_the_pane_is_told_that_one_answer_is_enough() {
        const string one = "One answer is enough, there or here.\n";
        var quad = m_House.Open().Named("Quad");
        quad.Arrive("a");
        quad.Named("Caret", "a");
        var reel = m_House.Open().Named("Reel");
        quad.SayAsPerson("everyone, do you see this?");
        Assert.That(quad.Delivered(), Does.Contain("Everybody who is here").And.EndWith(one));
        quad.SayAsPerson("caret, quad, reel: and this?");
        Assert.That(quad.Delivered(), Does.EndWith(one));
        Assert.That(quad.Delivered("a") + reel.Delivered(), Does.Not.Contain("One answer"));
        reel.Say("Quad, tea?");
        Assert.That(quad.Delivered(), Does.Not.Contain("One answer"));
        // From elsewhere nobody sits beside anybody.
        var elsewhere = quad.Board.Listen("watch", "elsewhere", m_House.Now);
        quad.Board.PostAsPerson(elsewhere, new Draft("quad, hello", Room: $"#{quad.Room.Id}"), m_House.Now);
        Assert.That(quad.Delivered(), Does.Contain("quad, hello").And.Not.Contain("One answer"));
    }
}
