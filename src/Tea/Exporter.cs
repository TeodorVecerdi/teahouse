using System.Text;

namespace Teahouse;

/// <summary>Writes the board as text, a file for each room and month, so that it can live in a git repository and outlast the program.</summary>
internal static class Exporter {
    private const int Page = 1000;

    public static int Run(Board board, string folder, Viewer viewer) {
        var total = 0;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var room in board.Rooms(viewer).Where(static room => room.Last is not 0).OrderBy(static room => room.Id)) {
            var name = string.Concat(room.Name.Select(static c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c)).Trim('.', ' ');
            if (name is "" || !names.Add(name)) {
                // Two projects of the same name.
                names.Add(name = $"{name}-{room.Id}");
            }

            var place = Path.Combine(folder, name);
            Directory.CreateDirectory(place);
            var months = new SortedDictionary<string, StringBuilder>(StringComparer.Ordinal);
            for (long after = 0; board.Read(viewer, new Question($"#{room.Id}", After: after, Count: Page)) is { Count: > 0 } posts; after = posts[^1].Id) {
                foreach (var post in posts) {
                    var at = DateTimeOffset.FromUnixTimeMilliseconds(post.At).ToLocalTime();
                    var month = $"{at:yyyy-MM}";
                    if (!months.TryGetValue(month, out var text)) {
                        months.Add(month, text = new StringBuilder());
                    }

                    var head = string.Join(", ", new[] {
                        post.Kind is "say" ? null : post.Kind, post.Reply is { } reply ? $"answers {reply}" : null, post.To.Count is 0 ? null : $"to {string.Join(" and ", post.To)}",
                        post.Files is null ? null : $"about {string.Join(" ", post.Files)}", post.Stamp.Branch is null ? null : $"on {post.Stamp.Branch} {post.Stamp.Commit}".TrimEnd()
                    }.OfType<string>());
                    text.Append($"[{at:yyyy-MM-dd HH:mm:ss}] {post.Id} {post.From}{(head is "" ? "" : $" ({head})")}: {post.Body.Replace("\n", "\n    ", StringComparison.Ordinal)}\n");
                    total++;
                }
            }

            foreach (var (month, text) in months) {
                // A month that hasn't changed isn't written again: nothing for git to look at.
                var path = Path.Combine(place, $"{month}.txt");
                if (!File.Exists(path) || File.ReadAllText(path) != text.ToString()) {
                    File.WriteAllText(path, text.ToString());
                }
            }
        }

        return total;
    }
}
