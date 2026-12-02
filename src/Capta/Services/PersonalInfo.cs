using System.Text;
using System.Text.RegularExpressions;
using Windows.Graphics;

namespace Capta.Services;

public enum PersonalInfoKind
{
    Email,
    Phone,
    Number,
    Ssn,
    Iban,
    Secret,
}

/// <summary>One word of recognised text, in image pixels.</summary>
public readonly record struct RecognizedWord(string Text, double X, double Y, double Width, double Height);

/// <summary>One line of recognised text.</summary>
public sealed record RecognizedLine(IReadOnlyList<RecognizedWord> Words);

/// <param name="Text">What was found, as recognised.</param>
/// <param name="Bounds">The words it covers, in image pixels (a little larger than the text).</param>
public sealed record PersonalInfoMatch(PersonalInfoKind Kind, string Text, RectInt32 Bounds)
{
    public string Label => Kind switch
    {
        PersonalInfoKind.Email => "Email address",
        PersonalInfoKind.Phone => "Phone number",
        PersonalInfoKind.Ssn => "Social Security number",
        PersonalInfoKind.Iban => "Bank account number (IBAN)",
        PersonalInfoKind.Secret => "Password or access key",
        _ => "Long number",
    };
}

/// <summary>
/// Finds email addresses, phone numbers, long digit runs (13 or more digits: card, account and ID numbers),
/// US Social Security numbers, IBANs (checked, so ordinary text isn't taken for one), and passwords and
/// access keys (well-known token formats, and values after "password:" or "token=") in recognised text, so
/// they can be covered before a capture leaves Capta. It only looks at the text OCR found, so it can miss
/// what OCR misreads, and it will cover some things that aren't personal (any number shaped like an SSN, for
/// one): that's why the card offers Review and Undo. Street addresses are not covered: they have no reliable
/// shape to find.
/// </summary>
public static partial class PersonalInfo
{
    /// <summary>Space around the words, so the fill covers the glyphs' edges.</summary>
    private const int Padding = 3;

    private const int MinPhoneDigits = 10;
    private const int MaxPhoneDigits = 15;

    [GeneratedRegex(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9\-]+(?:\.[A-Za-z0-9\-]+)*\.[A-Za-z]{2,}")]
    private static partial Regex EmailPattern();

    // 13 or more digits, which may be grouped with single spaces or hyphens (4111 1111 1111 1111): card-like
    // numbers. A bare run of 10 to 12 digits is read as a phone number instead.
    [GeneratedRegex(@"(?<!\d)\d(?:[ \-]?\d){12,}(?!\d)")]
    private static partial Regex LongNumberPattern();

    // 555-123-4567, (555) 123-4567, +1 555 123 4567, +44 20 7946 0958. The digit count and a few
    // look-alikes (IP addresses, dates) are checked afterwards.
    [GeneratedRegex(@"(?<![\w.\-])(?:\+?\d{1,3}[\s.\-]?)?(?:\(\d{2,4}\)|\d{2,4})[\s.\-]?\d{3,4}[\s.\-]?\d{3,4}(?!\w)")]
    private static partial Regex PhonePattern();

    // 123-45-6789 or 123 45 6789 (the same separator twice), leaving out the area, group and serial numbers
    // the SSA never issues (000, 666, 900-999; group 00; serial 0000). Not a bare run of nine digits: too
    // many other things look like that.
    [GeneratedRegex(@"(?<![\d\-])(?!000|666|9\d\d)\d{3}([\- ])(?!00)\d{2}\1(?!0000)\d{4}(?![\d\-])")]
    private static partial Regex SsnPattern();

    // Two letters, two check digits, then groups of four (DE89 3704 0044 0532 0130 00, or run together).
    // The check digits are verified afterwards.
    [GeneratedRegex(@"(?<![A-Za-z0-9])[A-Z]{2}\d{2}(?: ?[A-Z0-9]{4}){2,7}(?: ?[A-Z0-9]{1,3})?(?![A-Za-z0-9])")]
    private static partial Regex IbanPattern();

    // Tokens that identify themselves: AWS, GitHub, Slack, Stripe, Google, OpenAI and Anthropic keys, JWTs,
    // a private key header, and bearer tokens.
    [GeneratedRegex(@"\b(?:AKIA|ASIA)[0-9A-Z]{16}\b|\bgh[pousr]_[A-Za-z0-9]{36,255}\b|\bgithub_pat_[A-Za-z0-9_]{22,255}\b|\bxox[baprs]-[A-Za-z0-9\-]{10,}|\b[sr]k_(?:live|test)_[A-Za-z0-9]{16,}\b|\bAIza[0-9A-Za-z_\-]{35}\b|\bsk-(?:ant-|proj-)?[A-Za-z0-9_\-]{20,}|\beyJ[A-Za-z0-9_\-]{8,}\.[A-Za-z0-9_\-]{8,}\.[A-Za-z0-9_\-]{8,}\b|-----BEGIN [A-Z ]*PRIVATE KEY-----|\bBearer\s+[A-Za-z0-9._~+/=\-]{20,}")]
    private static partial Regex SecretPattern();

    // password: hunter2hunter2, API_KEY=..., token = ...: only the value is covered.
    [GeneratedRegex(@"(?i)\b(?:password|passwd|pwd|secret|api[_\- ]?key|access[_\- ]?key|auth[_\- ]?token|token)\b\s*[:=]\s*(?<value>\S{6,})")]
    private static partial Regex KeyedSecretPattern();

    [GeneratedRegex(@"^\d{1,3}(?:\.\d{1,3}){3}$")]
    private static partial Regex Ipv4Pattern();

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}")]
    private static partial Regex IsoDatePattern();

