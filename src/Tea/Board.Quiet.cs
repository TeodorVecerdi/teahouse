namespace Teahouse;

/// <summary>Rule 15: whoever is in the middle of something asks not to be told until it's committed.</summary>
public sealed partial class Board {
    /// <summary>After so long the others have waited enough. Looked at when the guest takes a step, and at no other time.</summary>
    public const long MaxQuiet = 20 * Minute;
    /// <summary>What was kept comes in one piece: whole posts up to this length, and the others as lines.</summary>
    private const int MaxKept = 16_000;

    /// <summary>What gets through: the person, and whoever would change a task.</summary>
    private const string Passing = "(p.kind = 'change' or p.author in (select id from guests where kind = 'person'))";

    /// <summary>A guest asks for quiet, or is ready to hear what was said. Asking again doesn't begin the time again.</summary>
    public void Quiet(Seat seat, string agent, bool isOn, long now) {
        var isNews = database.Write(() => {
            var me = Me(seat, agent, now);
            if (me.IsQuiet == isOn) {
                return false;
            }

            if (isOn) {
                database.Run("update guests set quietSince = $2 where id = $1", me.Id, now);
            } else {
                EndQuiet(me, true);
            }

            return true;
        });
        if (isNews) {
            RingRoom(ViewerOf(seat, agent).Room, seat);
        }
    }

    /// <param name="isHandedOver">Whether what was kept goes out with the next look. If not, it waits like any other mail.</param>
    private void EndQuiet(Row me, bool isHandedOver) {
        // What rested from before would come a few steps later, and this is to be one piece.
        database.Run("update mail set state = 0 where guest = $1 and state = 3", me.Id);
        me = me with { QuietSince = null };
        var hasLines = HasLines(me);
        var hasAny = hasLines || database.Number("select exists (select 1 from mail where guest = $1 and state = 0)", me.Id) is 1;
        database.Run("update guests set quietSince = $2, waited = $3 where id = $1", me.Id, isHandedOver && hasAny ? 0 : null, hasLines ? StepsUntilLines : 0);
    }

    private static bool HasCommitted(IReadOnlyList<string>? touched) {
        return touched?.Any(static thing => IsCommit(thing)) is true;
    }

    /// <summary>
    /// "git commit" with whatever stands between the two, such as -C and a folder. Goes through a command word by word and once, because one can be as long as a
    /// file, and looks into what is quoted, which may be a command for another shell.
    /// </summary>
    internal static bool IsCommit(string command, int depth = 0) {
        var isGit = false;
        var isValue = false;
        for (var at = 0; at < command.Length;) {
            if (IsBetween(command[at])) {
                // After a new line or one of ;&| comes another command.
                isGit &= char.IsWhiteSpace(command[at]) && command[at] is not '\n';
                isValue &= isGit;
                at++;
                continue;
            }

            var start = at;
            var hasGap = false;
            while (at < command.Length && !IsBetween(command[at])) {
                if (command[at] is '"' or '\'' && command.IndexOf(command[at], at + 1) is >= 0 and var end) {
                    hasGap |= command.AsSpan(at, end - at).ContainsAny(' ', '\n', '\t');
                    at = end;
                }

                at++;
            }

            var word = command.AsSpan(start, at - start).Trim("\"'`$({})");
            if (isValue) {
                isValue = false;
            } else if (isGit && word is "commit") {
                return true;
            } else if (isGit && word is ['-', ..]) {
                isValue = word is "-C" or "-c";
            } else {
                isGit = word is "git" or "git.exe" || word.EndsWith("/git") || word.EndsWith("/git.exe") || word.EndsWith("\\git.exe");
                if (!isGit && hasGap && depth < 2 && IsCommit(word.ToString(), depth + 1)) {
                    return true;
                }
            }
        }

        return false;

        static bool IsBetween(char c) {
            return char.IsWhiteSpace(c) || c is ';' or '&' or '|' or '(' or ')';
        }
    }
}
