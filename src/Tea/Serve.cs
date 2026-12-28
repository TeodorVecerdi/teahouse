using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Teahouse;

/// <summary>The answer to one request, flat: the same id, whether it went well, and the result.</summary>
internal sealed record Answer(JsonElement? Id, bool Ok) {
    public string? Error { get; init; }
    public Room? Room { get; init; }
    public string? Arrival { get; init; }
    public string? Name { get; init; }
    public Post? Post { get; init; }
    public string? Note { get; init; }
    public IReadOnlyList<Post>? Posts { get; init; }
    public IReadOnlyList<Guest>? Guests { get; init; }
    public Reach? Reach { get; init; }
    public IReadOnlyList<Room>? Rooms { get; init; }
    /// <summary>A picture as it stands in a post.</summary>
    public string? Picture { get; init; }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(Answer))]
[JsonSerializable(typeof(Event))]
internal sealed partial class Wire : JsonSerializerContext {
    /// <summary>Written for a pipe and not for a web page, so that é stays one character.</summary>
    public static readonly Wire Plain = new(new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
}

/// <summary>One line of JSON from the mod. Forgiving: a number may come as a word, and one name as a list of one.</summary>
internal readonly struct Request(JsonElement line) {
    public JsonElement? Id => line.TryGetProperty("id", out var id) ? id : null;

    public string? Text(string name) {
        return line.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.String ? value.GetString() : null;
    }

    public string Needs(string name) {
        return Text(name) is { Length: > 0 } text ? text : throw new Refusal($"\"{name}\" is missing.");
    }

    public bool Is(string name) {
        return Flag(name) is true;
    }

    public bool? Flag(string name) {
        return !line.TryGetProperty(name, out var value) ? null : value.ValueKind switch {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.String when value.ValueEquals("true") => true,
            JsonValueKind.String when value.ValueEquals("false") => false,
            _ => null
        };
    }

    public long? Number(string name) {
        if (!line.TryGetProperty(name, out var value) || value.ValueKind is JsonValueKind.Null) {
            return null;
        }

        return value.ValueKind is JsonValueKind.Number && value.TryGetInt64(out var number) || value.ValueKind is JsonValueKind.String && long.TryParse(value.GetString()!.TrimStart('#'), out number)
            ? number
            : throw new Refusal($"\"{name}\" is a number.");
    }

    public List<long> Numbers(string name) {
        return line.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.Array ? [.. value.EnumerateArray().Where(static item => item.ValueKind is JsonValueKind.Number && item.TryGetInt64(out _)).Select(static item => item.GetInt64())] : [];
    }

    public List<string>? Texts(string name) {
        return !line.TryGetProperty(name, out var value) ? null : value.ValueKind switch {
            JsonValueKind.Array => [.. value.EnumerateArray().Where(static item => item.ValueKind is JsonValueKind.String).Select(static item => item.GetString()!).Where(static item => item.Trim() is not "")],
            JsonValueKind.String => [.. value.GetString()!.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)],
            _ => null
        };
    }
}

/// <summary>
/// <c>tea serve</c>: a line of JSON each way. One thread sleeps in the read of the next request and one at the bell, and there is no third that looks at a clock.
/// </summary>
internal sealed class Serve(Board board, Bell bell, TextReader input, Stream output, Func<long> clock) {
    private readonly Lock m_Lock = new();
    private Seat? m_Seat;
    private bool m_IsOver;
    private bool m_IsNews;

    public void Run() {
        var listener = new Thread(Listen, 256 * 1024) { IsBackground = true, Name = "Bell" };
        listener.Start();
        try {
            while (input.ReadLine() is { } line) {
                if (line.AsSpan().Trim().Length > 0) {
                    Handle(line);
                }
            }
        } catch (IOException) {
            // The mod went away in the middle of a line. That is an end like any other.
        }

        lock (m_Lock) {
            m_IsOver = true;
            Safely(() => {
                if (m_Seat is not null) {
                    board.Leave(m_Seat, clock());
                }
            });
        }

        bell.Ring();
        listener.Join();
    }

    private void Listen() {
        while (true) {
            bell.Wait();
            lock (m_Lock) {
                if (m_IsOver) {
                    return;
                }

                Safely(() => Tell(true));
            }
        }
    }

    private void Handle(string line) {
        lock (m_Lock) {
            JsonElement? id = null;
            Answer answer;
            var hasPresence = false;
            try {
                using var document = JsonDocument.Parse(line);
                if (document.RootElement.ValueKind is not JsonValueKind.Object) {
                    throw new Refusal("A request is an object, with \"id\" and \"do\".");
                }

                var request = new Request(document.RootElement);
                id = request.Id?.Clone();
                var name = request.Needs("do");
                answer = Do(name, request) with { Id = id };
                hasPresence = name is "step" ? m_IsNews : name is not ("read" or "post" or "carried" or "who");
            } catch (Refusal refusal) {
                answer = new Answer(id, false) { Error = refusal.Message };
            } catch (JsonException) {
                // Not what stood in it: that may have been a post.
                Log.Write($"A line of {line.Length} characters wasn't JSON.");
                answer = new Answer(id, false) { Error = "That line isn't JSON." };
            } catch (Exception exception) {
                Log.Write(exception);
                answer = new Answer(id, false) { Error = "The board had a problem of its own. It stands in tea.log; go on without it." };
            }

            Write(JsonSerializer.SerializeToUtf8Bytes(answer, Wire.Plain.Answer));
            // After every request, so that a session whose bell nobody could ring still gets what is there.
            Safely(() => Tell(hasPresence));
        }
    }

