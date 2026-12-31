namespace FontGallery.Models;

/// <summary>
/// Represents a single free-text search term (optionally negated).
/// </summary>
public class SearchTerm
{
    public SearchTerm()
    {
    }

    public SearchTerm(string text, bool isNegated = false)
    {
        Text = text ?? string.Empty;
        IsNegated = isNegated;
    }

    public string Text { get; set; } = string.Empty;
    public bool IsNegated { get; set; }
}

/// <summary>
/// Represents a structured filter clause (e.g., "lang:zh-hant,ja" or "-type:italic").
/// Values within a single clause are evaluated with OR semantics; negation inverts the clause.
/// </summary>
public class SearchFilterClause
{
    public SearchFilterClause()
    {
    }

    public SearchFilterClause(string key, IEnumerable<string>? values, bool isNegated = false, string rawToken = "")
    {
        Key = key ?? string.Empty;
        if (values is not null)
        {
            Values.AddRange(values);
        }
        IsNegated = isNegated;
        RawToken = rawToken ?? string.Empty;
    }

    public string Key { get; set; } = string.Empty;
    public List<string> Values { get; set; } = new();
    public bool IsNegated { get; set; }
    public string RawToken { get; set; } = string.Empty;
}

/// <summary>
/// Represents a parsed search query combining free-text terms and structured filter clauses.
/// </summary>
public class SearchQuery
{
    public string RawQuery { get; set; } = string.Empty;
    public List<SearchTerm> FreeTextTerms { get; set; } = new();
    public List<SearchFilterClause> Filters { get; set; } = new();

    public bool IsEmpty => FreeTextTerms.Count == 0 && Filters.Count == 0;
}

/// <summary>
/// Describes a supported search filter key, its aliases, values, and examples.
/// Serves as the single source of truth for the search help window.
/// </summary>
public class SearchFilterDefinition
{
    public SearchFilterDefinition(
        string key,
        string description,
        IEnumerable<string>? aliases = null,
        IEnumerable<string>? values = null,
        IDictionary<string, string>? valueAliases = null,
        IEnumerable<string>? examples = null)
    {
        Key = key ?? string.Empty;
        Description = description ?? string.Empty;
        Aliases = aliases is not null ? new List<string>(aliases) : new List<string>();
        Values = values is not null ? new List<string>(values) : new List<string>();
        ValueAliases = valueAliases is not null
            ? new Dictionary<string, string>(valueAliases, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Examples = examples is not null ? new List<string>(examples) : new List<string>();
    }

    public string Key { get; set; }
    public string Description { get; set; }
    public IReadOnlyList<string> Aliases { get; set; }
    public IReadOnlyList<string> Values { get; set; }
    public IReadOnlyDictionary<string, string> ValueAliases { get; set; }
    public IReadOnlyList<string> Examples { get; set; }
}

/// <summary>
/// Represents a single autocomplete suggestion for the search box.
/// </summary>
public class SearchSuggestion
{
    public SearchSuggestion(
        string displayText,
        string insertText,
        string hint,
        int replaceStart,
        int replaceLength,
        bool keepPopupOpen = false)
    {
        DisplayText = displayText ?? string.Empty;
        InsertText = insertText ?? string.Empty;
        Hint = hint ?? string.Empty;
        ReplaceStart = replaceStart;
        ReplaceLength = replaceLength;
        KeepPopupOpen = keepPopupOpen;
    }

    public string DisplayText { get; set; }
    public string InsertText { get; set; }
    public string Hint { get; set; }
    public int ReplaceStart { get; set; }
    public int ReplaceLength { get; set; }
    public bool KeepPopupOpen { get; set; }

    public override string ToString() => DisplayText;
}