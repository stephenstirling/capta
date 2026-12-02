using Capta.Services;

namespace Capta.Tests;

public class PersonalInfoTests
{
    /// <summary>A line of recognised words: 8 px per character, 16 px high, starting at x = 10.</summary>
    private static RecognizedLine Line(string text, double y = 20)
    {
        var words = new List<RecognizedWord>();
        double x = 10;
        foreach (var word in text.Split(' '))
        {
            words.Add(new RecognizedWord(word, x, y, word.Length * 8, 16));
            x += word.Length * 8 + 8;
        }
        return new RecognizedLine(words);
    }

    private static IReadOnlyList<PersonalInfoMatch> Find(params string[] lines) =>
        PersonalInfo.Find(lines.Select(l => Line(l)));

    [Fact]
    public void FindsAnEmailAddress()
    {
        var match = Assert.Single(Find("Contact me@example.com today"));
        Assert.Equal(PersonalInfoKind.Email, match.Kind);
        Assert.Equal("me@example.com", match.Text);
    }

    [Fact]
    public void AnEmailInPunctuationIsFoundWithoutIt()
    {
        var match = Assert.Single(Find("Mail (jo.smith+tag@mail.example.co.uk), please"));
        Assert.Equal("jo.smith+tag@mail.example.co.uk", match.Text);
    }

    [Theory]
    [InlineData("(555) 123-4567")]
    [InlineData("555-123-4567")]
    [InlineData("555.123.4567")]
    [InlineData("555 123 4567")]
    [InlineData("+1 555 123 4567")]
    [InlineData("1-800-555-0199")]
    public void FindsPhoneNumbers(string number)
    {
        var match = Assert.Single(Find($"Call {number} now"));
        Assert.Equal(PersonalInfoKind.Phone, match.Kind);
        Assert.Equal(number, match.Text);
    }

    [Theory]
    [InlineData("4111 1111 1111 1111")]
    [InlineData("4111-1111-1111-1111")]
    [InlineData("1234567890123")]       // 13 digits is the shortest long run
    [InlineData("1234567890123456789")]
    public void FindsLongDigitRuns(string number)
    {
        var match = Assert.Single(Find($"Card {number} exp"));
        Assert.Equal(PersonalInfoKind.Number, match.Kind);
        Assert.Equal(number, match.Text);
    }

    [Fact]
    public void TwelveDigitsIsNotALongRun()
    {
        // 10 to 12 bare digits read as a phone number; 13 and up are the long-run rule.
        var match = Assert.Single(Find("Ref 123456789012 ok"));
        Assert.Equal(PersonalInfoKind.Phone, match.Kind);
    }

    [Theory]
    [InlineData("Mail me@example.com.", "me@example.com")]
    [InlineData("Mail <ME.Smith@Example.COM> now", "ME.Smith@Example.COM")]
    [InlineData("a_b-c+tag@sub.domain.example.org", "a_b-c+tag@sub.domain.example.org")]
    public void FindsEmailVariants(string text, string expected) =>
        Assert.Equal(expected, Assert.Single(Find(text)).Text);

    [Theory]
    [InlineData("Follow @mention on social")]
    [InlineData("user@ is incomplete")]
    [InlineData("see example.com for more")]
    [InlineData("a@b is not an address")]
    public void IgnoresTextThatIsNotAnEmail(string text) => Assert.Empty(Find(text));

    [Theory]
    [InlineData("+44 20 7946 0958")]   // international (12 digits, grouped: found as a long number is not required)
    [InlineData("(020) 7946 0958")]
    [InlineData("020.7946.0958")]
    public void FindsInternationalPhoneFormats(string number)
    {
        var match = Assert.Single(Find($"Tel {number} now"));
        Assert.Contains(match.Kind, new[] { PersonalInfoKind.Phone, PersonalInfoKind.Number });
        Assert.Equal(number.TrimStart('+'), match.Text.TrimStart('+'));
    }

    [Theory]
    [InlineData("Updated 2026-10-15")]
    [InlineData("Server 192.168.100.100 is up")]
    [InlineData("Build 10.0.26100.5000")]
    [InlineData("Total $1,234,567.89")]
    [InlineData("Version 3.2.1")]
    [InlineData("Time 12:30:45")]
    [InlineData("Order 1234567")]
    [InlineData("Page 42 of 300")]
    [InlineData("name at example dot com")]
    [InlineData("task-force members")]
    [InlineData("Enter your password")]
    [InlineData("Reset your password: click here")]
    [InlineData("SSN: not provided")]
    [InlineData("order 123-45-678")]
    [InlineData("ref 1234-56-7890")]
    public void IgnoresThingsThatOnlyLookLikeNumbersOrEmails(string text) =>
        Assert.Empty(Find(text));

