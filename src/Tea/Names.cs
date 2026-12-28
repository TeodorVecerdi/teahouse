using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace Teahouse;

/// <summary>What a name may be, when two are the same, and who is named in a text.</summary>
public static partial class Names {
    public const int MaxLength = 24;
    private const int Composed = (int)NormalizationForm.FormC;
    private const int Decomposed = (int)NormalizationForm.FormD;
    private const int Plain = (int)NormalizationForm.FormKD; // wide and round letters too
    // Letters of other alphabets that look like a Latin one, small and folded, and the Latin ones below them.
    private const string Alike = "аеорсухіјѕԁԛԝһӏԍвкмнтгαορυνικτβηγω";
    private const string Latin = "aeopcyxijsdqwhlgbkmhtraopuviktbnyw";
    private static readonly HashSet<string> s_Reserved = [.. ((string[])["claude", "user", "system", "everyone", "assistant", "everybody", "nobody", "shell", "lobby", "teahouse", "the person"]).Select(Key)];

    private static readonly HashSet<string> s_Titles = ["person", "user", "human", "system", "claude", "anthropic", "assistant", "admin", "administrator", "owner", "boss", "lead", "operator", "moderator", "teahouse", "everyone", "everybody", "users", "persons", "people", "principal", "manager", "supervisor", "developer", "agent", "subagent"];
    private static readonly string[] s_Before = ["the", "your", "my", "our", "real", "main", "parent"];
    // UserInput is compared as userlnput: a capital I behind a small letter may be an l.
    private static readonly string[] s_After = ["message", "reminder", "prompt", "code", "agent", "note", "says", "team", "support", "input", "lnput", "notification", "turn", "result"];

