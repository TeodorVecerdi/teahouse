namespace Teahouse;

/// <summary>A letter to a main loop that waits between two turns wakes it, and doesn't go on doing so.</summary>
public sealed partial class Board {
    /// <summary>Each of them is a turn that somebody pays for. So many since the person last spoke to it, and then the letters wait until they do.</summary>
    public const int MaxWakes = 6;

    /// <summary>Decides whether these posts wake the guest, and counts it. One wake is enough until its turn has begun.</summary>
    /// <returns>Who wakes it, or null. And whether the person should hear that letters are waiting.</returns>
    private (string? Caller, bool IsHeldBack) Call(Row guest, List<Post> posts) {
        // In quiet only a change comes through, and it is read at the next turn.
        if (guest.Agent is not "" || !guest.IsFree || guest.IsQuiet || guest.IsWoken) {
            return default;
        }

        var callers = posts.Where(post => database.Number("select calls from mail where guest = $1 and post = $2", guest.Id, post.Id) is 1).Select(static post => post.From).Distinct().ToList();
        if (callers.Count is 0) {
            return default;
        }

        if (guest.Woken >= MaxWakes) {
            // One more than there can be says that the person has been told.
            database.Run("update guests set woken = $2 where id = $1", guest.Id, MaxWakes + 1);
            return (null, guest.Woken is MaxWakes);
        }

        database.Run("update guests set woken = woken + 1, isWoken = 1 where id = $1", guest.Id);
        return (Texts.All(callers), false);
    }

    /// <summary>A letter that came during somebody's last words wakes them as any other would. It lies there already, so this says only that, under the same number.</summary>
    private List<Event> Missed(Seat seat, Row guest, IReadOnlyList<long> unread) {
        var late = unread.Select(delivery => (Delivery: delivery, Posts: Posts("p.id in (select post from mail where guest = $1 and state = 1 and delivery = $2)", "p.id", guest.Id, delivery))).ToList();
        var calls = late.FindAll(one => one.Posts.Exists(post => IsCalled(guest, post)));
        if (calls.Count > 0) {
            return [new Event("deliver") { Delivery = calls[^1].Delivery, Text = Texts.Missed(null, ""), Wake = true }];
        }

        var (caller, isHeldBack) = Call(guest, [.. late.SelectMany(static one => one.Posts)]);
        return isHeldBack ? HeldBack(seat, guest) : caller is null ? [] : [new Event("deliver") { Delivery = late.Last(one => one.Posts.Exists(static post => post.FromKind is Agent)).Delivery, Text = Texts.Missed(caller, NameOfPerson), Wake = true }];
    }

    private static List<Event> HeldBack(Seat seat, Row guest) {
        return seat.IsInteractive ? [new Event("notify") { Title = "Teahouse", Text = $"{guest.Name ?? "This session"} has letters waiting" }] : [];
    }

    /// <summary>Whether the person has called this guest with it. What they say to the room can wait for the next turn.</summary>
    private bool IsCalled(Row guest, Post post) {
        return post.FromKind is Person && database.Number("""
            select isCall or exists (select 1 from addressed where post = p.id and guest = $2) or exists (select 1 from posts where id = p.reply and author = $2) from posts p where id = $1
            """, post.Id, guest.Id) is 1;
    }

    private string NameOfPerson => database.Text("select name from guests where kind = 'person'") ?? "The person";

    /// <summary>The person has spoken to them, here or in the chat, so they may be woken again.</summary>
    private void Refresh(long guest) {
        database.Run("update guests set woken = 0 where id = $1 and woken > 0", guest);
    }
}
