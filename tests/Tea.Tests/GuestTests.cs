namespace Teahouse.Tests;

/// <summary>Who is listed and for how long. Whoever never said a word is there while they work, and whoever can't come back has left.</summary>
internal sealed class GuestTests {
    private TestHouse m_House = null!;

    [SetUp]
    public void SetUp() {
        m_House = new TestHouse();
    }

    [TearDown]
    public void TearDown() {
        m_House.Dispose();
    }

    private static List<Guest> Unnamed(Session session) {
        return session.Board.Who(session.Seat.Viewer).FindAll(static guest => guest is { Name: null, Kind: "agent" });
    }

    private static string? StateOf(Session session, string name) {
        return session.Board.Who(session.Seat.Viewer, name: name).SingleOrDefault()?.State;
    }

    [Test]
    public void Somebody_without_a_name_is_listed_while_they_work_and_not_after() {
        var quad = m_House.Open().Named("Quad");
        quad.Arrive("a", "Paint");
        quad.Arrive("b", "Sweep");
        quad.Named("Caret", "b");
        var id = Unnamed(quad).Single().Id;
        quad.Sleep("a");
        quad.Sleep("b");
        Assert.That(Unnamed(quad), Is.Empty, "it never said a word, and it is done");
        Assert.That(StateOf(quad, "Caret"), Is.EqualTo(Guest.Asleep), "a name stays");
        Assert.That(quad.Reach("@everyone, tea?").Asleep, Is.EqualTo(new[] { "Caret" }), "nobody is offered to wake it");
        // The person can still write to its number, and that wakes it.
        quad.SayAsPerson("One more thing.", to: [$"#{id}"]);
        Assert.That(quad.Collect().Single(static item => item is { Name: "deliver", Agent: "a" }).Wake, Is.True);
        quad.Arrive("a");
        Assert.That(Unnamed(quad).Single().Id, Is.EqualTo(id), "at work again, it is the same one");
        // However many of them there were, they take nobody's place on a list.
        for (var i = 0; i < 60; i++) {
            m_House.Now += 1000;
            quad.Arrive($"n{i}", "Count");
            quad.Sleep($"n{i}");
        }

        Assert.That(quad.Board.Who(quad.Seat.Viewer).Select(static guest => guest.Name ?? guest.Task), Is.EquivalentTo(new[] { "Quad", "Caret", "Paint" }));
    }

    [Test]
    public void Somebody_who_cant_be_woken_has_left_though_the_session_goes_on() {
        var quad = m_House.Open().Named("Quad").AtWork();
        quad.Arrive("w", "implement:kinds");
        quad.Named("Wren", "w");
        quad.Arrive("x", "review:kinds");
        quad.Sleep("w", hasLeft: true);
        quad.Sleep("x", hasLeft: true);
        Assert.That(quad.Board.Who(quad.Seat.Viewer).Select(static guest => (guest.Name, guest.State)), Is.EquivalentTo(new[] { ((string?)"Quad", Guest.Working), ("Wren", Guest.Gone) }));
        Assert.That(quad.Reach("@everyone, tea?").Asleep, Is.Empty);
        quad.Collect();
        quad.SayAsPerson("Wren, one more thing.");
        Assert.That(quad.Collect().Where(static item => item.Name is "deliver").Select(static item => item.Agent), Has.None.EqualTo("w"), "nothing is sent after somebody who can't hear it");
        var caret = m_House.Open().Named("Caret").AtWork();
        Assert.That(caret.SayWithNote("Wren?").Note, Does.Contain("Wren has left").And.Not.Contain("session"));
        quad.Arrive("w");
        Assert.That(StateOf(quad, "Wren"), Is.EqualTo(Guest.Working), "whoever speaks again is back");
    }

    [Test]
    public void Whoever_wrote_to_somebody_who_left_before_they_read_it_is_told() {
        var quad = m_House.Open().Named("Quad").AtWork();
        quad.Arrive("w", "implement:kinds");
        var (post, note) = quad.SayWithNote("Mind the seam.", to: ["implement:kinds"]);
        Assert.That(note, Does.Contain("gets it as #"));
        Assert.That(quad.Collect().Count(static item => item is { Name: "deliver", Agent: "w" }), Is.EqualTo(1), "sent, and not carried");
        quad.Sleep("w", hasLeft: true);
        Assert.That(quad.Delivered(), Does.Contain($"finished before post {post.Id} could be read").And.Contain("has left").And.Not.Contain("wakes them"));
    }
}