    /// <summary>The personal info in the lines, in reading order.</summary>
    public static IReadOnlyList<PersonalInfoMatch> Find(IEnumerable<RecognizedLine> lines)
    {
        var found = new List<PersonalInfoMatch>();
        foreach (var line in lines)
            FindInLine(line, found);
        return found;
    }

    private static void FindInLine(RecognizedLine line, List<PersonalInfoMatch> found)
    {
        // The line as one string, with where each word sits in it.
        var text = new StringBuilder();
        var digits = new StringBuilder(); // the same text, with zeros in number-like words read as 0
        var words = new List<(RecognizedWord Word, int Start, int End)>();
        string? previous = null;
        foreach (var word in line.Words)
        {
            if (string.IsNullOrWhiteSpace(word.Text)) continue;
            var value = word.Text.Trim();
            if (text.Length > 0 && !ContinuesEmail(previous!, value))
            {
                text.Append(' ');
                digits.Append(' ');
            }
            var start = text.Length;
            text.Append(value);
            digits.Append(LooksNumeric(value) ? ReadZeros(value) : value);
            words.Add((word, start, text.Length));
            previous = value;
        }
        if (words.Count == 0) return;
        var s = text.ToString();
        var n = digits.ToString(); // same length as s, so match positions are shared

        var taken = FindSpans(s, n);
        s = n; // report numbers as digits

        foreach (var (start, end, kind) in taken.OrderBy(t => t.Start))
        {
            var covered = words.Where(w => w.Start < end && w.End > start).Select(w => w.Word).ToList();
            if (covered.Count == 0) continue;
            found.Add(new PersonalInfoMatch(kind, s[start..end].Trim(), Union(covered)));
        }
    }

    /// <summary>
    /// Where personal info sits in a line: <paramref name="s"/> is the text, <paramref name="n"/> the same text
    /// with digits read for look-alikes (same length, so positions are shared).
    /// </summary>
    private static List<(int Start, int End, PersonalInfoKind Kind)> FindSpans(string s, string n)
    {
        // Earlier kinds win where matches overlap: a card number is also phone-shaped.
        var taken = new List<(int Start, int End, PersonalInfoKind Kind)>();
        void Take(PersonalInfoKind kind, IEnumerable<Match> matches, Func<string, bool>? accept = null, string? group = null)
        {
            foreach (var m in matches)
            {
                System.Text.RegularExpressions.Capture span = group is null ? m : m.Groups[group];
                var value = span.Value.Trim();
                if (accept is not null && !accept(value)) continue;
                var (start, end) = (span.Index, span.Index + span.Length);
                if (taken.Any(t => start < t.End && end > t.Start)) continue;
                taken.Add((start, end, kind));
            }
        }
        Take(PersonalInfoKind.Email, EmailPattern().Matches(s));
        Take(PersonalInfoKind.Secret, SecretPattern().Matches(s));
        Take(PersonalInfoKind.Secret, KeyedSecretPattern().Matches(s), group: "value");
        Take(PersonalInfoKind.Iban, IbanPattern().Matches(s), IsValidIban);
        Take(PersonalInfoKind.Ssn, SsnPattern().Matches(n));
        Take(PersonalInfoKind.Number, LongNumberPattern().Matches(n));
        Take(PersonalInfoKind.Phone, PhonePattern().Matches(n), IsPhone);
        return taken;
    }

    /// <summary>The text a title or label is replaced by where personal info is removed from it.</summary>
    public const string ScrubbedText = "[redacted]";