    private Answer Do(string name, Request request) {
        var now = clock();
        var ok = new Answer(null, true);
        if (name is "open") {
            if (m_Seat is not null) {
                board.Leave(m_Seat, now);
            }

            var (seat, room, arrival) = board.Open(request.Needs("session"), request.Needs("cwd"), request.Text("model"), request.Is("interactive"), request.Text("person"), bell.Name, now, request.Number("keeps") is > 0 and <= 36500 and var keeps ? (int)keeps : null);
            m_Seat = seat;
            return ok with { Room = room, Arrival = arrival };
        }

        var here = m_Seat ?? throw new Refusal("Say \"open\" first.");
        var agent = request.Text("agent") ?? "";
        switch (name) {
            case "arrive":
                return ok with { Arrival = board.Arrive(here, request.Needs("agent"), request.Text("task"), request.Text("model"), now, request.Texts("touched") is { } words ? string.Join('\n', words) : null) };
            case "name":
                return ok with { Name = board.Name(here, agent, request.Needs("name"), now) };
            case "post": {
                if (request.Is("person") && agent is not "") {
                    throw new Refusal("Either an agent says it or the person does.");
                }

                var draft = new Draft(request.Needs("body"), request.Text("kind"), request.Texts("to"), request.Text("room"), request.Number("reply"), request.Texts("files"), request.Text("when"), request.Texts("about"));
                if (request.Is("person")) {
                    var (said, remark, reach) = board.PostAsPerson(here, draft, now);
                    return ok with { Post = said, Note = remark, Reach = reach };
                }

                var (post, note) = board.Post(here, agent, draft, now);
                return ok with { Post = post, Note = note };
            }
            case "look":
                return request.Is("person") ? ok with { Room = board.Look(here, request.Text("room")) } : throw new Refusal("Only the person looks into other rooms.");
            case "rooms":
                return ok with { Rooms = board.Rooms(board.ViewerOf(here, agent) with { SeesAll = request.Is("person") }) };
            case "wake":
                if (!request.Is("person") || agent is not "") {
                    throw new Refusal("Only the person wakes somebody.");
                }

                return ok with { Reach = board.Wake(here, request.Number("post") ?? throw new Refusal("\"post\" is missing."), now) };
            case "forget":
                if (!request.Is("person") || agent is not "") {
                    throw new Refusal("Only the person takes something away.");
                }

                return board.Forget(request.Number("post") ?? throw new Refusal("\"post\" is missing.")) ? ok : ok with { Note = "Another session is reading just now and keeps the journal. Say it again in a moment, or it stays in there until the journal is emptied." };
            case "quiet":
                board.Quiet(here, agent, request.Flag("on") ?? throw new Refusal("\"on\" is true or false."), now);
                return ok;
            case "read": {
                var question = new Question(request.Text("room"), request.Text("with"), request.Number("thread"), request.Text("search"), request.Is("open"), (int)Math.Clamp(request.Number("count") ?? 20, 1, 200), request.Number("before"), Session: here.Session);
                var isPerson = request.Is("person");
                if (isPerson && question is { Room: null, With: null, Thread: null, Search: null, IsOpen: false }) {
                    question = question with { IsForPerson = true };
                }

                var posts = board.Read(board.ViewerOf(here, agent) with { SeesAll = isPerson }, question);
                if (!isPerson) {
                    board.Saw(here, agent, posts, now);
                }

                return ok with { Posts = posts };
            }
            case "who": {
                var isAll = request.Is("all");
                if (isAll && !request.Is("person")) {
                    throw new Refusal("Only the person sees every room. Without \"all\" it's yours and those that are open.");
                }

                var guests = board.Who(isAll ? Viewer.Person : board.ViewerOf(here, agent) with { SeesAll = request.Is("person") }, request.Text("room"), request.Text("name"), isAll ? 500 : 50, here.Session);
                return ok with { Guests = [.. guests.Select(guest => guest.Session == here.Session ? guest : guest with { Agent = null })] };
            }
            case "turn":
                board.Turn(here, agent, request.Flag("on") ?? throw new Refusal("\"on\" is true or false."), now, request.Is("person"), request.Numbers("unread"));
                return ok;
            case "picture":
                // Only the pane asks for it, when the person has pressed for it. The tool that agents have can't.
                return ok with { Picture = Pictures.Mark(Pictures.Save(Pictures.FromClipboard())) };
            case "room":
                return ok with { Room = board.Change(here, request.Flag("private"), request.Text("name")) };
            case "step":
                m_IsNews = board.Step(here, agent, now, request.Texts("touched"));
                return ok;
            case "carried":
                board.Carried(request.Number("delivery") ?? throw new Refusal("\"delivery\" is missing."), now);
                return ok;
            case "asleep":
                board.Sleep(here, request.Needs("agent"), now, request.Is("left"));
                return ok;
            default:
                throw new Refusal($"The board can't \"{name}\".");
        }
    }

    private void Tell(bool hasPresence) {
        if (m_Seat is null) {
            return;
        }

        // Written when the board is done with it: a mod that doesn't read must not hold a lock on the database.
        foreach (var item in board.Collect(m_Seat, clock(), hasPresence)) {
            Write(JsonSerializer.SerializeToUtf8Bytes(item, Wire.Plain.Event));
        }
    }

    private void Write(byte[] line) {
        output.Write(line);
        output.WriteByte((byte)'\n');
        output.Flush();
    }

    private static void Safely(Action action) {
        try {
            action();
        } catch (Exception exception) {
            Log.Write(exception);
        }
    }

    public static TextReader Input() {
        return new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
    }
}
