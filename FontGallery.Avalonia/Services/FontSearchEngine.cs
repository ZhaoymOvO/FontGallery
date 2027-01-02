using System.Text;
using FontGallery.Models;

namespace FontGallery.Services;

/// <summary>
/// Parses structured search queries and filters FontEntry collections.
/// Supports free-text search, quoted phrases, negation (-key:value / -term),
/// comma-separated OR multi-values (key:v1,v2), and key/value alias normalization.
/// </summary>
public static class FontSearchEngine
{
    private static readonly Dictionary<string, string> KeyAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["type"] = "type",
        ["lang"] = "lang",
        ["language"] = "lang",
        ["var"] = "var",
        ["variable"] = "var",
        ["format"] = "format",
        ["fmt"] = "format",
        ["feature"] = "feature",
        ["feat"] = "feature",
        ["special"] = "special",
        ["has"] = "special",
        ["scope"] = "scope",
        ["source"] = "scope",
    };

    private static readonly Dictionary<string, string> ScopeValueAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["system"] = "system",
        ["sys"] = "system",
        ["global"] = "system",
        ["user"] = "user",
        ["local"] = "user",
    };

    private static readonly Dictionary<string, string> TypeValueAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["monospace"] = "mono",
        ["fixed"] = "mono",
        ["sans-serif"] = "sans",
        ["sansserif"] = "sans",
        ["handwriting"] = "script",
        ["cursive"] = "script",
        ["oblique"] = "italic",
    };

    private static readonly Dictionary<string, string> LangValueAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["tc"] = "zh-hant",
        ["tw"] = "zh-hant",
        ["hk"] = "zh-hant",
        ["hant"] = "zh-hant",
        ["sc"] = "zh-hans",
        ["cn"] = "zh-hans",
        ["hans"] = "zh-hans",
        ["jp"] = "ja",
        ["japanese"] = "ja",
        ["kr"] = "ko",
        ["korean"] = "ko",
        ["english"] = "en",
        ["chinese"] = "zh",
        ["ru"] = "cyrillic",
        ["el"] = "greek",
        ["ar"] = "arabic",
    };

    private static readonly Dictionary<string, string> VarValueAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["true"] = "true",
        ["yes"] = "true",
        ["1"] = "true",
        ["vf"] = "true",
        ["false"] = "false",
        ["no"] = "false",
        ["0"] = "false",
        ["static"] = "false",
    };

    private static readonly Dictionary<string, string> SpecialValueAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        ["emoji"] = "emoji",
        ["color-emoji"] = "color-emoji",
        ["coloremoji"] = "color-emoji",
        ["color emoji"] = "color-emoji",
        ["mono-emoji"] = "mono-emoji",
        ["monoemoji"] = "mono-emoji",
        ["emoji (mono)"] = "mono-emoji",
        ["nerd"] = "nerd",
        ["nerdfont"] = "nerd",
        ["nerd-font"] = "nerd",
        ["nerd font"] = "nerd",
        ["powerline"] = "powerline",
        ["math"] = "math",
        ["math-symbols"] = "math",
        ["math symbols"] = "math",
        ["box"] = "box",
        ["box-drawing"] = "box",
        ["box drawing"] = "box",
    };

    private static readonly IReadOnlyList<SearchFilterDefinition> FilterDefinitionsCache = BuildFilterDefinitions();

    /// <summary>
    /// Returns the authoritative list of supported filter keys, aliases, values, and examples
    /// for dynamic rendering in the search help window.
    /// </summary>
    public static IReadOnlyList<SearchFilterDefinition> GetFilterDefinitions() => FilterDefinitionsCache;

    private static readonly Dictionary<string, string> FriendlyValueHints = new(StringComparer.OrdinalIgnoreCase)
    {
        ["mono"] = "Monospace",
        ["serif"] = "Serif",
        ["sans"] = "Sans-Serif",
        ["script"] = "Script / Handwriting",
        ["display"] = "Display / Decorative",
        ["symbol"] = "Symbol / Icon",
        ["italic"] = "Italic / Oblique",
        ["zh"] = "Chinese (all)",
        ["zh-hant"] = "Chinese (Traditional)",
        ["zh-hans"] = "Chinese (Simplified)",
        ["ja"] = "Japanese",
        ["ko"] = "Korean",
        ["en"] = "English / Latin",
        ["cyrillic"] = "Cyrillic",
        ["greek"] = "Greek",
        ["arabic"] = "Arabic",
        ["true"] = "Variable Font (fvar)",
        ["false"] = "Static Font",
        ["ttf"] = "TrueType",
        ["otf"] = "OpenType (CFF)",
        ["ttc"] = "TrueType Collection",
        ["otc"] = "OpenType Collection",
        ["emoji"] = "Any Emoji",
        ["color-emoji"] = "Color Emoji (COLR/CBDT/SVG)",
        ["mono-emoji"] = "Monochrome Emoji",
        ["nerd"] = "Nerd Font glyphs",
        ["powerline"] = "Powerline glyphs",
        ["math"] = "Math Symbols",
        ["box"] = "Box Drawing",
        ["system"] = "System-wide installed fonts",
        ["user"] = "Per-user installed fonts",
    };

    /// <summary>
    /// Computes context-aware autocomplete suggestions at the given caret position.
    /// Supports filter keys, filter values (including comma-separated multi-values),
    /// leading negation prefixes, and installed font family names.
    /// </summary>
    public static List<SearchSuggestion> GetSuggestions(
        string rawText,
        int caretIndex,
        IEnumerable<FontEntry>? fonts = null)
    {
        var text = rawText ?? string.Empty;
        var caret = Math.Max(0, Math.Min(caretIndex, text.Length));

        FindTokenBoundsAtCaret(text, caret, out var tokenStart, out var tokenEnd);

        var isNegated = tokenStart < tokenEnd && text[tokenStart] == '-';
        var bodyStart = isNegated ? tokenStart + 1 : tokenStart;
        var bodyLength = Math.Max(0, tokenEnd - bodyStart);
        var body = text.Substring(bodyStart, bodyLength);
        var caretInBody = Math.Max(0, Math.Min(caret - bodyStart, body.Length));

        // Case 1: Empty token (e.g., Ctrl+Space or after whitespace)
        if (body.Length == 0)
        {
            return BuildAllFilterKeySuggestions(bodyStart, 0);
        }

        // Case 2: Completing a filter value (token contains unquoted ':')
        var colonIndex = FindUnquotedChar(body, ':');
        if (colonIndex > 0 && caretInBody > colonIndex)
        {
            var rawKey = body.Substring(0, colonIndex);
            var canonicalKey = NormalizeKey(rawKey);
            if (canonicalKey is null)
            {
                return new List<SearchSuggestion>();
            }

            return BuildValueSuggestions(body, bodyStart, colonIndex, caretInBody, canonicalKey, fonts);
        }

        // Case 3: Completing a filter key or font family name
        var partialBody = Unquote(body.Substring(0, caretInBody));
        return BuildKeyAndFamilySuggestions(partialBody, bodyStart, bodyLength, fonts);
    }

    private static void FindTokenBoundsAtCaret(string text, int caret, out int tokenStart, out int tokenEnd)
    {
        if (text.Length == 0)
        {
            tokenStart = 0;
            tokenEnd = 0;
            return;
        }

        // If caret is surrounded by whitespace, treat as an empty token at caret
        var prevIsSpace = caret == 0 || char.IsWhiteSpace(text[caret - 1]);
        var nextIsSpace = caret >= text.Length || char.IsWhiteSpace(text[caret]);
        if (prevIsSpace && nextIsSpace)
        {
            tokenStart = caret;
            tokenEnd = caret;
            return;
        }

        var idx = 0;
        while (idx < text.Length)
        {
            while (idx < text.Length && char.IsWhiteSpace(text[idx]))
            {
                idx++;
            }
            if (idx >= text.Length)
            {
                break;
            }

            var startIdx = idx;
            var inQuotes = false;
            while (idx < text.Length)
            {
                var ch = text[idx];
                if (ch == '"')
                {
                    inQuotes = !inQuotes;
                    idx++;
                }
                else if (ch == '\\' && inQuotes && idx + 1 < text.Length && (text[idx + 1] == '"' || text[idx + 1] == '\\'))
                {
                    idx += 2;
                }
                else if (char.IsWhiteSpace(ch) && !inQuotes)
                {
                    break;
                }
                else
                {
                    idx++;
                }
            }

            var endIdx = idx;
            if (caret >= startIdx && caret <= endIdx)
            {
                tokenStart = startIdx;
                tokenEnd = endIdx;
                return;
            }
        }

        tokenStart = caret;
        tokenEnd = caret;
    }

    private static List<SearchSuggestion> BuildAllFilterKeySuggestions(int replaceStart, int replaceLength)
    {
        var list = new List<SearchSuggestion>();
        foreach (var def in FilterDefinitionsCache)
        {
            list.Add(new SearchSuggestion(
                displayText: def.Key + ":",
                insertText: def.Key + ":",
                hint: def.Description,
                replaceStart: replaceStart,
                replaceLength: replaceLength,
                keepPopupOpen: true));
        }
        return list;
    }

    private static List<SearchSuggestion> BuildValueSuggestions(
        string body,
        int bodyStart,
        int colonIndex,
        int caretInBody,
        string canonicalKey,
        IEnumerable<FontEntry>? fonts)
    {
        var def = FilterDefinitionsCache.FirstOrDefault(d => string.Equals(d.Key, canonicalKey, StringComparison.OrdinalIgnoreCase));
        if (def is null)
        {
            return new List<SearchSuggestion>();
        }

        var valuePartStart = colonIndex + 1;
        var valuePart = body.Substring(valuePartStart);
        var caretInValuePart = Math.Max(0, caretInBody - valuePartStart);

        // Locate active comma-separated segment around caret
        var lastCommaBeforeCaret = valuePart.LastIndexOf(',', Math.Max(0, Math.Min(caretInValuePart - 1, valuePart.Length - 1)));
        if (caretInValuePart == 0)
        {
            lastCommaBeforeCaret = -1;
        }

        var segmentStartInValue = lastCommaBeforeCaret >= 0 ? lastCommaBeforeCaret + 1 : 0;
        var nextCommaAfterCaret = valuePart.IndexOf(',', caretInValuePart);
        var segmentEndInValue = nextCommaAfterCaret >= 0 ? nextCommaAfterCaret : valuePart.Length;

        var replaceStart = bodyStart + valuePartStart + segmentStartInValue;
        var replaceLength = Math.Max(0, segmentEndInValue - segmentStartInValue);
        var partialVal = Unquote(valuePart.Substring(segmentStartInValue, Math.Max(0, caretInValuePart - segmentStartInValue)));

        // Collect already-selected values in other comma segments to avoid duplicate suggestions
        var existingValues = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (lastCommaBeforeCaret >= 0)
        {
            var priorText = valuePart.Substring(0, lastCommaBeforeCaret);
            foreach (var rawItem in SplitUnquotedCommas(priorText))
            {
                var normalized = NormalizeValue(canonicalKey, Unquote(rawItem));
                if (!string.IsNullOrEmpty(normalized))
                {
                    existingValues.Add(normalized);
                }
            }
        }

        var candidates = new List<KeyValuePair<string, string>>();
        var seenCandidates = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var val in def.Values)
        {
            if (seenCandidates.Add(val))
            {
                candidates.Add(new KeyValuePair<string, string>(val, GetValueHint(canonicalKey, val)));
            }
        }

        if (string.Equals(canonicalKey, "feature", StringComparison.OrdinalIgnoreCase) && fonts is not null)
        {
            var extraTags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in fonts)
            {
                if (entry?.TypographyFeatures is null)
                {
                    continue;
                }
                foreach (var tag in entry.TypographyFeatures)
                {
                    if (!string.IsNullOrWhiteSpace(tag) && !seenCandidates.Contains(tag))
                    {
                        extraTags.Add(tag);
                    }
                }
            }
            foreach (var tag in extraTags.OrderBy(t => t, StringComparer.OrdinalIgnoreCase))
            {
                if (seenCandidates.Add(tag))
                {
                    candidates.Add(new KeyValuePair<string, string>(tag, GetValueHint(canonicalKey, tag)));
                }
            }
        }

        var prefixMatches = new List<SearchSuggestion>();
        var substringMatches = new List<SearchSuggestion>();
        var appendTrailingSpace = nextCommaAfterCaret < 0;

        foreach (var candidate in candidates)
        {
            var val = candidate.Key;
            if (existingValues.Contains(val))
            {
                continue;
            }

            string? matchedAlias = null;
            var isPrefix = string.IsNullOrEmpty(partialVal) || val.StartsWith(partialVal, StringComparison.OrdinalIgnoreCase);
            var isSubstring = !isPrefix && val.IndexOf(partialVal, StringComparison.OrdinalIgnoreCase) >= 0;

            if (!isPrefix && !isSubstring)
            {
                foreach (var kvp in def.ValueAliases)
                {
                    if (string.Equals(kvp.Value, val, StringComparison.OrdinalIgnoreCase))
                    {
                        if (kvp.Key.StartsWith(partialVal, StringComparison.OrdinalIgnoreCase))
                        {
                            isPrefix = true;
                            matchedAlias = kvp.Key;
                            break;
                        }
                        else if (kvp.Key.IndexOf(partialVal, StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            isSubstring = true;
                            matchedAlias = kvp.Key;
                        }
                    }
                }
            }

            if (isPrefix || isSubstring)
            {
                var hint = candidate.Value;
                if (!string.IsNullOrEmpty(matchedAlias))
                {
                    hint = string.IsNullOrEmpty(hint) ? $"alias: {matchedAlias}" : $"{hint} (alias: {matchedAlias})";
                }
                var insertText = appendTrailingSpace ? val + " " : val;
                var suggestion = new SearchSuggestion(val, insertText, hint, replaceStart, replaceLength, keepPopupOpen: false);
                if (isPrefix)
                {
                    prefixMatches.Add(suggestion);
                }
                else
                {
                    substringMatches.Add(suggestion);
                }
            }
        }

        prefixMatches.AddRange(substringMatches);
        return prefixMatches;
    }

    private static List<SearchSuggestion> BuildKeyAndFamilySuggestions(
        string partialBody,
        int bodyStart,
        int bodyLength,
        IEnumerable<FontEntry>? fonts)
    {
        var results = new List<SearchSuggestion>();
        var keySubstringMatches = new List<SearchSuggestion>();

        foreach (var def in FilterDefinitionsCache)
        {
            var isPrefix = def.Key.StartsWith(partialBody, StringComparison.OrdinalIgnoreCase);
            var isSubstring = !isPrefix && def.Key.IndexOf(partialBody, StringComparison.OrdinalIgnoreCase) >= 0;
            string? matchedAlias = null;

            if (!isPrefix && !isSubstring)
            {
                foreach (var aliasName in def.Aliases)
                {
                    if (aliasName.StartsWith(partialBody, StringComparison.OrdinalIgnoreCase))
                    {
                        isPrefix = true;
                        matchedAlias = aliasName;
                        break;
                    }
                    else if (aliasName.IndexOf(partialBody, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        isSubstring = true;
                        matchedAlias = aliasName;
                    }
                }
            }

            if (isPrefix || isSubstring)
            {
                var hint = !string.IsNullOrEmpty(matchedAlias)
                    ? $"{def.Description} (alias: {matchedAlias}:)"
                    : def.Description;
                var suggestion = new SearchSuggestion(def.Key + ":", def.Key + ":", hint, bodyStart, bodyLength, keepPopupOpen: true);
                if (isPrefix)
                {
                    results.Add(suggestion);
                }
                else
                {
                    keySubstringMatches.Add(suggestion);
                }
            }
        }

        results.AddRange(keySubstringMatches);

        // Suggest matching font family names when user typed at least 2 characters
        if (partialBody.Length >= 2 && fonts is not null)
        {
            var seenFamilies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var familyPrefix = new List<string>();
            var familySub = new List<string>();

            foreach (var entry in fonts)
            {
                if (entry is null || string.IsNullOrWhiteSpace(entry.FamilyName))
                {
                    continue;
                }
                if (!seenFamilies.Add(entry.FamilyName))
                {
                    continue;
                }

                if (entry.FamilyName.StartsWith(partialBody, StringComparison.OrdinalIgnoreCase))
                {
                    familyPrefix.Add(entry.FamilyName);
                }
                else if (entry.FamilyName.IndexOf(partialBody, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    familySub.Add(entry.FamilyName);
                }
            }

            familyPrefix.Sort(StringComparer.CurrentCultureIgnoreCase);
            familySub.Sort(StringComparer.CurrentCultureIgnoreCase);

            const int MaxFamilySuggestions = 8;
            var added = 0;
            foreach (var familyName in familyPrefix.Concat(familySub))
            {
                if (added >= MaxFamilySuggestions)
                {
                    break;
                }
                var insertText = familyName.Contains(' ') ? $"\"{familyName}\" " : $"{familyName} ";
                results.Add(new SearchSuggestion(familyName, insertText, "Font family", bodyStart, bodyLength, keepPopupOpen: false));
                added++;
            }
        }

        return results;
    }

    private static string GetValueHint(string canonicalKey, string value)
    {
        if (string.Equals(canonicalKey, "feature", StringComparison.OrdinalIgnoreCase))
        {
            if (OpenTypeMetadataReader.FeatureDisplayNames.TryGetValue(value, out var featureName))
            {
                return featureName;
            }
            return "OpenType feature";
        }

        if (FriendlyValueHints.TryGetValue(value, out var friendly))
        {
            return friendly;
        }
        return string.Empty;
    }

    /// <summary>
    /// Parses a raw search string into a structured SearchQuery.
    /// </summary>
    public static SearchQuery Parse(string rawQuery)
    {
        var result = new SearchQuery { RawQuery = rawQuery ?? string.Empty };

        if (string.IsNullOrWhiteSpace(rawQuery))
        {
            return result;
        }

        foreach (var token in Tokenize(rawQuery))
        {
            ParseToken(token, result);
        }

        return result;
    }

    /// <summary>
    /// Filters a sequence of FontEntry items using a raw query string.
    /// </summary>
    public static List<FontEntry> Filter(IEnumerable<FontEntry>? entries, string rawQuery)
    {
        if (entries is null)
        {
            return new List<FontEntry>();
        }

        var query = Parse(rawQuery);
        return Filter(entries, query);
    }

    /// <summary>
    /// Filters a sequence of FontEntry items using a pre-parsed SearchQuery.
    /// </summary>
    public static List<FontEntry> Filter(IEnumerable<FontEntry>? entries, SearchQuery? query)
    {
        if (entries is null)
        {
            return new List<FontEntry>();
        }

        if (query is null || query.IsEmpty)
        {
            return entries.Where(e => e is not null).ToList();
        }

        var results = new List<FontEntry>();
        foreach (var entry in entries)
        {
            if (entry is not null && Matches(entry, query))
            {
                results.Add(entry);
            }
        }
        return results;
    }

    /// <summary>
    /// Evaluates whether a single FontEntry satisfies all terms and filter clauses in a SearchQuery.
    /// </summary>
    public static bool Matches(FontEntry? entry, SearchQuery? query)
    {
        if (entry is null)
        {
            return false;
        }

        if (query is null || query.IsEmpty)
        {
            return true;
        }

        foreach (var term in query.FreeTextTerms)
        {
            var matched = MatchesFreeText(entry, term.Text);
            if (term.IsNegated)
            {
                if (matched) return false;
            }
            else
            {
                if (!matched) return false;
            }
        }

        foreach (var clause in query.Filters)
        {
            var matched = false;
            foreach (var value in clause.Values)
            {
                if (MatchesFilterValue(entry, clause.Key, value))
                {
                    matched = true;
                    break;
                }
            }

            if (clause.IsNegated)
            {
                if (matched) return false;
            }
            else
            {
                if (!matched) return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Normalizes a filter key or alias to its canonical key name, or returns null if unknown.
    /// </summary>
    public static string? NormalizeKey(string? rawKey)
    {
        if (string.IsNullOrWhiteSpace(rawKey))
        {
            return null;
        }

        if (KeyAliases.TryGetValue(rawKey.Trim(), out var canonical))
        {
            return canonical;
        }
        return null;
    }

    /// <summary>
    /// Normalizes a filter value for the given canonical filter key.
    /// </summary>
    public static string NormalizeValue(string canonicalKey, string? rawValue)
    {
        if (string.IsNullOrWhiteSpace(rawValue))
        {
            return string.Empty;
        }

        var trimmed = rawValue.Trim();

        switch (canonicalKey)
        {
            case "type":
                return TypeValueAliases.TryGetValue(trimmed, out var typeMapped) ? typeMapped : trimmed.ToLowerInvariant();

            case "lang":
                return LangValueAliases.TryGetValue(trimmed, out var langMapped) ? langMapped : trimmed.ToLowerInvariant();

            case "var":
                return VarValueAliases.TryGetValue(trimmed, out var varMapped) ? varMapped : trimmed.ToLowerInvariant();

            case "format":
                return trimmed.TrimStart('.').ToLowerInvariant();

            case "feature":
                return trimmed.ToLowerInvariant();

            case "special":
                return SpecialValueAliases.TryGetValue(trimmed, out var specialMapped) ? specialMapped : trimmed.ToLowerInvariant();

            case "scope":
                return ScopeValueAliases.TryGetValue(trimmed, out var scopeMapped) ? scopeMapped : trimmed.ToLowerInvariant();

            default:
                return trimmed.ToLowerInvariant();
        }
    }

    private readonly record struct RawToken(string RawText, bool IsNegated, bool IsEntirelyQuoted);

    /// <summary>
    /// Splits the input string into whitespace-delimited tokens while respecting
    /// double-quoted segments and leading negation prefixes.
    /// </summary>
    private static List<RawToken> Tokenize(string input)
    {
        var tokens = new List<RawToken>();
        var i = 0;
        var length = input.Length;

        while (i < length)
        {
            // Skip whitespace
            while (i < length && char.IsWhiteSpace(input[i]))
            {
                i++;
            }
            if (i >= length)
            {
                break;
            }

            var isNegated = false;
            if (input[i] == '-')
            {
                isNegated = true;
                i++;
                // Lone "-" followed by whitespace or end of input is ignored
                if (i >= length || char.IsWhiteSpace(input[i]))
                {
                    continue;
                }
            }

            var tokenBodyStart = i;
            var startsWithQuote = input[i] == '"';
            var inQuotes = false;
            var closedQuoteAtEnd = false;
            var hadUnquotedContent = false;

            while (i < length)
            {
                var ch = input[i];
                if (ch == '"')
                {
                    if (inQuotes)
                    {
                        inQuotes = false;
                        if (i + 1 >= length || char.IsWhiteSpace(input[i + 1]))
                        {
                            closedQuoteAtEnd = true;
                        }
                    }
                    else
                    {
                        inQuotes = true;
                    }
                    i++;
                }
                else if (ch == '\\' && inQuotes && i + 1 < length && (input[i + 1] == '"' || input[i + 1] == '\\'))
                {
                    i += 2;
                }
                else if (char.IsWhiteSpace(ch) && !inQuotes)
                {
                    break;
                }
                else
                {
                    if (!inQuotes)
                    {
                        hadUnquotedContent = true;
                    }
                    i++;
                }
            }

            var body = input.Substring(tokenBodyStart, i - tokenBodyStart);
            if (body.Length == 0)
            {
                continue;
            }

            var isEntirelyQuoted = startsWithQuote && !hadUnquotedContent && (closedQuoteAtEnd || inQuotes);
            tokens.Add(new RawToken(body, isNegated, isEntirelyQuoted));
        }

        return tokens;
    }

    private static void ParseToken(RawToken token, SearchQuery target)
    {
        if (token.IsEntirelyQuoted)
        {
            var unquoted = Unquote(token.RawText);
            if (!string.IsNullOrEmpty(unquoted))
            {
                target.FreeTextTerms.Add(new SearchTerm(unquoted, token.IsNegated));
            }
            return;
        }

        var colonIndex = FindUnquotedChar(token.RawText, ':');
        if (colonIndex > 0)
        {
            var rawKey = token.RawText.Substring(0, colonIndex);
            var canonicalKey = NormalizeKey(rawKey);
            if (canonicalKey is not null)
            {
                var rawValuePart = token.RawText.Substring(colonIndex + 1);
                var splitValues = SplitUnquotedCommas(rawValuePart);
                var normalizedValues = new List<string>();
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                foreach (var rawVal in splitValues)
                {
                    var unquotedVal = Unquote(rawVal);
                    var normalized = NormalizeValue(canonicalKey, unquotedVal);
                    if (!string.IsNullOrEmpty(normalized) && seen.Add(normalized))
                    {
                        normalizedValues.Add(normalized);
                    }
                }

                if (normalizedValues.Count > 0)
                {
                    var prefix = token.IsNegated ? "-" : string.Empty;
                    target.Filters.Add(new SearchFilterClause(canonicalKey, normalizedValues, token.IsNegated, prefix + token.RawText));
                }
                return;
            }
        }

        // Not a recognized filter clause: treat as free-text term
        var text = Unquote(token.RawText);
        if (!string.IsNullOrEmpty(text))
        {
            target.FreeTextTerms.Add(new SearchTerm(text, token.IsNegated));
        }
    }

    private static int FindUnquotedChar(string text, char targetChar)
    {
        var inQuotes = false;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (ch == '"')
            {
                inQuotes = !inQuotes;
            }
            else if (ch == '\\' && inQuotes && i + 1 < text.Length && (text[i + 1] == '"' || text[i + 1] == '\\'))
            {
                i++;
            }
            else if (ch == targetChar && !inQuotes)
            {
                return i;
            }
        }
        return -1;
    }

    private static List<string> SplitUnquotedCommas(string text)
    {
        var parts = new List<string>();
        if (string.IsNullOrEmpty(text))
        {
            return parts;
        }

        var inQuotes = false;
        var segmentStart = 0;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (ch == '"')
            {
                inQuotes = !inQuotes;
            }
            else if (ch == '\\' && inQuotes && i + 1 < text.Length && (text[i + 1] == '"' || text[i + 1] == '\\'))
            {
                i++;
            }
            else if (ch == ',' && !inQuotes)
            {
                parts.Add(text.Substring(segmentStart, i - segmentStart));
                segmentStart = i + 1;
            }
        }
        parts.Add(text.Substring(segmentStart));
        return parts;
    }

    private static string Unquote(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var sb = new StringBuilder(text.Length);
        var inQuotes = false;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (ch == '"')
            {
                inQuotes = !inQuotes;
            }
            else if (ch == '\\' && inQuotes && i + 1 < text.Length && (text[i + 1] == '"' || text[i + 1] == '\\'))
            {
                sb.Append(text[i + 1]);
                i++;
            }
            else
            {
                sb.Append(ch);
            }
        }
        return sb.ToString().Trim();
    }

    private static bool MatchesFreeText(FontEntry entry, string term)
    {
        if (string.IsNullOrEmpty(term))
        {
            return true;
        }

        if (ContainsIgnoreCase(entry.DisplayName, term)) return true;
        if (ContainsIgnoreCase(entry.FamilyName, term)) return true;

        if (entry.Metadata is not null)
        {
            if (ContainsIgnoreCase(entry.Metadata.Designer, term)) return true;
            if (ContainsIgnoreCase(entry.Metadata.Manufacturer, term)) return true;
            if (ContainsIgnoreCase(entry.Metadata.PostScriptName, term)) return true;
        }

        return false;
    }

    private static bool MatchesFilterValue(FontEntry entry, string canonicalKey, string normalizedValue)
    {
        switch (canonicalKey)
        {
            case "type":
                if (string.Equals(normalizedValue, "italic", StringComparison.OrdinalIgnoreCase))
                {
                    return entry.IsItalic || entry.IsOblique || (entry.Categories is not null && entry.Categories.Contains("italic"));
                }
                if (string.Equals(normalizedValue, "symbol", StringComparison.OrdinalIgnoreCase))
                {
                    return entry.IsSymbolFont || (entry.Categories is not null && entry.Categories.Contains("symbol"));
                }
                return entry.Categories is not null && entry.Categories.Contains(normalizedValue);

            case "lang":
                if (entry.Languages is null)
                {
                    return false;
                }
                if (string.Equals(normalizedValue, "zh", StringComparison.OrdinalIgnoreCase))
                {
                    return entry.Languages.Contains("zh") ||
                           entry.Languages.Contains("zh-hant") ||
                           entry.Languages.Contains("zh-hans");
                }
                return entry.Languages.Contains(normalizedValue);

            case "var":
                if (string.Equals(normalizedValue, "true", StringComparison.Ordinal))
                {
                    return entry.IsVariable;
                }
                if (string.Equals(normalizedValue, "false", StringComparison.Ordinal))
                {
                    return !entry.IsVariable;
                }
                return false;

            case "format":
                return string.Equals(entry.Format, normalizedValue, StringComparison.OrdinalIgnoreCase);

            case "feature":
                if (entry.TypographyFeatures is null || entry.TypographyFeatures.Count == 0)
                {
                    return false;
                }
                foreach (var feat in entry.TypographyFeatures)
                {
                    if (string.Equals(feat, normalizedValue, StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
                return false;

            case "special":
                return MatchesSpecialCharacter(entry, normalizedValue);

            case "scope":
                if (string.Equals(normalizedValue, "system", StringComparison.Ordinal))
                {
                    return entry.Scope == FontScope.System;
                }
                if (string.Equals(normalizedValue, "user", StringComparison.Ordinal))
                {
                    return entry.Scope == FontScope.User;
                }
                return false;

            default:
                return false;
        }
    }

    private static bool MatchesSpecialCharacter(FontEntry entry, string normalizedValue)
    {
        if (entry.SpecialCharacters is null || entry.SpecialCharacters.Count == 0)
        {
            return false;
        }

        switch (normalizedValue)
        {
            case "emoji":
                return entry.SpecialCharacters.Any(s => ContainsIgnoreCase(s, "emoji"));
            case "color-emoji":
                return entry.SpecialCharacters.Any(s => string.Equals(s, "Color Emoji", StringComparison.OrdinalIgnoreCase));
            case "mono-emoji":
                return entry.SpecialCharacters.Any(s => string.Equals(s, "Emoji (Mono)", StringComparison.OrdinalIgnoreCase));
            case "nerd":
                return entry.SpecialCharacters.Any(s => string.Equals(s, "Nerd Font", StringComparison.OrdinalIgnoreCase));
            case "powerline":
                return entry.SpecialCharacters.Any(s => string.Equals(s, "Powerline", StringComparison.OrdinalIgnoreCase));
            case "math":
                return entry.SpecialCharacters.Any(s => string.Equals(s, "Math Symbols", StringComparison.OrdinalIgnoreCase));
            case "box":
                return entry.SpecialCharacters.Any(s => string.Equals(s, "Box Drawing", StringComparison.OrdinalIgnoreCase));
            default:
                return entry.SpecialCharacters.Any(s => ContainsIgnoreCase(s, normalizedValue));
        }
    }

    private static bool ContainsIgnoreCase(string? source, string value)
    {
        if (string.IsNullOrEmpty(source) || string.IsNullOrEmpty(value))
        {
            return false;
        }
        return source.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static IReadOnlyList<SearchFilterDefinition> BuildFilterDefinitions()
    {
        return new List<SearchFilterDefinition>
        {
            new(
                key: "type",
                description: "Filter by font classification or posture.",
                aliases: Array.Empty<string>(),
                values: new[] { "mono", "serif", "sans", "script", "display", "symbol", "italic" },
                valueAliases: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["monospace"] = "mono",
                    ["sans-serif"] = "sans",
                    ["oblique"] = "italic",
                },
                examples: new[] { "type:mono", "type:sans,serif", "-type:italic" }),
            new(
                key: "lang",
                description: "Filter by supported language or script coverage.",
                aliases: new[] { "language" },
                values: new[] { "zh", "zh-hant", "zh-hans", "ja", "ko", "en", "cyrillic", "greek", "arabic" },
                valueAliases: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["tc"] = "zh-hant",
                    ["tw"] = "zh-hant",
                    ["hk"] = "zh-hant",
                    ["sc"] = "zh-hans",
                    ["cn"] = "zh-hans",
                },
                examples: new[] { "lang:zh-hant", "lang:tc,ja", "lang:en -lang:zh" }),
            new(
                key: "var",
                description: "Filter by Variable Font support (OpenType fvar table).",
                aliases: new[] { "variable" },
                values: new[] { "true", "false" },
                valueAliases: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["vf"] = "true",
                    ["static"] = "false",
                },
                examples: new[] { "var:true", "var:false" }),
            new(
                key: "format",
                description: "Filter by font file format.",
                aliases: new[] { "fmt" },
                values: new[] { "ttf", "otf", "ttc", "otc" },
                examples: new[] { "format:otf", "format:ttf,ttc" }),
            new(
                key: "feature",
                description: "Filter by OpenType GSUB/GPOS typography feature tag.",
                aliases: new[] { "feat" },
                values: new[] { "liga", "calt", "smcp", "zero", "kern" },
                examples: new[] { "feature:liga", "feat:calt,zero" }),
            new(
                key: "special",
                description: "Filter by detected special symbol or glyph sets.",
                aliases: new[] { "has" },
                values: new[] { "emoji", "color-emoji", "mono-emoji", "nerd", "powerline", "math", "box" },
                valueAliases: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["nerd-font"] = "nerd",
                    ["math-symbols"] = "math",
                    ["box-drawing"] = "box",
                },
                examples: new[] { "special:emoji", "has:nerd,powerline", "special:color-emoji" }),
            new(
                key: "scope",
                description: "Filter by font installation scope (system or user).",
                aliases: new[] { "source" },
                values: new[] { "system", "user" },
                valueAliases: new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["sys"] = "system",
                    ["global"] = "system",
                    ["local"] = "user",
                },
                examples: new[] { "scope:user", "scope:system", "-scope:system" }),
        };
    }
}