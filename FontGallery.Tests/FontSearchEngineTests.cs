using FontGallery.Models;
using FontGallery.Services;
using Xunit;

namespace FontGallery.Tests;

public class FontSearchEngineTests
{
    private static List<FontEntry> SampleFonts() =>
    [
        new FontEntry
        {
            DisplayName = "Test Mono", FamilyName = "Test Mono", Format = "ttf",
            Categories = { "mono" }, Languages = { "en" }, TypographyFeatures = { "liga", "calt" },
        },
        new FontEntry
        {
            DisplayName = "Test Serif VF", FamilyName = "Test Serif", Format = "otf", IsVariable = true,
            Categories = { "serif" }, Languages = { "en", "zh-hant" }, SpecialCharacters = { "Color Emoji" },
            VariableAxes = { new VariableAxisInfo { Tag = "wght", MinValue = 100, DefaultValue = 400, MaxValue = 900 } },
        },
        new FontEntry
        {
            DisplayName = "Test Sans Italic", FamilyName = "Test Sans", Format = "ttc", IsItalic = true,
            Categories = { "sans", "italic" }, Languages = { "zh-hans" },
            SpecialCharacters = { "Emoji (Mono)", "Powerline" }, TypographyFeatures = { "ss01" },
        },
        new FontEntry
        {
            DisplayName = "Test Symbols", FamilyName = "Test Symbols", Format = "ttf", IsSymbolFont = true,
            Categories = { "symbol" },
        },
        new FontEntry
        {
            DisplayName = "Test Script", FamilyName = "Test Script", Format = "otf",
            Categories = { "script" },
            Metadata = { Designer = "Some Designer", Manufacturer = "Some Foundry", PostScriptName = "TestScript-Regular" },
        },
    ];

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Parse_EmptyQuery_IsEmpty(string? raw)
    {
        Assert.True(FontSearchEngine.Parse(raw!).IsEmpty);
    }

    [Fact]
    public void Parse_FreeText_SplitsTerms()
    {
        var q = FontSearchEngine.Parse("noto sans");
        Assert.Equal(2, q.FreeTextTerms.Count);
        Assert.Equal("noto", q.FreeTextTerms[0].Text);
        Assert.Equal("sans", q.FreeTextTerms[1].Text);
        Assert.Empty(q.Filters);
    }

    [Fact]
    public void Parse_QuotedPhrase_SingleTerm()
    {
        var q = FontSearchEngine.Parse("\"Segoe UI\"");
        var term = Assert.Single(q.FreeTextTerms);
        Assert.Equal("Segoe UI", term.Text);
        Assert.False(term.IsNegated);
    }

    [Fact]
    public void Parse_NegatedQuotedPhrase()
    {
        var q = FontSearchEngine.Parse("-\"Segoe UI\"");
        var term = Assert.Single(q.FreeTextTerms);
        Assert.Equal("Segoe UI", term.Text);
        Assert.True(term.IsNegated);
    }

    [Fact]
    public void Parse_EscapedQuoteInsideQuotes()
    {
        var q = FontSearchEngine.Parse("\"a\\\"b\"");
        var term = Assert.Single(q.FreeTextTerms);
        Assert.Equal("a\"b", term.Text);
    }

    [Fact]
    public void Parse_LoneDash_Ignored()
    {
        var q = FontSearchEngine.Parse("- mono");
        var term = Assert.Single(q.FreeTextTerms);
        Assert.Equal("mono", term.Text);
        Assert.False(term.IsNegated);
    }

    [Theory]
    [InlineData("language:tw", "lang", "zh-hant")]
    [InlineData("lang:tc", "lang", "zh-hant")]
    [InlineData("lang:hk", "lang", "zh-hant")]
    [InlineData("lang:sc", "lang", "zh-hans")]
    [InlineData("lang:cn", "lang", "zh-hans")]
    [InlineData("lang:jp", "lang", "ja")]
    [InlineData("lang:kr", "lang", "ko")]
    [InlineData("lang:english", "lang", "en")]
    [InlineData("lang:chinese", "lang", "zh")]
    [InlineData("lang:ru", "lang", "cyrillic")]
    [InlineData("type:monospace", "type", "mono")]
    [InlineData("type:sans-serif", "type", "sans")]
    [InlineData("type:oblique", "type", "italic")]
    [InlineData("type:cursive", "type", "script")]
    [InlineData("var:vf", "var", "true")]
    [InlineData("variable:static", "var", "false")]
    [InlineData("var:yes", "var", "true")]
    [InlineData("var:0", "var", "false")]
    [InlineData("fmt:.TTF", "format", "ttf")]
    [InlineData("format:OTC", "format", "otc")]
    [InlineData("feat:LIGA", "feature", "liga")]
    [InlineData("has:nerd-font", "special", "nerd")]
    [InlineData("special:math-symbols", "special", "math")]
    [InlineData("has:box-drawing", "special", "box")]
    [InlineData("special:coloremoji", "special", "color-emoji")]
    public void Parse_KeyAndValueAliases_Normalized(string raw, string key, string value)
    {
        var q = FontSearchEngine.Parse(raw);
        var clause = Assert.Single(q.Filters);
        Assert.Equal(key, clause.Key);
        Assert.Equal(value, Assert.Single(clause.Values));
        Assert.Equal(raw, clause.RawToken);
    }

