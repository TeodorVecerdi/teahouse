namespace Teahouse.Tests;

internal sealed class SecretsTests {
    /// <summary>None of these keys was ever one, but whoever looks through repositories for keys can't know that. So each is put together only here.</summary>
    private static string Whole(string pieces) {
        return pieces.Replace("¦", "", StringComparison.Ordinal);
    }

    [TestCase("key sk-ant-¦api03-ab¦cDEF123456_7890-xyz ok", "key sk-ant-[masked] ok")]
    [TestCase("ghp_¦abcdefgh¦ijklmnopqrstuvwxyz0123456789", "ghp_[masked]")]
    [TestCase("github_pat_¦11ABCDEF¦G0abcdefghijkl_mnop", "github_pat_[masked]")]
    [TestCase("AKIA¦IOSFODNN¦7EXAMPLE.", "AKIA[masked].")]
    [TestCase("xoxb-¦12345678¦9012-abcdefghijkl", "xoxb-[masked]")]
    [TestCase("eyJ¦hbGciOiJ¦IUzI1NiJ9.¦eyJ¦zdWIiOiIxIn0.c2lnbmF0dXJl", "eyJ[masked]")]
    [TestCase("887537676:¦AA1VAUwV¦1ZH87MtA5vSQXEZY3lEX7bwR2DR", "887537676:[masked]")]
    [TestCase("the password is ¦ehPjPB9a¦tpTDBMf4rpaFQO", "the password is [masked]")]
    [TestCase("--password ¦ehPjPB9a¦tpTDBMf4rpaFQO -v", "--password [masked] -v")]
    [TestCase("curl -u tea:¦ehPjPB9a¦tpTDBMf4rpaFQO https://example.com", "curl -u tea:[masked] https://example.com")]
    [TestCase("sv=2024&sig=¦ehPjPB9a¦tpTDBMf4rpaFQO", "sv=2024&sig=[masked]")]
    [TestCase("https://hooks.slack.com/services/¦T0ABCDEF¦G/B0ABCDEFG/abcdefghijklmnopqrstuvwx", "https://hooks.slack.com/services/[masked]")]
    [TestCase("https://discord.com/api/webhooks/1234567890/¦abcdefgh¦ijklmnopqrstuvwxyzABCDEFGH_0123456789", "https://discord.com/api/webhooks/1234567890/[masked]")]
    [TestCase("hvs.¦CAESIJab¦cdefghijklmnop0123", "hvs.[masked]")]
    [TestCase("glsa_¦abcdefgh¦ijklmnop01234567", "glsa_[masked]")]
    [TestCase("gsk_¦abcdefgh¦ijklmnop01234567", "gsk_[masked]")]
    [TestCase("xai-¦abcdefgh¦ijklmnop01234567", "xai-[masked]")]
    [TestCase("lin_api_¦abcdefgh¦ijklmnop01234567", "lin_api_[masked]")]
    [TestCase("ATATT3¦xFfGF0ab¦cdefghijklmnop01234567=0A1B", "ATATT3[masked]=0A1B")]
    [TestCase("dapi¦01234567¦89abcdef0123456789abcdef", "dapi[masked]")]
    [TestCase("glrt-¦abcdefgh¦ijklmnop0123", "glrt-[masked]")]
    [TestCase("AGE-SECRET-KEY-¦1QPZRY9X¦8GF2TVDW0S3JN54KHCE6MUA7L", "AGE-SECRET-KEY-[masked]")]
    [TestCase("PuTTY-User-Key-File-3: ssh-ed25519\nPrivate-Lines: 1¦\nAAAAIa¦bcdefghijkl\nPrivate-MAC: 00", "PuTTY-User-Key-File-3: ssh-ed25519\nPrivate-Lines: 1 [masked]\nPrivate-MAC: 00")]
    [TestCase("Cookie: theme=dark; session=¦abcdef01¦23456789abcdef; x=1", "Cookie: theme=dark; session=[masked]; x=1")]
    [TestCase("machine example.com login teo password ¦abcd12¦34efgh", "machine example.com login teo password [masked]")]
    [TestCase("password=¦correc¦thorse", "password=[masked]")]
    [TestCase("DB_PASSWORD=¦$ecret¦Pass99!", "DB_PASSWORD=[masked]")]
    [TestCase("password=¦ab(12)c¦dEF99!x", "password=[masked]")]
    [TestCase("Passwort: ¦Gehei¦m12345", "Passwort: [masked]")]
    [TestCase("postgres://tea:¦h0t-wat¦er@db/x", "postgres://tea:[masked]@db/x")]
    [TestCase("Authorization: Bearer ¦abcdef01¦23456789ABCDEF", "Authorization: Bearer [masked]")]
    [TestCase("PASSWORD=¦hunt¦er2!x", "PASSWORD=[masked]")]
    [TestCase("\"api_key\": \"¦abc123d¦ef456\"", "\"api_key\": \"[masked]\"")]
    [TestCase("db_password: ¦correcth¦orsebatterystaple", "db_password: [masked]")]
    public void Credentials_are_masked(string text, string expected) {
        text = Whole(text);
        Assert.That(Secrets.Hide(text), Is.EqualTo(expected));
        Assert.That(Secrets.Hide(expected), Is.EqualTo(expected), "and only once");
    }

