namespace Teahouse;

/// <summary>Who is meant by a "to" that is nobody's name. Two who start together have none yet, and know each other by what they do.</summary>
public sealed partial class Board {
    /// <summary>What agents add to the work somebody does: "the writer", "writer-half".</summary>
    private static readonly string[] s_Additions = ["the", "agent", "half", "side", "one", "colleague"];
    private static readonly string[] s_Nameless = ["without a name", "no name", "nameless", "unnamed"];

    /// <summary>
    /// The one guest who fits, or null: by number, by the words of their task, or as the only one without a name. Two who fit are none, because a
    /// line to everybody does less harm than the whole post in the wrong hands. Looks in the room of the post and among the author's own session, whose
    /// agents may work elsewhere, and nowhere else: so it can't tell anything about another room.
    /// </summary>
    private Guest? Meant(string to, Row me, Room room) {
        // Somebody's name, or nearly: then it's meant to be that one, and nobody else may get it.
        if (IsNearlyAName(to)) {
            return null;
        }

        var there = Guests("$1 is not null and $2 is not null and g.kind = 'agent' and (g.room = $3 or g.session = $5) and g.id <> $4", "g.id", room.Id, false, room.Id, me.Id, me.Session).FindAll(static guest => guest.State is not Guest.Gone);
        if (to.Trim().TrimStart('@', '#') is [>= '0' and <= '9', ..] number) {
            // "#7 (no name yet)" is how a list calls them, and some copy all of it.
            return long.TryParse(number.AsSpan(0, number.AsSpan().IndexOfAnyExceptInRange('0', '9') is >= 0 and var end ? end : number.Length), out var id) ? there.Find(guest => guest.Id == id) : null;
        }

        // Whoever is at work is meant before somebody who did the same and has finished.
        return ByWhatTheyDo(to, room, there.FindAll(static guest => guest.IsHere)) ?? ByWhatTheyDo(to, room, there);
    }

    private static Guest? ByWhatTheyDo(string to, Room room, List<Guest> there) {
        var text = Names.Fold(to);
        if (s_Nameless.Any(text.Contains)) {
            var nameless = there.FindAll(static guest => guest.Name is null);
            // A session that hasn't said what it does is there as well, but that one is hardly meant.
            var busy = nameless.FindAll(static guest => guest.Task is not null);
            return busy is [var one] ? one : busy.Count is 0 && nameless is [var only] ? only : null;
        }

        var words = Split(to).Except(Split(room.Name)).Except(s_Additions).ToList();
        return words.Count > 0 && there.FindAll(guest => guest.Task is not null && !words.Except(Split(guest.Task)).Any()) is [var worker] ? worker : null;
    }

    private bool IsNearlyAName(string to) {
        var key = KeyOf(to);
        return IsPersons(to) || SoundsLikePerson(to) || database.All("select key from guests where key is not null", static row => row.GetString(0)).Exists(name => name == key || name.Length > 3 && IsOneOff(name, key));
    }

    /// <summary>Whether one letter more, less or other makes them the same.</summary>
    private static bool IsOneOff(string one, string other) {
        if (Math.Abs(one.Length - other.Length) > 1) {
            return false;
        }

        var start = one.AsSpan().CommonPrefixLength(other);
        var rest = one.AsSpan(start);
        var others = other.AsSpan(start);
        return rest.Length == others.Length ? rest.Length is 0 || rest[1..].SequenceEqual(others[1..]) : rest.Length > others.Length ? rest[1..].SequenceEqual(others) : others[1..].SequenceEqual(rest);
    }

    private static List<string> Split(string text) {
        return [.. new string([.. Names.Fold(text).Select(static c => char.IsLetterOrDigit(c) ? c : ' ')]).Split(' ', StringSplitOptions.RemoveEmptyEntries).Distinct()];
    }
}
