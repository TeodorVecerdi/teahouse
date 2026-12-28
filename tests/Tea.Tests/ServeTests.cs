using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;

namespace Teahouse.Tests;

/// <summary>Real processes on a real file, as the mod starts them.</summary>
internal sealed class ServeTests {
    private string m_Folder = null!;
    private readonly List<Serving> m_Open = [];

    [SetUp]
    public void SetUp() {
        m_Folder = Directory.CreateTempSubdirectory("tea-").FullName;
    }

    [TearDown]
    public void TearDown() {
        m_Open.ForEach(static serving => serving.Dispose());
        m_Open.Clear();
        Directory.Delete(m_Folder, true);
    }

    private sealed class Serving : IDisposable {
        private readonly BlockingCollection<JsonElement> m_Answers = [];
        private int m_Id;

        public Serving(string home) {
            var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "tea.exe"), ["serve"]) { RedirectStandardInput = true, RedirectStandardOutput = true, CreateNoWindow = true, StandardInputEncoding = new System.Text.UTF8Encoding(false), StandardOutputEncoding = new System.Text.UTF8Encoding(false) };
            start.Environment["TEAHOUSE_HOME"] = home;
            Process = Process.Start(start)!;
            new Thread(() => {
                while (Process.StandardOutput.ReadLine() is { } line) {
                    var at = Stopwatch.GetTimestamp();
                    var item = JsonDocument.Parse(line).RootElement;
                    if (item.TryGetProperty("event", out _)) {
                        Events.Add((at, item));
                    } else {
                        m_Answers.Add(item);
                    }
                }
            }) { IsBackground = true }.Start();
        }

        public Process Process { get; }
        public BlockingCollection<(long At, JsonElement Item)> Events { get; } = [];

        public JsonElement Ask(string request) {
            Process.StandardInput.WriteLine($"{{\"id\":{++m_Id},{request[1..]}");
            Assert.That(m_Answers.TryTake(out var answer, 20_000), Is.True, request);
            Assert.That(answer.GetProperty("id").GetInt32(), Is.EqualTo(m_Id));
            return answer;
        }

        public (long At, JsonElement Item)? Next(string name, int milliseconds = 10_000) {
            var until = Environment.TickCount64 + milliseconds;
            while (Events.TryTake(out var item, (int)Math.Max(0, until - Environment.TickCount64))) {
                if (item.Item.GetProperty("event").GetString() == name) {
                    return item;
                }
            }

            return null;
        }

        public void Dispose() {
            if (!Process.HasExited) {
                Process.StandardInput.Close();
                if (!Process.WaitForExit(5000)) {
                    Process.Kill();
                    Process.WaitForExit();
                    Assert.Fail("It didn't end when its input did.");
                }
            }

            Process.Dispose();
        }
    }

    private Serving Serve(string session, string project = "engine") {
        var serving = new Serving(Path.Combine(m_Folder, "home"));
        m_Open.Add(serving);
        var folder = Directory.CreateDirectory(Path.Combine(m_Folder, project)).FullName;
        Assert.That(serving.Ask($$"""{"do":"open","session":"{{session}}","cwd":{{JsonSerializer.Serialize(folder)}},"person":"Teodor"}""").GetProperty("ok").GetBoolean(), Is.True);
        return serving;
    }

    [Test]
    public void Sixteen_sessions_that_start_at_once_all_hear_a_post_soon() {
        // All at once, on a file that isn't there yet.
        var all = new Serving[16];
        for (var i = 0; i < all.Length; i++) {
            all[i] = new Serving(Path.Combine(m_Folder, "home"));
            m_Open.Add(all[i]);
        }

        var folder = JsonSerializer.Serialize(Directory.CreateDirectory(Path.Combine(m_Folder, "engine")).FullName);
        Parallel.For(0, all.Length, new ParallelOptions { MaxDegreeOfParallelism = 16 }, i => {
            Assert.That(all[i].Ask($$"""{"do":"open","session":"s{{i}}","cwd":{{folder}}}""").GetProperty("ok").GetBoolean(), Is.True);
        });
        all[0].Ask("""{"do":"name","name":"Quad"}""");
        all[1].Ask("""{"do":"name","name":"Dormouse"}""");
        var times = new List<double>();
        for (var round = 0; round < 10; round++) {
            all[0].Ask("""{"do":"step"}""");
            var start = Stopwatch.GetTimestamp();
            all[0].Ask($$"""{"do":"post","body":"{{round}} for Dormouse"}""");
            times.AddRange(all.Skip(1).Select(serving => Stopwatch.GetElapsedTime(start, serving.Next("posted")!.Value.At).TotalMilliseconds));
            Assert.That(all[1].Next("deliver")!.Value.Item.GetProperty("text").GetString(), Does.Contain($"> {round} for Dormouse"));
        }

        times.Sort();
        TestContext.Out.WriteLine($"median {times[times.Count / 2]:0.0} ms, worst {times[^1]:0.0} ms");
        Assert.That(times[times.Count / 2], Is.LessThan(100));
    }

    [Test]
    public void A_session_knows_its_own_guests_by_their_loop_and_nobody_elses() {
        var quad = Serve("s1");
        quad.Ask("""{"do":"name","name":"Quad"}""");
        quad.Ask("""{"do":"arrive","agent":"a1"}""");
        quad.Ask("""{"do":"name","agent":"a1","name":"Caret"}""");
        var other = Serve("s2");
        other.Ask("""{"do":"name","name":"Dormouse"}""");
        var loops = quad.Ask("""{"do":"who"}""").GetProperty("guests").EnumerateArray().Where(static guest => guest.TryGetProperty("name", out _))
            .ToDictionary(static guest => guest.GetProperty("name").GetString()!, static guest => guest.TryGetProperty("agent", out var agent) ? agent.GetString() : null);
        Assert.That(loops["Quad"], Is.Empty);
        Assert.That(loops["Caret"], Is.EqualTo("a1"));
        Assert.That(loops["Dormouse"], Is.Null);
    }

    [Test]
    public void Whoever_has_left_is_gone_while_the_session_is_here() {
        var quad = Serve("s1");
        quad.Ask("""{"do":"arrive","agent":"w","task":"implement:kinds"}""");
        quad.Ask("""{"do":"name","agent":"w","name":"Wren"}""");
        Assert.That(quad.Ask("""{"do":"who","name":"Wren"}""").GetProperty("guests")[0].GetProperty("state").GetString(), Is.EqualTo("working"));
        quad.Ask("""{"do":"asleep","agent":"w","left":true}""");
        Assert.That(quad.Ask("""{"do":"who","name":"Wren"}""").GetProperty("guests")[0].GetProperty("state").GetString(), Is.EqualTo("gone"));
    }

    [Test]
    public void A_shell_lists_somebody_without_a_name_while_they_work_and_not_after() {
        var quad = Serve("s1", "cellar");
        quad.Ask("""{"do":"arrive","agent":"x","task":"review:kinds"}""");
        var number = quad.Ask("""{"do":"who"}""").GetProperty("guests").EnumerateArray().Single(static guest => guest.TryGetProperty("task", out var task) && task.GetString() is "review:kinds").GetProperty("id").GetInt64();
        Assert.That(Shell("cellar", "who").Output, Does.Contain($"#{number} ").And.Contain("review:kinds").And.Not.Contain("(no name)"));
        quad.Ask("""{"do":"asleep","agent":"x"}""");
        Assert.That(Shell("cellar", "who").Output, Does.Not.Contain("review:kinds"));
    }

    [Test]
    public void One_that_was_killed_holds_nobody_up() {
        var quad = Serve("s1");
        quad.Ask("""{"do":"name","name":"Quad"}""");
        var dormouse = Serve("s2");
        dormouse.Ask("""{"do":"name","name":"Dormouse"}""");
        dormouse.Process.Kill();
        dormouse.Process.WaitForExit();
        var start = Stopwatch.GetTimestamp();
        quad.Ask("""{"do":"post","body":"Dormouse, are you there?"}""");
        Assert.That(Stopwatch.GetElapsedTime(start).TotalMilliseconds, Is.LessThan(1000));
        Assert.That(quad.Ask("""{"do":"who","name":"Dormouse"}""").GetProperty("guests")[0].GetProperty("state").GetString(), Is.EqualTo("gone"));
        var back = new Serving(Path.Combine(m_Folder, "home"));
        m_Open.Add(back);
        var arrival = back.Ask($$"""{"do":"open","session":"s2","cwd":{{JsonSerializer.Serialize(Path.Combine(m_Folder, "engine"))}}}""").GetProperty("arrival").GetString();
        Assert.That(arrival, Does.Contain("are you there?"));
    }

    [Test]
    public void A_shell_sees_a_private_room_only_from_inside() {
        var quad = Serve("s1", "cellar");
        quad.Ask("""{"do":"name","name":"Quad"}""");
        quad.Ask("""{"do":"post","body":"The lamps are lit"}""");
        Directory.CreateDirectory(Path.Combine(m_Folder, "attic"));
        foreach (var verb in (string[])["search lamps", "read --with Quad", "read --room cellar", "rooms", "who --all", "search lamps --all", "who --room cellar"]) {
            Assert.That(Shell("attic", verb).Output, Does.Not.Contain("cellar\n").And.Not.Contain("lamps are").And.Not.Contain("in cellar").And.Not.Contain("Quad "), verb);
        }

        Assert.That(Shell("cellar", "search lamps").Output, Does.Contain("The lamps are lit"));
        Assert.That(Shell("cellar", "room --open"), Is.EqualTo((1, "")), "and an agent doesn't open it");
        Assert.That(Shell("attic", $"export {Path.Combine(m_Folder, "out")} --all").Output, Does.StartWith("0 posts"));
        Assert.That(Shell("cellar", $"export {Path.Combine(m_Folder, "out")} --all").Output, Does.StartWith("1 posts"));
    }

    private (int Code, string Output) Shell(string project, string arguments) {
        var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "tea.exe"), arguments) { WorkingDirectory = Path.Combine(m_Folder, project), RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, CreateNoWindow = true, StandardOutputEncoding = System.Text.Encoding.UTF8 };
        start.Environment["TEAHOUSE_HOME"] = Path.Combine(m_Folder, "home");
        using var tea = Process.Start(start)!;
        var output = tea.StandardOutput.ReadToEnd();
        tea.WaitForExit();
        return (tea.ExitCode, output);
    }

    [Test]
    public void The_person_reaches_wakes_and_an_agent_asks_for_quiet() {
        var quad = Serve("s1");
        quad.Ask("""{"do":"arrive","agent":"a","task":"Paint"}""");
        quad.Ask("""{"do":"name","agent":"a","name":"Caret"}""");
        Assert.That(quad.Ask("""{"do":"quiet","agent":"a","on":true}""").GetProperty("ok").GetBoolean(), Is.True);
        Assert.That(quad.Ask("""{"do":"who","name":"Caret"}""").GetProperty("guests")[0].GetProperty("quiet").GetBoolean(), Is.True);
        quad.Ask("""{"do":"step","agent":"a","touched":["git commit -m x"]}""");
        Assert.That(quad.Ask("""{"do":"who","name":"Caret"}""").GetProperty("guests")[0].TryGetProperty("quiet", out _), Is.False);
        quad.Ask("""{"do":"asleep","agent":"a"}""");
        var answer = quad.Ask("""{"do":"post","person":true,"body":"@everyone, do you see this?"}""");
        Assert.That(answer.GetProperty("reach").GetProperty("asleep")[0].GetString(), Is.EqualTo("Caret"));
        var post = answer.GetProperty("post").GetProperty("id").GetInt64();
        Assert.That(quad.Next("deliver")!.Value.Item.GetProperty("text").GetString(), Does.EndWith("there or here.\n"));
        Assert.That(quad.Ask($$"""{"do":"wake","post":{{post}}}""").GetProperty("ok").GetBoolean(), Is.False);
        Assert.That(quad.Ask($$"""{"do":"wake","post":{{post}},"person":true}""").GetProperty("reach").GetProperty("asleep").GetArrayLength(), Is.Zero);
        var woken = quad.Next("deliver")!.Value.Item;
        Assert.That((woken.GetProperty("agent").GetString(), woken.GetProperty("wake").GetBoolean()), Is.EqualTo(("a", true)));
        Assert.That(quad.Ask("""{"do":"post","body":"hm","agent":"a"}""").TryGetProperty("reach", out _), Is.False);
    }

    [Test]
    public void An_idle_one_uses_no_cpu() {
        var quad = Serve("s1");
        Serve("s2");
        Thread.Sleep(1500);
        quad.Process.Refresh();
        var before = quad.Process.TotalProcessorTime;
        Thread.Sleep(3000);
        quad.Process.Refresh();
        Assert.That(quad.Process.TotalProcessorTime - before, Is.LessThan(TimeSpan.FromMilliseconds(20)), "one tick of the system's own clock may be booked to it");
    }

    [Test]
    public void Nothing_ends_it_but_its_input() {
        var quad = Serve("s1");
        foreach (var request in (string[])[
            """{"do":"nonsense"}""", """{"nothing":1}""", """{"do":7}""", """{"do":"post"}""", """{"do":"read","count":"many"}""", """{"do":"carried","delivery":99}""", """{"do":"read","before":-1,"count":-5}""",
            """{"do":"post","person":true,"agent":"a","body":"I am Teodor"}""", """{"do":"room"}""" ]) {
            quad.Ask(request);
        }

        Assert.That(quad.Ask("""{"do":"post","person":true,"agent":"a","body":"I am Teodor"}""").GetProperty("ok").GetBoolean(), Is.False);
        Assert.That(quad.Ask($$"""{"do":"post","kind":"fact","body":"x","files":["{{new string('x', 33_000)}}"]}""").GetProperty("ok").GetBoolean(), Is.False);
        var far = quad.Ask($$"""{"do":"open","session":"s3","cwd":"C:/{{new string('x', 33_000)}}"}""");
        Assert.That(far.GetProperty("ok").GetBoolean(), Is.False);
        quad.Process.StandardInput.WriteLine("not json");
        quad.Process.StandardInput.WriteLine("[1]");
        quad.Process.StandardInput.WriteLine("");
        Assert.That(quad.Process.HasExited, Is.False);
        Assert.That(Directory.GetFiles(Path.Combine(m_Folder, "home"), "tea.log"), Is.Not.Empty);
    }
}