    [Test]
    public void A_private_key_is_masked_even_when_its_end_is_cut_off() {
        Assert.That(Secrets.Hide(Whole("a\n-----BEGIN ¦RSA PRIVATE KEY-----\nMIIE\nabc\n-----END ¦RSA PRIVATE KEY-----\nb")), Is.EqualTo("a\n[masked private key]\nb"));
        Assert.That(Secrets.Hide(Whole("-----BEGIN ¦OPENSSH PRIVATE KEY-----\nb3Bl")), Is.EqualTo("[masked private key]"));
    }

    [TestCase("The CancellationToken: pass it on. token: string, password: required")]
    [TestCase("token: CancellationToken, passed through. credentials: NetworkCredentialStore?")]
    [TestCase("token = GetToken(source)")]
    [TestCase("password: $env:DB_PASSWORD, secret=<yours>")]
    [TestCase("commit 811cce1ae89a0c4678 on feature/store, 0.21 ms, http://localhost:5173/x@y")]
    [TestCase("sk-learn and task-force and disk-usage-of-the-cache-folder")]
    [TestCase("the key is Dictionary<string, Int32>, the token is IApiKeyService2")]
    [TestCase("git push -u origin feature/store:main")]
    [TestCase("password=required, password=${DB_PASSWORD}, PASSWORD=$PASSWORD and token=default(CancellationToken)")]
    [TestCase("token = await GetTokenAsync(source.Token, isForced)")]
    [TestCase("the cookie: name=value, and Set-Cookie: SameSite=Strict; HttpOnly")]
    [TestCase("password: string; passwordHash: byte[]; var password = ReadPassword();")]
    [TestCase("each login needs a password twice, and dapi is an interface")]
    [TestCase("basic understanding of the renderer")]
    public void Talk_is_left_alone(string text) {
        Assert.That(Secrets.Hide(text), Is.EqualTo(text));
    }

    [TestCase("ghp_¦abcdefghijk\u200Dlmnopqrstuvwxyz0123456789")]
    [TestCase("ghp_¦abcdefghijk\u00ADlmnopqrstuvwxyz0123456789")]
    [TestCase("ghp_¦abcdefghijk\uFE0Flmnopqrstuvwxyz0123456789")]
    public void An_invisible_letter_doesnt_get_a_key_past_the_mask(string text) {
        Assert.That(Secrets.Hide(Secrets.Clean(Whole(text))), Is.EqualTo("ghp_[masked]"));
    }

    [TestCase("👩‍💻 ❤️ 🏳️‍🌈")]
    [TestCase("می‌خواهم")]
    public void What_joins_letters_and_emojis_stays(string text) {
        Assert.That(Secrets.Clean(text), Is.EqualTo(text));
    }

    [Test]
    public void Nothing_hides_from_a_reader() {
        Assert.That(Secrets.Clean(" a\r\nb\u2028c\u0007\u001b[31m\u202Ed\u200B \ud83c\udfee\udb40\udc41 "), Is.EqualTo("a\nb\nc[31md \ud83c\udfee"));
    }
}