    [Fact]
    public void ACardNumberIsNotAlsoAPhoneNumber() =>
        Assert.Equal(PersonalInfoKind.Number, Assert.Single(Find("4111 1111 1111 1111")).Kind);

    [Fact]
    public void TheBoundsCoverTheWordsPlusPadding()
    {
        // "me@example.com" is one word: x 10 + 8 per character, 16 px high, at y = 20.
        var line = new RecognizedLine([new RecognizedWord("me@example.com", 10, 20, 112, 16)]);
        var bounds = Assert.Single(PersonalInfo.Find([line])).Bounds;
        Assert.Equal((7, 17, 118, 22), (bounds.X, bounds.Y, bounds.Width, bounds.Height));
    }

    [Fact]
    public void ANumberSplitAcrossWordsCoversAllOfThem()
    {
        // "(555)" at x = 10 (5 chars, 40 px) and "123-4567" at x = 58 (8 chars, 64 px).
        var match = Assert.Single(Find("(555) 123-4567"));
        Assert.Equal(7, match.Bounds.X);
        Assert.Equal(58 + 64 + 3, match.Bounds.X + match.Bounds.Width);
    }

    [Fact]
    public void OnlyTheWordsAMatchTouchesAreCovered()
    {
        var match = Assert.Single(Find("Write to me@example.com now"));
        // "Write" (10..50), "to" (58..74), the address starts at x = 82.
        Assert.Equal(79, match.Bounds.X);
    }

    [Fact]
    public void MatchesComeBackInReadingOrder()
    {
        var lines = new[] { Line("call 555-123-4567", y: 20), Line("or mail a@b.org", y: 60) };
        var matches = PersonalInfo.Find(lines);
        Assert.Equal(new[] { PersonalInfoKind.Phone, PersonalInfoKind.Email }, matches.Select(m => m.Kind));
    }

    [Fact]
    public void DescribesWhatWasFound()
    {
        var matches = Find("a@b.org", "555-123-4567", "(555) 987-6543", "4111 1111 1111 1111");
        Assert.Equal("1 email address, 2 phone numbers, 1 long number", PersonalInfo.Describe(matches));
        Assert.Equal("2 email addresses", PersonalInfo.Describe(Find("a@b.org", "c@d.org")));
    }

    [Theory]
    [InlineData("Contact: jane.doe@example. com")]   // Windows OCR on 100% screen text
    [InlineData("Contact: jane.doe @example.com")]
    [InlineData("Contact: jane.doe@ example.com")]
    public void AnEmailSplitByOcrIsJoined(string line)
    {
        var match = Assert.Single(Find(line));
        Assert.Equal(PersonalInfoKind.Email, match.Kind);
        Assert.Equal("jane.doe@example.com", match.Text);
    }

    [Fact]
    public void WordsAreNotJoinedWithoutAnAt()
    {
        Assert.Empty(Find("End of line. com Next"));
    }

    [Theory]
    [InlineData("Account: 550ØØØØØØØØØØØØ4")] // slashed zeros (Cascadia, Consolas)
    [InlineData("Account: 55oooooooooooo04")]
    [InlineData("Account: 55OOOOOOOOOOOO04")]
    public void ZerosDrawnWithASlashAreReadAsZero(string line)
    {
        var match = Assert.Single(Find(line));
        Assert.Equal(PersonalInfoKind.Number, match.Kind);
        Assert.Equal("5500000000000004", match.Text);
    }

    [Fact]
    public void WordsWithLettersKeepTheirOs()
    {
        // "Room" and "Oslo" aren't numbers, and a lone O isn't a digit run.
        Assert.Empty(Find("Room 12 in Oslo O 2024"));
    }

    [Theory]
    [InlineData("Inbox - jane.doe@example.com - Mail", "Inbox - [redacted] - Mail")]
    [InlineData("Call +1 555 123 4567 - Contacts", "Call [redacted] - Contacts")]
    [InlineData("Card 4111 1111 1111 1111", "Card [redacted]")]
    [InlineData("a@example.com and b@example.org", "[redacted] and [redacted]")]
    [InlineData("AWS AKIAIOSFODNN7EXAMPLE console", "AWS [redacted] console")]
    [InlineData("Inbox - token=abcdef123456 - Mail", "Inbox - token=[redacted] - Mail")]
    [InlineData("SSN 123-45-6789 form", "SSN [redacted] form")]
    [InlineData("IBAN DE89 3704 0044 0532 0130 00 ok", "IBAN [redacted] ok")]
    public void ScrubReplacesPersonalInfoInPlainText(string title, string expected) =>
        Assert.Equal(expected, PersonalInfo.Scrub(title));

