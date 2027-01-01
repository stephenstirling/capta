using System.Text.RegularExpressions;

namespace Capta.Tests;

/// <summary>What people see in Capta is in American English. Names in the code aren't checked.</summary>
public partial class AmericanSpellingTests
{
    [GeneratedRegex(@"\b(\w*colour\w*|gr[e]y(s|ed)?|licen[c]e[sd]?|centre[sd]?|cancelled|cancelling|favourites?|behaviours?|(un)?recogni[s](e|ed|es|ing)|(mini|maxi|opti|custo)mis(e|ed|es|ing)|organis(e|ed|es|ing)|synchronis(e|ed|es|ing)|dialogues?)\b", RegexOptions.IgnoreCase)]
    private static partial Regex British();

    /// <summary>The XAML attributes that hold words people read (or hear from a screen reader).</summary>
    [GeneratedRegex(@"[\s.](Text|Title|Content|OnContent|OffContent|Header|PlaceholderText|ToolTipService\.ToolTip|AutomationProperties\.(Name|HelpText))=""([^""]*)""")]
    private static partial Regex XamlWords();

    [GeneratedRegex(@"""((?:[^""\\]|\\.)*)""")]
    private static partial Regex Literal();

    [Fact]
    public void WindowsAndMenusUseAmericanSpelling()
    {
        var words = RepoFiles.AppSources(".xaml").SelectMany(f => XamlWords().Matches(f.Text).Select(m => (f.Path, Words: m.Groups[3].Value))).ToList();
        Assert.True(words.Count > 100, "The XAML should have been found.");
        Assert.Contains(words, w => w.Words == "Color &amp; HDR");
        Assert.DoesNotContain(words, w => British().IsMatch(w.Words));
    }

    [Fact]
    public void MessagesUseAmericanSpelling()
    {
        var messages = (from file in RepoFiles.AppSources(".cs")
                        from line in file.Text.Split('\n')
                        where !line.TrimStart().StartsWith("//", StringComparison.Ordinal)
                        from Match literal in Literal().Matches(line)
                        // A single name ("ColourSpaceText") is code, and so is what's inside {braces}.
                        select (file.Path, Words: Regex.Replace(literal.Groups[1].Value, @"\{[^{}]*\}", ""))).Where(m => m.Words.Contains(' ')).ToList();
        Assert.True(messages.Count > 100, "The messages should have been found.");
        Assert.DoesNotContain(messages, m => British().IsMatch(m.Words));
    }
}
