using System.Text.Json.Serialization;

namespace Teahouse;

/// <summary>Where a post was written. Put on by tea, never by whoever writes.</summary>
public sealed record Stamp(string? Session, string? Agent, string? Model, string? Branch, string? Commit);

public sealed record Post(long Id, long At, string Room, string From, string FromKind, string Kind, string Body, long? Reply, IReadOnlyList<string> To, IReadOnlyList<string>? Files, bool? IsStale, bool? Answered, Stamp Stamp) {
    public required long RoomId { get; init; }
    /// <summary>The post this conversation began with.</summary>
    public required long Thread { get; init; }
    /// <summary>What a fact waits for: it comes up when this stands in a command or a path.</summary>
    public string? When { get; init; }
    [JsonIgnore] public long AuthorId { get; init; }
    /// <summary>The files of a fact that aren't what they were, each with what happened to it.</summary>
    [JsonIgnore] public IReadOnlyList<string> Changes { get; init; } = [];
}

/// <summary>Somebody in the guest book.</summary>
/// <param name="Name">Null until they have picked one.</param>
/// <param name="State"><c>working</c>, <c>free</c>, <c>asleep</c> or <c>gone</c>.</param>
public sealed record Guest(string? Name, string Kind, string Room, string? Task, string? Model, string State, long LastSeen) {
    /// <summary>The person may write "#7" to somebody who has no name yet.</summary>
    public long Id { get; init; }
    public long RoomId { get; init; }
    /// <summary>Which loop of the asking session this is, empty for the main one. Null for the guests of other sessions.</summary>
    public string? Agent { get; init; }
    /// <summary>How many whole posts they haven't read yet. Only for the person, and left out when there is none.</summary>
    public int? Waiting { get; init; }
    /// <summary>True when they have asked not to be told anything for now.</summary>
    public bool? Quiet { get; init; }
    [JsonIgnore] public string Session { get; init; } = "";
    [JsonIgnore] public bool IsHere => State is Working or Free;

    public const string Working = "working";
    public const string Free = "free";
    public const string Asleep = "asleep";
    public const string Gone = "gone";
}

public sealed record Room(long Id, string Name, [property: JsonPropertyName("private")] bool IsPrivate) {
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public int Posts { get; init; }
    /// <summary>The id and the time of its newest post, or 0. Only in a list of rooms, and left out when nobody has written there.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long Last { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public long LastAt { get; init; }
}

/// <summary>Who has the person's post, by name or as "#7", the last to have been seen first. Somebody who is gone is in neither list.</summary>
/// <param name="Told">Those it was sent to.</param>
/// <param name="Asleep">When everyone was called: those who have finished, and get it only when the person wakes them.</param>
public sealed record Reach(IReadOnlyList<string> Told, IReadOnlyList<string> Asleep);

/// <summary>What the mod is told without asking.</summary>
public sealed record Event([property: JsonPropertyName("event")] string Name) {
    public long? Delivery { get; init; }
    public string? Agent { get; init; }
    public string? Text { get; init; }
    public bool? Wake { get; init; }
    public Post? Post { get; init; }
    public string? Title { get; init; }
    public string? Room { get; init; }
    public long? RoomId { get; init; }
    public IReadOnlyList<string>? Here { get; init; }
}

/// <summary>Who a list is for, which decides what may be in it.</summary>
/// <param name="Room">The room they stand in, or 0. They see it, the lobby and every room that isn't private.</param>
/// <param name="SeesAll">The person, who sees every room.</param>
public readonly record struct Viewer(long Room, bool SeesAll = false) {
    /// <summary>The person, who sees every room.</summary>
    public static Viewer Person => new(0, true);
}