    [Theory]
    [InlineData("Quarterly report - Excel")]
    [InlineData("192.168.100.200 - Router")]
    [InlineData("Build 2026-11-21 12:00")]
    [InlineData("")]
    public void ScrubLeavesOrdinaryTextAlone(string title) =>
        Assert.Equal(title, PersonalInfo.Scrub(title));

    [Fact]
    public void ScrubPassesNullThrough() => Assert.Null(PersonalInfo.Scrub(null));

    [Theory]
    [InlineData("SSN 123-45-6789", "123-45-6789")]
    [InlineData("SSN 123 45 6789", "123 45 6789")]
    public void FindsASocialSecurityNumber(string line, string expected)
    {
        var match = Assert.Single(Find(line));

        Assert.Equal(PersonalInfoKind.Ssn, match.Kind);
        Assert.Equal(expected, match.Text);
        Assert.Equal("Social Security number", match.Label);
    }

    [Theory]
    [InlineData("000-12-3456")]  // area 000 is never issued
    [InlineData("666-12-3456")]
    [InlineData("900-12-3456")]  // 900-999 are never issued
    [InlineData("123-00-4567")]  // group 00
    [InlineData("123-45-0000")]  // serial 0000
    public void IgnoresNumbersTheSsaNeverIssues(string text) =>
        Assert.Empty(Find(text));

    [Theory]
    [InlineData("IBAN DE89 3704 0044 0532 0130 00", "DE89 3704 0044 0532 0130 00")]
    [InlineData("GB82WEST12345698765432", "GB82WEST12345698765432")]
    [InlineData("IBAN: FR14 2004 1010 0505 0001 3M02 606", "FR14 2004 1010 0505 0001 3M02 606")]
    public void FindsAnIbanWithValidCheckDigits(string line, string expected)
    {
        var match = Assert.Single(Find(line));

        Assert.Equal(PersonalInfoKind.Iban, match.Kind);
        Assert.Equal(expected, match.Text);
    }

    [Fact]
    public void DoesNotTakeAnIbanShapedStringWithBadCheckDigitsForAnIban()
    {
        // The digits are still a long number, so they are covered, just not as an IBAN.
        var matches = Find("DE89 3704 0044 0532 0130 01");

        Assert.DoesNotContain(matches, m => m.Kind == PersonalInfoKind.Iban);
        Assert.Contains(matches, m => m.Kind == PersonalInfoKind.Number);
    }

    [Theory]
    [InlineData("key AKIAIOSFODNN7EXAMPLE here", "AKIAIOSFODNN7EXAMPLE")]
    [InlineData("ghp_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "ghp_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [InlineData("sk-ant-api03-abcdefghijklmnopqrstuvwx", "sk-ant-api03-abcdefghijklmnopqrstuvwx")]
    [InlineData("xoxb-1234567890-abcdefghij", "xoxb-1234567890-abcdefghij")]
    [InlineData("eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.dozjgNryP4J3jVmNHl0w5N_XgL0n3I9PlFUP0THsR8U",
        "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.dozjgNryP4J3jVmNHl0w5N_XgL0n3I9PlFUP0THsR8U")]
    [InlineData("Authorization: Bearer abcdefghijklmnopqrstuvwxyz123456", "Bearer abcdefghijklmnopqrstuvwxyz123456")]
    [InlineData("-----BEGIN RSA PRIVATE KEY-----", "-----BEGIN RSA PRIVATE KEY-----")]
    public void FindsAnAccessKeyOrToken(string line, string expected)
    {
        var match = Assert.Single(Find(line));

        Assert.Equal(PersonalInfoKind.Secret, match.Kind);
        Assert.Equal(expected, match.Text);
        Assert.Equal("Password or access key", match.Label);
    }

    [Theory]
    [InlineData("password: hunter2hunter2", "hunter2hunter2")]
    [InlineData("API_KEY=abcd1234efgh", "abcd1234efgh")]
    public void CoversOnlyTheValueAfterAPasswordOrKeyLabel(string line, string expected)
    {
        var match = Assert.Single(Find(line));

        Assert.Equal(PersonalInfoKind.Secret, match.Kind);
        Assert.Equal(expected, match.Text);
    }

    [Fact]
    public void DescribesTheNewKinds()
    {
        var matches = Find("SSN 123-45-6789", "IBAN DE89 3704 0044 0532 0130 00", "password: hunter2hunter2", "token=abcdef123456");

        Assert.Equal(
            "1 Social Security number, 1 bank account number, 2 passwords or access keys",
            PersonalInfo.Describe(matches));
    }
}
