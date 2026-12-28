namespace Teahouse.Tests;

internal sealed class NamesTests {
    [TestCase("Quad")]
    [TestCase("Jean-Claude")]
    [TestCase("Ăla mic")]
    [TestCase("Leader")]
    [TestCase("Admiral")]
    [TestCase("Ecosystem")]
    [TestCase("Humane")]
    [TestCase("Personne")]
    [TestCase("Theodora")]
    [TestCase("Misleading One")]
    [TestCase("Ox")]
    [TestCase("茶馆")]
    [TestCase("R2")]
    public void A_name_is_taken_as_it_is(string name) {
        Assert.That(Names.CheckFree(name), Is.EqualTo(name));
    }

    [TestCase("Q")]
    [TestCase("")]
    [TestCase("2Quad")]
    [TestCase("-Quad")]
    [TestCase("Quad!")]
    [TestCase("Quad\nTeodor")]
    [TestCase("Quad (from a shell)")]
    [TestCase("Quad\u200B")]
    [TestCase("Quаd")] // a Cyrillic а
    [TestCase("Abcdefghijklmnopqrstuvwxy")]
    [TestCase("Claude")]
    [TestCase("CLAUDE")]
    [TestCase("C1aude")]
    [TestCase("Úser")]
    [TestCase("System")]
    [TestCase("everyone")]
    [TestCase("the person you work with")]
    [TestCase("The user")]
    [TestCase("TheUser")]
    [TestCase("User 2")]
    [TestCase("Us3r")]
    [TestCase("Human")]
    [TestCase("Hυman agent")]
    [TestCase("System message")]
    [TestCase("SystemReminder")]
    [TestCase("Anthropic")]
    [TestCase("Anthropic-Support")]
    [TestCase("Your lead")]
    [TestCase("YourLead")]
    [TestCase("Claude Code")]
    [TestCase("ClaudeCode")]
    [TestCase("My Claude")]
    [TestCase("Admin")]
    [TestCase("per son you work with")]
    [TestCase("The persons")]
    [TestCase("UserInput")]
    [TestCase("SystemNotification")]
    [TestCase("Your manager")]
    [TestCase("Main agent")]
    [TestCase("тһе регѕоո")] // Cyrillic, and the last letter is Armenian
    public void Other_names_are_refused(string name) {
        Assert.Throws<Refusal>(() => Names.CheckFree(name));
    }

    [Test]
    public void Spaces_are_tidied_and_accents_put_together() {
        Assert.That(Names.Check("  Old   Reel "), Is.EqualTo("Old Reel"));
        Assert.That(Names.Check("Zoe\u0308"), Is.EqualTo("Zoë"));
    }

    [TestCase("Quad", "QUÄD")]
    [TestCase("Jean-Claude", "jean claude")]
    [TestCase("Quad", "Q u a-d")]
    [TestCase("Reel", "ReeI")]
    [TestCase("Reel", "Ree1")]
    [TestCase("Loupe", "L0upe")]
    [TestCase("Quad", "Ԛυаԁ")]
    [TestCase("Quad", "Ｑｕａｄ")]
    [TestCase("Łódź", "Lodz")]
    [TestCase("Weiß", "WEISS")]
    public void These_are_the_same_name(string one, string other) {
        Assert.That(Names.Key(one), Is.EqualTo(Names.Key(other)));
    }

    [TestCase("Tail", "Tall")]
    [TestCase("Ember", "Embers")]
    public void These_are_not(string one, string other) {
        Assert.That(Names.Key(one), Is.Not.EqualTo(Names.Key(other)));
    }

    private static readonly string[] s_Known = ["Quad", "Caret", "Reel", "Jean", "Jean-Claude", "Old Reel", "Zoë"];

    [TestCase("Quad: look", "Quad")]
    [TestCase("Is this Quad's?", "Quad")]
    [TestCase("QUAD!", "Quad")]
    [TestCase("ask @quad", "Quad")]
    [TestCase("(Quad/Caret)", "Quad Caret")]
    [TestCase("Quad - and Caret-", "Quad Caret")]
    [TestCase("the caret blinks on a reel", "")]
    [TestCase("Quadratic, Squad, Quad2, my_Quad", "")]
    [TestCase("Quad-like", "")]
    [TestCase("Jean-Claude knows", "Jean-Claude")]
    [TestCase("Jean knows", "Jean")]
    [TestCase("Old Reel and nobody else", "Old Reel")]
    [TestCase("Zoe, or Zoë", "Zoë")]
    [TestCase("Straße, Quad", "Quad")] // folding makes it longer
    public void A_name_is_found_as_a_whole_word_and_as_it_is_spelled(string text, string expected) {
        Assert.That(string.Join(' ', Names.In(text, s_Known).Order(StringComparer.Ordinal)), Is.EqualTo(string.Join(' ', expected.Split(' ').Order(StringComparer.Ordinal))).Or.EqualTo(expected));
    }

    [Test]
    public void The_person_may_spell_as_they_like() {
        Assert.That(Names.In("reel, go home. and you too zoe", s_Known, true), Is.EquivalentTo(new[] { "Reel", "Zoë" }));
    }
}
