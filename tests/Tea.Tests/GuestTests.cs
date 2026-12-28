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

    private static string? StateOf(Session session, string name) {
        return session.Board.Who(session.Seat.Viewer, name: name).SingleOrDefault()?.State;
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