    /// <summary>
    /// Plain text with its emails, phone numbers and long digit runs replaced by <see cref="ScrubbedText"/>. For
    /// text that travels with a capture, such as the window title saved in a file's metadata, where the redaction
    /// of the image itself doesn't reach. Uses the same rules as <see cref="Find"/>.
    /// </summary>
    public static string? Scrub(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return text;
        var spans = FindSpans(text, text);
        if (spans.Count == 0) return text;

        var result = new StringBuilder(text.Length);
        var position = 0;
        foreach (var (start, end, _) in spans.OrderBy(t => t.Start))
        {
            result.Append(text, position, start - position).Append(ScrubbedText);
            position = end;
        }
        return result.Append(text, position, text.Length - position).ToString();
    }

    /// <summary>
    /// OCR sometimes splits an email address at a dot or the @ ("jane.doe@example." "com"): such words are
    /// joined without the space.
    /// </summary>
    private static bool ContinuesEmail(string previous, string next) =>
        (previous.Contains('@') || next.Contains('@'))
        && (previous.EndsWith('.') || previous.EndsWith('@') || next.StartsWith('.') || next.StartsWith('@'));

    /// <summary>
    /// Code and monospace fonts draw zero with a slash or dot, which OCR reads as Ø, ø, O or o. In a word
    /// that's mostly digits, those are read as 0.
    /// </summary>
    private static bool LooksNumeric(string word)
    {
        int digits = 0, zeros = 0, other = 0;
        foreach (var c in word)
        {
            if (char.IsDigit(c)) digits++;
            else if (IsZeroLookalike(c)) zeros++;
            else if (c is not ('-' or '.' or ',' or '(' or ')' or '+' or ':')) other++;
        }
        return digits >= 2 && zeros > 0 && other == 0;
    }

    private static bool IsZeroLookalike(char c) => c is 'Ø' or 'ø' or 'O' or 'o';

    private static string ReadZeros(string word) =>
        string.Create(word.Length, word, (span, w) =>
        {
            for (var i = 0; i < w.Length; i++) span[i] = IsZeroLookalike(w[i]) ? '0' : w[i];
        });

    private static bool IsPhone(string value)
    {
        var digits = value.Count(char.IsDigit);
        return digits is >= MinPhoneDigits and <= MaxPhoneDigits
            && !Ipv4Pattern().IsMatch(value)
            && !IsoDatePattern().IsMatch(value);
    }

    /// <summary>The IBAN check: 15 to 34 characters, and the digits (letters as 10 to 35) leave 1 when divided by 97.</summary>
    private static bool IsValidIban(string value)
    {
        var iban = value.Replace(" ", "");
        if (iban.Length is < 15 or > 34) return false;
        var rearranged = iban[4..] + iban[..4];
        var remainder = 0;
        foreach (var c in rearranged)
        {
            int digit = c switch
            {
                >= '0' and <= '9' => c - '0',
                >= 'A' and <= 'Z' => c - 'A' + 10,
                _ => -1,
            };
            if (digit < 0) return false;
            remainder = digit < 10 ? (remainder * 10 + digit) % 97 : (remainder * 100 + digit) % 97;
        }
        return remainder == 1;
    }

    private static RectInt32 Union(List<RecognizedWord> words)
    {
        var x0 = words.Min(w => w.X);
        var y0 = words.Min(w => w.Y);
        var x1 = words.Max(w => w.X + w.Width);
        var y1 = words.Max(w => w.Y + w.Height);
        var left = (int)Math.Floor(x0) - Padding;
        var top = (int)Math.Floor(y0) - Padding;
        var right = (int)Math.Ceiling(x1) + Padding;
        var bottom = (int)Math.Ceiling(y1) + Padding;
        return new RectInt32(left, top, right - left, bottom - top);
    }

    /// <summary>"1 email address", "2 phone numbers, 1 long number".</summary>
    public static string Describe(IReadOnlyList<PersonalInfoMatch> matches)
    {
        var parts = new List<string>();
        foreach (var kind in Enum.GetValues<PersonalInfoKind>())
        {
            var n = matches.Count(m => m.Kind == kind);
            if (n == 0) continue;
            parts.Add(kind switch
            {
                PersonalInfoKind.Email => n == 1 ? "1 email address" : $"{n} email addresses",
                PersonalInfoKind.Phone => n == 1 ? "1 phone number" : $"{n} phone numbers",
                PersonalInfoKind.Ssn => n == 1 ? "1 Social Security number" : $"{n} Social Security numbers",
                PersonalInfoKind.Iban => n == 1 ? "1 bank account number" : $"{n} bank account numbers",
                PersonalInfoKind.Secret => n == 1 ? "1 password or access key" : $"{n} passwords or access keys",
                _ => n == 1 ? "1 long number" : $"{n} long numbers",
            });
        }
        return string.Join(", ", parts);
    }
}