    [Fact]
    public void Parse_MultiValue_OrSemanticsAndDedup()
    {
        var q = FontSearchEngine.Parse("lang:tc,tw,ja");
        var clause = Assert.Single(q.Filters);
        Assert.Equal(new[] { "zh-hant", "ja" }, clause.Values);
    }

    [Fact]
    public void Parse_CommaInsideQuotes_NotSplit()
    {
        var q = FontSearchEngine.Parse("special:\"color emoji\",nerd");
        var clause = Assert.Single(q.Filters);
        Assert.Equal(new[] { "color-emoji", "nerd" }, clause.Values);
    }

    [Fact]
    public void Parse_NegatedFilter()
    {
        var q = FontSearchEngine.Parse("-type:italic");
        var clause = Assert.Single(q.Filters);
        Assert.True(clause.IsNegated);
        Assert.Equal("-type:italic", clause.RawToken);
    }

    [Fact]
    public void Parse_UnknownKey_FallsBackToFreeText()
    {
        var q = FontSearchEngine.Parse("foo:bar");
        Assert.Empty(q.Filters);
        Assert.Equal("foo:bar", Assert.Single(q.FreeTextTerms).Text);
    }

    [Fact]
    public void Parse_ColonInsideQuotes_NotAFilter()
    {
        var q = FontSearchEngine.Parse("\"lang:zh\"");
        Assert.Empty(q.Filters);
        Assert.Equal("lang:zh", Assert.Single(q.FreeTextTerms).Text);
    }

    [Fact]
    public void Filter_EmptyQuery_ReturnsAll()
    {
        var fonts = SampleFonts();
        Assert.Equal(fonts.Count, FontSearchEngine.Filter(fonts, "").Count);
    }

    [Theory]
    [InlineData("type:mono", 1)]
    [InlineData("type:serif", 1)]
    [InlineData("type:sans", 1)]
    [InlineData("type:italic", 1)]
    [InlineData("type:symbol", 1)]
    [InlineData("type:script", 1)]
    [InlineData("type:mono,serif", 2)]
    [InlineData("-type:mono", 4)]
    [InlineData("lang:zh", 2)]
    [InlineData("lang:zh-hant", 1)]
    [InlineData("lang:tc", 1)]
    [InlineData("-lang:zh", 3)]
    [InlineData("lang:en,zh-hans", 3)]
    [InlineData("var:true", 1)]
    [InlineData("var:false", 4)]
    [InlineData("format:ttc", 1)]
    [InlineData("format:otf", 2)]
    [InlineData("feature:liga", 1)]
    [InlineData("feat:ss01", 1)]
    [InlineData("special:emoji", 2)]
    [InlineData("special:color-emoji", 1)]
    [InlineData("special:mono-emoji", 1)]
    [InlineData("has:powerline", 1)]
    [InlineData("mono", 1)]
    [InlineData("Some Designer", 1)]
    [InlineData("Some Foundry", 1)]
    [InlineData("TestScript-Regular", 1)]
    [InlineData("-mono", 4)]
    [InlineData("type:mono lang:en", 1)]
    [InlineData("type:mono lang:zh", 0)]
    public void Filter_QueryCombinations(string query, int expected)
    {
        Assert.Equal(expected, FontSearchEngine.Filter(SampleFonts(), query).Count);
    }

    [Fact]
    public void Matches_NullEntry_False()
    {
        Assert.False(FontSearchEngine.Matches(null, FontSearchEngine.Parse("mono")));
    }

