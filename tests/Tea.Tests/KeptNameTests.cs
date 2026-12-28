namespace Teahouse.Tests;

/// <summary>Rule 10, the part about for how long: a name is for good once the board carries it, and kept until then for as long as its guest can come back.</summary>
internal sealed class KeptNameTests {
    private const long Day = 86_400_000;
    private TestHouse m_House = null!;

    [SetUp]
    public void SetUp() {
        m_House = new TestHouse();
    }

    [TearDown]
    public void TearDown() {
        m_House.Dispose();
    }

    /// <summary>A workflow's agent that took a name and has left.</summary>
    private Session WithWren(Action<Session>? before = null) {
        var quad = m_House.Open().Named("Quad").AtWork();
        quad.Arrive("w", "implement:kinds");
        quad.Named("Wren", "w");
        before?.Invoke(quad);
        quad.Sleep("w", hasLeft: true);
        return quad;
    }

    [Test]
    public void A_name_that_nothing_carries_goes_to_whoever_asks_once_its_guest_has_left() {
        var quad = WithWren();
        var caret = m_House.Open();
        Assert.That(caret.Board.Name(caret.Seat, "", "wren", m_House.Now), Is.EqualTo("wren"));
        var guests = caret.Board.Who(Viewer.Person).FindAll(static guest => guest.Kind is "agent");
        Assert.That(guests.Select(static guest => (guest.Name, guest.State)), Is.EquivalentTo(new[] { ((string?)"Quad", Guest.Working), ("wren", Guest.Free) }), "the one who had it is on no list, and nobody is listed twice");
        Assert.That(caret.Say("Here I am.").From, Is.EqualTo("wren"));
        // Whoever had it hears of it if they ever come back, and picks another.
        Assert.That(quad.Arrive("w"), Does.Contain("Wren").And.Contain("has gone to somebody else"));
        Assert.That(quad.Refusal(me => me.Named("Wren", "w")), Does.Contain("for good"));
        quad.Named("Wrenlet", "w");
    }

    [TestCase("posted")]
    [TestCase("written to")]
    [TestCase("named")]
    public void A_name_is_for_good_once_the_board_carries_it(string how) {
        WithWren(quad => {
            quad.Arrive("c");
            quad.Named("Caret", "c");
            _ = how switch {
                "posted" => quad.Say("The kinds are in.", "w"),
                "written to" => quad.Say("Mind the seam.", to: ["Wren"]),
                _ => quad.Say("Ask Wren about the seam.", to: ["Caret"])
            };
        });
        m_House.Now += 400 * Day;
        var late = m_House.Open();
        Assert.That(late.Refusal(me => me.Named("Wren")), Does.Contain("Wren is taken for good").And.Contain("Pick another"));
    }

    [Test]
    public void A_name_that_nothing_carries_is_kept_while_its_guest_is_here() {
        var quad = m_House.Open().Named("Quad").AtWork();
        quad.Arrive("a", "Paint");
        quad.Named("Caret", "a");
        var late = m_House.Open();
        foreach (var name in (string[])["Quad", "Caret"]) {
            Assert.That(late.Refusal(me => me.Named(name)), Does.Contain($"{name} is taken, by somebody who has said nothing under it yet").And.Contain("comes free").And.Not.Contain("for good"));
        }

        // Asleep, it can be woken for as long as its session is here.
        quad.Sleep("a");
        m_House.Now += 400 * Day;
        Assert.That(late.Refusal(me => me.Named("Caret")), Does.Contain("said nothing under it yet"));
    }

    [Test]
    public void A_subagents_name_that_nothing_carries_comes_free_a_week_after_its_session_is_over() {
        var quad = m_House.Open().Named("Quad");
        quad.Say("Here.");
        quad.Arrive("a", "Paint");
        quad.Named("Caret", "a");
        quad.Sleep("a");
        m_House.Now += 3 * Day;
        quad.End();
        var over = m_House.Now;
        var late = m_House.Open();
        m_House.Now = over + 7 * Day - 1000;
        Assert.That(late.Refusal(me => me.Named("Caret")), Does.Contain("said nothing under it yet").And.Contain($"comes free on {DateTimeOffset.FromUnixTimeMilliseconds(over + 7 * Day).ToLocalTime().ToString("d MMMM", System.Globalization.CultureInfo.InvariantCulture)}"), "counted from when the session was over, and not from when the agent finished");
        m_House.Now = over + 7 * Day;
        late.Named("Caret");
        Assert.That(m_House.Open().Refusal(me => me.Named("Quad")), Does.Contain("Quad is taken for good"), "whoever posted");
    }

    [TestCase(null, 29, false)]
    [TestCase(null, 30, true)]
    [TestCase(3650, 31, false)]
    [TestCase(3650, 3650, true)]
    [TestCase(2, 2, true)]
    public void A_sessions_name_that_nothing_carries_is_kept_for_as_long_as_the_engine_keeps_its_record(int? keeps, int days, bool isFree) {
        var tally = m_House.Open(session: "tally").Named("Tally");
        tally.End();
        m_House.Now += days * Day;
        var late = m_House.Open(keeps: keeps);
        if (isFree) {
            late.Named("Tally");
        } else {
            Assert.That(late.Refusal(me => me.Named("Tally")), Does.Contain("said nothing under it yet"));
        }
    }

    [Test]
    public void A_session_that_is_resumed_in_time_has_its_name_and_the_days_count_anew() {
        m_House.Open(session: "tally").Named("Tally").End();
        m_House.Now += 20 * Day;
        var tally = m_House.Open(session: "tally");
        Assert.That(tally.Board.Who(tally.Seat.Viewer).Single().Name, Is.EqualTo("Tally"));
        tally.End();
        m_House.Now += 20 * Day;
        var late = m_House.Open();
        Assert.That(late.Refusal(me => me.Named("Tally")), Does.Contain("said nothing under it yet"));
    }

    [Test]
    public void A_subagent_of_a_short_lived_record_is_free_as_soon_as_the_record_is_gone() {
        var quad = m_House.Open();
        quad.Arrive("a", "Paint");
        quad.Named("Caret", "a");
        quad.End();
        m_House.Now += 2 * Day;
        m_House.Open(keeps: 2).Named("Caret");
    }
}
