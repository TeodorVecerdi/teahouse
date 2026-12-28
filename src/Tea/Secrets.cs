using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Teahouse;

/// <summary>What a text goes through before it is stored: nothing in it may unlock a door or hide from a reader.</summary>
public static partial class Secrets {
    private const string Mask = "[masked]";

    /// <summary>Masks what looks like a credential, and leaves its first letters where they say whose it was.</summary>
    public static string Hide(string text) {
        text = PrivateKeys().Replace(text, "[masked private key]");
        text = PuttyKeys().Replace(text, $"${{before}} {Mask}");
        text = Tokens().Replace(text, static match => $"{match.Groups["kind"].Value}{Mask}");
        text = Addresses().Replace(text, $"${{before}}{Mask}@");
        text = Headers().Replace(text, $"${{before}}{Mask}");
        text = Told().Replace(text, $"${{before}}{Mask}");
        text = Users().Replace(text, $"${{before}}{Mask}");
        text = Logins().Replace(text, $"${{before}}{Mask}");
        text = Cookies().Replace(text, Mask);
        return Assigned().Replace(text, static match => IsHarmless(match.Groups["value"].Value, match.Groups["password"].Success && match.Groups["before"].Value.EndsWith('=')) ? match.Value : $"{match.Groups["before"].Value}{Mask}");
    }

    /// <summary>One kind of line break, no control characters, and nothing that a person looking at it wouldn't see.</summary>
    public static string Clean(string text) {
        var clean = new StringBuilder(text.Length);
        var isAfterLetter = false;
        foreach (var rune in text.ReplaceLineEndings("\n").EnumerateRunes()) {
            var isHidden = rune.Value switch {
                '\n' or '\t' => false,
                < 0x20 or >= 0x7F and < 0xA0 => true,
                0x200C or 0x200D or 0x034F or >= 0xFE00 and <= 0xFE0F => isAfterLetter, // joins emojis and Persian letters, but between Latin ones it only hides what they spell
                _ => Rune.GetUnicodeCategory(rune) is UnicodeCategory.Format // turns a line around, takes no room, or is a letter that no font shows
            };
            if (!isHidden) {
                clean.Append(rune.ToString());
                isAfterLetter = rune.IsAscii && Rune.IsLetterOrDigit(rune);
            }
        }

        return clean.ToString().Trim();
    }

    /// <summary>"password: string" and "token = GetToken(...)" are code, and "the token: it expires" is talk.</summary>
    /// <param name="isPassword">It stands right behind "password=", as in a command or a file of settings, and there a plain word is one as well.</param>
    private static bool IsHarmless(string value, bool isPassword) {
        if (value.Contains(Mask, StringComparison.Ordinal) || value[0] is '<' or '{' or '%' or '[' || Variables().IsMatch(value) || Calls().IsMatch(value) || TypeNames().IsMatch(value)) {
            return true;
        }

        return value.Length < 16 && value.All(static c => char.IsLetter(c) || c is '.' or ',' or '_' or ';' or '?' or '!') && !(isPassword && value.Length >= 8 && value.All(char.IsLetter) && !s_Placeholders.Contains(value.ToLowerInvariant()));
    }

    private static readonly HashSet<string> s_Placeholders = ["password", "passwort", "required", "optional", "changeme", "undefined", "redacted", "yourpassword", "mypassword", "placeholder", "something", "whatever", "disabled", "incorrect", "protected", "credentials"];

    // $env:DB_PASSWORD, ${PASSWORD}, $(cat key). But "$ecretPass99!" is one.
    [GeneratedRegex(@"^\$(env:)?([A-Za-z_][A-Za-z0-9_]*|\{[^}]*\}?|\(.*)[.)]*$", RegexOptions.IgnoreCase)]
    private static partial Regex Variables();

    // GetToken(source), and the beginning of GetToken(a, b). But "ab(12)cdEF99!x" goes on.
    [GeneratedRegex(@"^[\w.<>\[\]?!]+\([^()]*(\([^()]*\)?)*\)*[.!?]*$")]
    private static partial Regex Calls();

    // CancellationToken, Task<AccessToken?>: words with a capital each, which chance doesn't write.
    [GeneratedRegex(@"^([A-Z][a-z]{2,}){2,6}[?.)>]*$")]
    private static partial Regex TypeNames();

    [GeneratedRegex(@"-----BEGIN [A-Z ]*PRIVATE KEY( BLOCK)?-----[\s\S]*?(-----END [A-Z ]*PRIVATE KEY( BLOCK)?-----|\z)")]
    private static partial Regex PrivateKeys();