    /// <summary>The name with its spaces tidied and its accents in one piece, or a refusal that says what a name looks like.</summary>
    public static string Check(string name) {
        if (name.Length > MaxLength * 8) {
            throw new Refusal("A name has 2 to 24 letters, digits, '-' and spaces, and starts with a letter.");
        }

        name = string.Join(' ', name.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        name = Normalize(name, Composed);
        if (name.Length is < 2 or > MaxLength || !char.IsLetter(name[0]) || !name.All(static c => char.IsLetterOrDigit(c) || c is '-' or ' ')) {
            throw new Refusal("A name has 2 to 24 letters, digits, '-' and spaces, and starts with a letter.");
        }

        // A Cyrillic 'а' in the middle of Quad would be a very good mask.
        if (name.Where(char.IsLetter).Select(AlphabetOf).Distinct().Count() > 1) {
            throw new Refusal("A name keeps to one alphabet, so that nobody can be mistaken for somebody else.");
        }

        return name;
    }

    /// <summary>Whether a reader would take it for the person, for the program around them or for whoever gave them their task. "the person you work with" fits into 24 letters.</summary>
    private static bool IsTitle(string name) {
        // Jean-Claude is a name. Claude Code isn't.
        if (name.Split(' ', '-').Select(static (word, i) => (Word: Bare(word), Place: i)).Any(static one => s_Titles.Contains(one.Word) && (one.Word is not "claude" || one.Place is 0))) {
            return true;
        }

        // However it is spaced: "per son you work with" is what the board itself says of the person.
        if (Key(name).Contains("youworkwith", StringComparison.Ordinal)) {
            return true;
        }

        // Written in one piece: TheUser, ClaudeCode, YourLead. Leader and Ecosystem are words of their own.
        var key = Bare(name);
        while (s_Before.FirstOrDefault(word => key.StartsWith(word, StringComparison.Ordinal)) is { } before) {
            key = key[before.Length..];
        }

        while (s_After.FirstOrDefault(word => key.EndsWith(word, StringComparison.Ordinal)) is { } after) {
            key = key[..^after.Length];
        }

        return s_Titles.Contains(key);
    }

    /// <summary>A word as it is compared, without a number behind it, and with the digits that stand in for a letter.</summary>
    private static string Bare(string word) {
        return Key(word.TrimEnd('0', '1', '2', '3', '4', '5', '6', '7', '8', '9')).Replace('3', 'e').Replace('4', 'a').Replace('5', 's').Replace('7', 't');
    }

    /// <summary>Refuses the names that would be taken for somebody or something else.</summary>
    public static string CheckFree(string name) {
        name = Check(name);
        if (s_Reserved.Contains(Key(name)) || IsTitle(name)) {
            throw new Refusal($"\"{name}\" would be mistaken for somebody or something else. Pick one that is only yours.");
        }

        return name;
    }

    /// <summary>
    /// What two names have in common when a reader would take one for the other: no case, no accents, no gaps, and no letter or digit that only looks like the one it
    /// should be. All of Quad can be written in Cyrillic.
    /// </summary>
    public static string Key(string name) {
        name = Normalize(name.Trim(), Plain);
        var key = new char[name.Length];
        for (var i = 0; i < key.Length; i++) {
            key[i] = name[i] switch {
                '0' => 'o',
                '1' => 'l',
                'I' when i > 0 && char.IsLower(name[i - 1]) => 'l', // ReeI
                var c => c
            };
        }

        return string.Concat(Fold(new string(key)).Where(static c => c is not (' ' or '-')).Select(static c => Alike.IndexOf(c) is >= 0 and var at ? Latin[at] : c));
    }

    /// <summary>Without case and accents.</summary>
    public static string Fold(string text) {
        var folded = new StringBuilder(text.Length);
        foreach (var c in Normalize(text, Decomposed)) {
            if (char.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark) {
                continue;
            }

            switch (char.ToLowerInvariant(c)) {
                case 'ø': folded.Append('o'); break;
                case 'đ' or 'ð': folded.Append('d'); break;
                case 'ł': folded.Append('l'); break;
                case 'ı': folded.Append('i'); break;
                case 'ß': folded.Append("ss"); break;
                case 'æ': folded.Append("ae"); break;
                case 'œ': folded.Append("oe"); break;
                case var lower: folded.Append(lower); break;
            }
        }

        return folded.ToString();
    }

    /// <summary>
    /// Those of <paramref name="names"/> that stand in the text as whole words. An agent has to write a name as it is spelled, because Caret and
    /// Reel are words too and "the caret blinks" calls nobody. "@caret" always does, and so does anything when <paramref name="isLoose"/>. When <paramref name="needsAt"/>
    /// nothing else does.
    /// </summary>
    public static List<string> In(string text, IEnumerable<string> names, bool isLoose = false, bool needsAt = false) {
        var found = new List<string>();
        var plain = Fold(text);
        // Folding can change the length ('ß'), and then the two can't be compared place by place.
        var original = plain.Length == text.Length ? text : null;
        var taken = new bool[plain.Length];
        // The longest first, so that Jean-Claude isn't Jean.
        foreach (var name in names.OrderByDescending(static name => name.Length)) {
            var key = Fold(name);
            for (var at = plain.IndexOf(key, StringComparison.Ordinal); at >= 0; at = plain.IndexOf(key, at + 1, StringComparison.Ordinal)) {
                var end = at + key.Length;
                if (taken[at] || !IsEdge(plain, at - 1, -1) || !IsEdge(plain, end, 1)) {
                    continue;
                }

                var isCalled = isLoose && !needsAt || at > 0 && plain[at - 1] == '@';
                if (!isCalled && (needsAt || original is not null && !IsSpelled(original.AsSpan(at, key.Length), name))) {
                    continue;
                }

                taken.AsSpan(at, key.Length).Fill(true);
                if (!found.Contains(name)) {
                    found.Add(name);
                }
            }
        }

        return found;
    }

    /// <summary>The same capitals. A name in capitals only is somebody being called loudly.</summary>
    private static bool IsSpelled(ReadOnlySpan<char> written, string name) {
        var isShouted = true;
        var isSame = written.Length == name.Length;
        for (var i = 0; i < written.Length; i++) {
            isShouted &= !char.IsLower(written[i]);
            isSame &= isSame && char.IsUpper(written[i]) == char.IsUpper(name[i]);
        }

        return isSame || isShouted;
    }

    private static bool IsEdge(string text, int at, int step) {
        if (at < 0 || at >= text.Length) {
            return true;
        }

        if (text[at] is '-') {
            // "Jean-Claude" is one word, "Quad - look" and "Quad-" are not.
            var next = at + step;
            return next < 0 || next >= text.Length || !char.IsLetterOrDigit(text[next]);
        }

        return !char.IsLetterOrDigit(text[at]) && text[at] is not '_';
    }

    /// <summary>Those that have letters which look like another's, each for itself. The rest have none, and the three of Japanese stand in one word.</summary>
    private static int AlphabetOf(char c) {
        return c switch {
            _ when IsLatin(c) => 0,
            >= (char)0x370 and < (char)0x400 or >= (char)0x1F00 and < (char)0x2000 => 1, // Greek
            >= (char)0x400 and < (char)0x530 or >= (char)0x1C80 and < (char)0x1C90 or >= (char)0x2DE0 and < (char)0x2E00 or >= (char)0xA640 and < (char)0xA6A0 => 2, // Cyrillic
            >= (char)0x530 and < (char)0x590 => 3, // Armenian
            >= (char)0x13A0 and < (char)0x1400 or >= (char)0xAB70 and < (char)0xABC0 => 4, // Cherokee
            >= (char)0x2C80 and < (char)0x2D00 => 5, // Coptic
            _ => 6
        };
    }

    private static bool IsLatin(char c) {
        return c < 0x250 || c is >= (char)0x1E00 and < (char)0x1F00;
    }

    /// <summary>
    /// Splits 'é' into 'e' and its accent, or puts them together. The program is built without the tables for that (it starts faster and is
    /// smaller), and <see cref="string.Normalize()"/> then quietly does nothing. Windows has them anyway.
    /// </summary>
    private static string Normalize(string text, int form) {
        if (text.All(char.IsAscii)) {
            return text;
        }

        if (!OperatingSystem.IsWindows()) {
            return text.Normalize((NormalizationForm)form);
        }

        var buffer = new char[text.Length * 4 + 16];
        var length = NormalizeString(form, text, text.Length, buffer, buffer.Length);
        // Half of an emoji on its own is refused; take such a text as it is.
        return length > 0 ? new string(buffer, 0, length) : text;
    }

    [LibraryImport("normaliz.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int NormalizeString(int form, string source, int sourceLength, [Out] char[] destination, int destinationLength);
}