    [Fact]
    public void GetFilterDefinitions_SevenKeysInOrder()
    {
        var defs = FontSearchEngine.GetFilterDefinitions();
        Assert.Equal(new[] { "type", "lang", "var", "format", "feature", "special", "scope" }, defs.Select(d => d.Key));
        Assert.All(defs, d => Assert.NotEmpty(d.Examples));
        Assert.Contains("language", defs.First(d => d.Key == "lang").Aliases);
        Assert.Contains("has", defs.First(d => d.Key == "special").Aliases);
        Assert.Contains("source", defs.First(d => d.Key == "scope").Aliases);
    }

    [Fact]
    public void GetSuggestions_EmptyText_AllKeys()
    {
        var suggestions = FontSearchEngine.GetSuggestions("", 0);
        Assert.Equal(7, suggestions.Count);
        Assert.All(suggestions, s =>
        {
            Assert.EndsWith(":", s.InsertText);
            Assert.True(s.KeepPopupOpen);
            Assert.Equal(0, s.ReplaceStart);
            Assert.Equal(0, s.ReplaceLength);
        });
    }

    [Fact]
    public void GetSuggestions_PartialKey_PrefixMatch()
    {
        var suggestions = FontSearchEngine.GetSuggestions("la", 2);
        Assert.Contains(suggestions, s => s.DisplayText == "lang:");
    }

    [Fact]
    public void GetSuggestions_AliasPrefix_MatchesKey()
    {
        var suggestions = FontSearchEngine.GetSuggestions("vari", 4);
        var s = Assert.Single(suggestions, x => x.DisplayText == "var:");
        Assert.Contains("alias: variable", s.Hint);
    }

    [Fact]
    public void GetSuggestions_ValueCompletion_AppendsSpace()
    {
        var suggestions = FontSearchEngine.GetSuggestions("lang:", 5);
        Assert.Equal(9, suggestions.Count);
        Assert.All(suggestions, s => Assert.EndsWith(" ", s.InsertText));
        Assert.All(suggestions, s => Assert.Equal(5, s.ReplaceStart));
    }

    [Fact]
    public void GetSuggestions_ValuePrefix_Filters()
    {
        var suggestions = FontSearchEngine.GetSuggestions("lang:zh-", 8);
        Assert.Equal(new[] { "zh-hant", "zh-hans" }, suggestions.Select(s => s.DisplayText));
    }

    [Fact]
    public void GetSuggestions_MultiValue_ExcludesSelectedAndReplacesSegment()
    {
        var suggestions = FontSearchEngine.GetSuggestions("lang:tc,", 8);
        Assert.DoesNotContain(suggestions, s => s.DisplayText == "zh-hant");
        Assert.All(suggestions, s =>
        {
            Assert.Equal(8, s.ReplaceStart);
            Assert.Equal(0, s.ReplaceLength);
        });
    }

    [Fact]
    public void GetSuggestions_NegatedToken_ReplaceStartAfterDash()
    {
        // Key completion replaces the body after the leading '-'.
        var keySuggestions = FontSearchEngine.GetSuggestions("-la", 3);
        Assert.All(keySuggestions, s =>
        {
            Assert.Equal(1, s.ReplaceStart);
            Assert.Equal(2, s.ReplaceLength);
        });

        // Value completion replaces the value segment, which starts after "key:".
        var valueSuggestions = FontSearchEngine.GetSuggestions("-lang:", 6);
        Assert.All(valueSuggestions, s => Assert.Equal(6, s.ReplaceStart));
    }

    [Fact]
    public void GetSuggestions_FamilyNames_QuotedWhenSpaced()
    {
        var fonts = SampleFonts();
        var suggestions = FontSearchEngine.GetSuggestions("test se", 7, fonts);
        var family = Assert.Single(suggestions, s => s.Hint == "Font family");
        Assert.Equal("\"Test Serif\" ", family.InsertText);
    }

    [Fact]
    public void GetSuggestions_FeatureValues_IncludeFontSpecificTags()
    {
        var suggestions = FontSearchEngine.GetSuggestions("feature:ss", 10, SampleFonts());
        Assert.Contains(suggestions, s => s.DisplayText == "ss01");
    }

    [Fact]
    public void GetSuggestions_UnknownKeyAfterColon_Empty()
    {
        Assert.Empty(FontSearchEngine.GetSuggestions("foo:b", 5));
    }

    [Theory]
    [InlineData("language", "lang")]
    [InlineData("FEAT", "feature")]
    [InlineData("has", "special")]
    [InlineData("nope", null)]
    public void NormalizeKey_Cases(string raw, string? expected)
    {
        Assert.Equal(expected, FontSearchEngine.NormalizeKey(raw));
    }
}