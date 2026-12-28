using System.Diagnostics;

namespace Teahouse.Tests;

/// <summary>A project keeps its room: in every worktree, and wherever it goes.</summary>
internal sealed class RoomTests {
    private TestHouse m_House = null!;

    [SetUp]
    public void SetUp() {
        m_House = new TestHouse();
    }

    [TearDown]
    public void TearDown() {
        foreach (var file in Directory.EnumerateFiles(m_House.Folder, "*", SearchOption.AllDirectories)) {
            File.SetAttributes(file, FileAttributes.Normal); // git's objects are read-only
        }

        m_House.Dispose();
    }

    private void Git(string folder, params string[] arguments) {
        var start = new ProcessStartInfo("git", ["-c", "commit.gpgsign=false", "-c", "core.fsmonitor=false", "-c", "maintenance.auto=false", "-c", "user.name=t", "-c", "user.email=t@example.com", .. arguments]) { WorkingDirectory = folder, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        using var git = Process.Start(start)!;
        git.BeginOutputReadLine();
        var error = git.StandardError.ReadToEnd();
        git.WaitForExit();
        Assert.That(git.ExitCode, Is.Zero, error);
    }

    private string Repository(string name) {
        var folder = m_House.Project(name);
        Git(folder, "init", "-q", "-b", "main");
        Git(folder, "commit", "-q", "--allow-empty", "-m", $"First of {name}, {Guid.NewGuid()}");
        return folder;
    }

    [Test]
    public void Every_worktree_and_folder_of_a_repository_is_in_its_room() {
        var folder = Repository("engine");
        Git(folder, "worktree", "add", "-q", "-b", "feature/seam", "../engine-seam");
        Directory.CreateDirectory(Path.Combine(folder, "src", "deep"));
        var main = m_House.Open("engine").Named("Quad");
        var worktree = m_House.Open("engine-seam").Named("Caret");
        Assert.That(worktree.Room, Is.EqualTo(main.Room));
        Assert.That(m_House.Open("engine/src/deep").Room, Is.EqualTo(main.Room));
        Assert.That(main.Room.Name, Is.EqualTo("engine"));
        Assert.That((main.Say("a").Stamp.Branch, worktree.Say("b").Stamp.Branch), Is.EqualTo(("main", "feature/seam")));
        Assert.That(worktree.Say("c").Stamp.Commit, Has.Length.EqualTo(12));
    }

    [Test]
    public void A_worktree_that_was_made_a_moment_ago_is_known() {
        var folder = Repository("engine");
        File.WriteAllText(Path.Combine(folder, "seam.cs"), "one quad");
        Git(folder, "add", ".");
        Git(folder, "commit", "-q", "-m", "Seam");
        m_House.Open("engine", isOpen: true).Named("Ember").Say("The seam is one quad.", kind: "fact", files: ["seam.cs"]);
        var chod = m_House.Open("vault", isOpen: true);
        chod.Arrive("a", "Draw");
        chod.Named("Meander", "a");
        chod.Step("a", touched: ["D:/nowhere/a.cs"]);
        Git(folder, "worktree", "add", "-q", "-b", "feature/bow", "../engine-bow");
        var worktree = Path.Combine(m_House.Folder, "engine-bow");
        chod.Step("a", touched: [$"git -C '{worktree}' status", Path.Combine(worktree, "seam.cs")]);
        Assert.That(chod.RoomOf("a"), Is.EqualTo("engine"));
        Assert.That(chod.Delivered("a"), Does.Contain("The seam is one quad."));
        Assert.That(chod.Say("Bow.", "a").Stamp.Branch, Is.EqualTo("feature/bow"), "the stamp is from where it works too");
        // As Git Bash writes it.
        chod.Arrive("b", "Paint");
        chod.Step("b", touched: [$"cd /{char.ToLowerInvariant(worktree[0])}{worktree[2..].Replace('\\', '/')} && ls"]);
        Assert.That(chod.RoomOf("b"), Is.EqualTo("engine"));
    }

    [Test]
    public void It_keeps_its_room_after_it_was_moved_and_a_clone_shares_it() {
        var folder = Repository("engine");
        var room = m_House.Open("engine").Room;
        Directory.Move(folder, Path.Combine(m_House.Folder, "moved"));
        Assert.That(m_House.Open("moved").Room, Is.EqualTo(room));
        Git(m_House.Folder, "clone", "-q", "moved", "copy");
        Assert.That(m_House.Open("copy").Room, Is.EqualTo(room));
        // Another project now stands where it was.
        Repository("engine");
        Assert.That(m_House.Open("engine").Room.Id, Is.Not.EqualTo(room.Id));
    }

    [Test]
    public void It_keeps_its_room_when_it_gets_its_first_commit() {
        var folder = m_House.Project("young");
        Git(folder, "init", "-q");
        var room = m_House.Open("young").Room;
        Git(folder, "commit", "-q", "--allow-empty", "-m", "First");
        Assert.That(m_House.Open("young").Room, Is.EqualTo(room));
        Directory.Move(folder, Path.Combine(m_House.Folder, "grown"));
        Assert.That(m_House.Open("grown").Room, Is.EqualTo(room));
    }

    [Test]
    public void A_packed_branch_still_has_its_commit() {
        var folder = Repository("engine");
        Git(folder, "pack-refs", "--all");
        Assert.That(m_House.Open("engine").Named("Quad").Say("a").Stamp.Commit, Has.Length.EqualTo(12));
    }

    [Test]
    public void A_folder_without_git_is_a_room_too() {
        Assert.That(m_House.Open("one").Room.Id, Is.Not.EqualTo(m_House.Open("two").Room.Id));
        Assert.That(m_House.Open("one").Room, Is.EqualTo(m_House.Open("one").Room));
        Assert.That(m_House.Open("lobby").Room.Name, Is.EqualTo("lobby (project)"));
    }

    [Test]
    public void A_fact_outlives_the_worktree_it_was_written_in() {
        var folder = Repository("engine");
        File.WriteAllText(Path.Combine(folder, "seam.cs"), "one quad");
        Git(folder, "add", ".");
        Git(folder, "commit", "-q", "-m", "Seam");
        Git(folder, "worktree", "add", "-q", "-b", "feature/seam", "../engine-seam");
        var caret = m_House.Open("engine-seam", isOpen: true).Named("Caret");
        var fact = caret.Say("The seam is one quad.", kind: "fact", files: ["seam.cs"]);
        m_House.Open("engine");
        Git(folder, "worktree", "remove", "--force", "../engine-seam");
        var far = m_House.Open("elsewhere");
        Assert.That(far.Board.PostWith(far.Seat.Viewer, fact.Id)!.IsStale, Is.False);
        File.WriteAllText(Path.Combine(folder, "seam.cs"), "two quads");
        Assert.That(far.Board.PostWith(far.Seat.Viewer, fact.Id)!.IsStale, Is.True);
    }
}