    // PuTTY keeps the private half behind a line that counts it.
    [GeneratedRegex(@"(?<before>\bPrivate-Lines: ?[0-9]+)\s[\s\S]*?(?=\nPrivate-MAC|\z)", RegexOptions.ExplicitCapture)]
    private static partial Regex PuttyKeys();

    // A line of a .netrc.
    [GeneratedRegex(@"(?<before>\blogin\s+\S{1,64}\s+password\s+)\S{4,}", RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture)]
    private static partial Regex Logins();

    [GeneratedRegex(@"(?<=\bcookie[""']?\s?:[^\n]{0,400}[A-Za-z0-9_-]=)(?=[^\s;""',]*[0-9])[^\s;""',]{16,}", RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture)]
    private static partial Regex Cookies();

    [GeneratedRegex("""
        (?<![A-Za-z0-9])(?:
            (?<kind>sk-ant-|sk-proj-|sk-or-|sk-|pk_live_|sk_live_|sk_test_|rk_live_|whsec_)[A-Za-z0-9_-]{16,}
          | (?<kind>gh[pousr]_|github_pat_|glpat-|npm_|pypi-|hf_|dckr_pat_|shpat_|xox[abeoprs]-|xapp-|oy2|dop_v1_|SG\.|hv[sb]\.|glsa_|gsk_|xai-|lin_api_|AT[AC]TT3|gl(?:rt|dt|cbt|ptt|ft|oas)-)[A-Za-z0-9_.-]{16,}
          | (?<kind>hooks\.slack(?:-gov)?\.com/(?:services|workflows|triggers)/)[A-Za-z0-9/_-]{16,}
          | (?<kind>discord(?:app)?\.com/api/(?:v[0-9]+/)?webhooks/[0-9]{5,}/)[A-Za-z0-9_-]{16,}
          | (?<kind>AGE-SECRET-KEY-)[A-Z0-9-]{20,}
          | (?<kind>dapi)[0-9a-fA-F]{32}(?:-[0-9])?
          | (?<kind>AKIA|ASIA)[A-Z0-9]{16}
          | (?<kind>AIza)[A-Za-z0-9_-]{30,}
          | (?<kind>ya29\.)[A-Za-z0-9_-]{20,}
          | (?<kind>)[MNO][A-Za-z0-9_-]{23,27}\.[A-Za-z0-9_-]{6}\.[A-Za-z0-9_-]{27,}
          | (?<kind>[0-9]{8,10}:)AA[A-Za-z0-9_-]{30,}
          | (?<kind>eyJ)[A-Za-z0-9_-]{8,}\.[A-Za-z0-9_-]{8,}(?:\.[A-Za-z0-9_-]*)?
        )
        """, RegexOptions.IgnorePatternWhitespace | RegexOptions.ExplicitCapture)]
    private static partial Regex Tokens();

    [GeneratedRegex(@"(?<before>\b[a-z][a-z0-9+.-]{1,15}://[^\s:/@]{0,64}:)[^\s/@]{1,256}@", RegexOptions.IgnoreCase)]
    private static partial Regex Addresses();

    [GeneratedRegex(@"(?<before>\b(authorization\s*[:=]\s*[""']?)?\b(bearer|basic)\s+)(?=[A-Za-z0-9+/_.=-]*[0-9A-Z])[A-Za-z0-9+/_.=-]{16,}", RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture)]
    private static partial Regex Headers();

    // "the password is ...", "--token ...": only what no word looks like, with a capital, a small letter and a digit.
    [GeneratedRegex(@"(?<before>\b(?i:password|passwd|passphrase|passwort|kennwort|parola|secret|token|key)(?i:\s+is)?\s+[""'`]?)(?=[^\s""'`]*[0-9][^\s""'`]*[0-9])(?=[^\s""'`]*[A-Z])(?=[^\s""'`]*[a-z])[A-Za-z0-9+/_=!@#$%^&*~-]{12,}", RegexOptions.ExplicitCapture)]
    private static partial Regex Told();

    [GeneratedRegex(@"(?<before>\s(-u|--user)[\s=]+[""']?[^\s:""']{1,64}:)[^\s""']{4,}", RegexOptions.ExplicitCapture)]
    private static partial Regex Users();

    [GeneratedRegex(@"(?<before>(\bsig|signature|(?<password>password|passwd|passphrase|pwd|passwort|kennwort|parola)|secret|token|api[_-]?key|access[_-]?key|account[_-]?key|private[_-]?key|client[_-]?secret|credentials?)[""']?\s{0,3}(:|=|:=|=>)\s{0,3}[""']?)(?<value>[^\s""',;&]{6,})", RegexOptions.IgnoreCase | RegexOptions.ExplicitCapture)]
    private static partial Regex Assigned();
}
