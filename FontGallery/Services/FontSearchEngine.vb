Option Strict On
Option Explicit On

Imports System.Linq
Imports System.Text
Imports FontGallery.Models

Namespace Services

    ''' <summary>
    ''' Parses structured search queries and filters FontEntry collections.
    ''' Supports free-text search, quoted phrases, negation (-key:value / -term),
    ''' comma-separated OR multi-values (key:v1,v2), and key/value alias normalization.
    ''' </summary>
    Public NotInheritable Class FontSearchEngine

        Private Sub New()
        End Sub

        Private Shared ReadOnly KeyAliases As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase) From {
            {"type", "type"},
            {"lang", "lang"},
            {"language", "lang"},
            {"var", "var"},
            {"variable", "var"},
            {"format", "format"},
            {"fmt", "format"},
            {"feature", "feature"},
            {"feat", "feature"},
            {"special", "special"},
            {"has", "special"}
        }

        Private Shared ReadOnly TypeValueAliases As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase) From {
            {"monospace", "mono"},
            {"fixed", "mono"},
            {"sans-serif", "sans"},
            {"sansserif", "sans"},
            {"handwriting", "script"},
            {"cursive", "script"},
            {"oblique", "italic"}
        }

        Private Shared ReadOnly LangValueAliases As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase) From {
            {"tc", "zh-hant"},
            {"tw", "zh-hant"},
            {"hk", "zh-hant"},
            {"hant", "zh-hant"},
            {"sc", "zh-hans"},
            {"cn", "zh-hans"},
            {"hans", "zh-hans"},
            {"jp", "ja"},
            {"japanese", "ja"},
            {"kr", "ko"},
            {"korean", "ko"},
            {"english", "en"},
            {"chinese", "zh"},
            {"ru", "cyrillic"},
            {"el", "greek"},
            {"ar", "arabic"}
        }

        Private Shared ReadOnly VarValueAliases As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase) From {
            {"true", "true"},
            {"yes", "true"},
            {"1", "true"},
            {"vf", "true"},
            {"false", "false"},
            {"no", "false"},
            {"0", "false"},
            {"static", "false"}
        }

        Private Shared ReadOnly SpecialValueAliases As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase) From {
            {"emoji", "emoji"},
            {"color-emoji", "color-emoji"},
            {"coloremoji", "color-emoji"},
            {"color emoji", "color-emoji"},
            {"mono-emoji", "mono-emoji"},
            {"monoemoji", "mono-emoji"},
            {"emoji (mono)", "mono-emoji"},
            {"nerd", "nerd"},
            {"nerdfont", "nerd"},
            {"nerd-font", "nerd"},
            {"nerd font", "nerd"},
            {"powerline", "powerline"},
            {"math", "math"},
            {"math-symbols", "math"},
            {"math symbols", "math"},
            {"box", "box"},
            {"box-drawing", "box"},
            {"box drawing", "box"}
        }

        Private Shared ReadOnly FilterDefinitionsCache As IReadOnlyList(Of SearchFilterDefinition) = BuildFilterDefinitions()

        ''' <summary>
        ''' Returns the authoritative list of supported filter keys, aliases, values, and examples
        ''' for dynamic rendering in searchHelpPanel.
        ''' </summary>
        Public Shared Function GetFilterDefinitions() As IReadOnlyList(Of SearchFilterDefinition)
            Return FilterDefinitionsCache
        End Function

        Private Shared ReadOnly FriendlyValueHints As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase) From {
            {"mono", "Monospace"},
            {"serif", "Serif"},
            {"sans", "Sans-Serif"},
            {"script", "Script / Handwriting"},
            {"display", "Display / Decorative"},
            {"symbol", "Symbol / Icon"},
            {"italic", "Italic / Oblique"},
            {"zh", "Chinese (all)"},
            {"zh-hant", "Chinese (Traditional)"},
            {"zh-hans", "Chinese (Simplified)"},
            {"ja", "Japanese"},
            {"ko", "Korean"},
            {"en", "English / Latin"},
            {"cyrillic", "Cyrillic"},
            {"greek", "Greek"},
            {"arabic", "Arabic"},
            {"true", "Variable Font (fvar)"},
            {"false", "Static Font"},
            {"ttf", "TrueType"},
            {"otf", "OpenType (CFF)"},
            {"ttc", "TrueType Collection"},
            {"otc", "OpenType Collection"},
            {"emoji", "Any Emoji"},
            {"color-emoji", "Color Emoji (COLR/CBDT/SVG)"},
            {"mono-emoji", "Monochrome Emoji"},
            {"nerd", "Nerd Font glyphs"},
            {"powerline", "Powerline glyphs"},
            {"math", "Math Symbols"},
            {"box", "Box Drawing"}
        }

        ''' <summary>
        ''' Computes context-aware autocomplete suggestions at the given caret position.
        ''' Supports filter keys, filter values (including comma-separated multi-values),
        ''' leading negation prefixes, and installed font family names.
        ''' </summary>
        Public Shared Function GetSuggestions(
            rawText As String,
            caretIndex As Integer,
            Optional fonts As IEnumerable(Of FontEntry) = Nothing
        ) As List(Of SearchSuggestion)
            Dim text = If(rawText, String.Empty)
            Dim caret = Math.Max(0, Math.Min(caretIndex, text.Length))

            Dim tokenStart As Integer
            Dim tokenEnd As Integer
            FindTokenBoundsAtCaret(text, caret, tokenStart, tokenEnd)

            Dim isNegated = (tokenStart < tokenEnd AndAlso text(tokenStart) = "-"c)
            Dim bodyStart = If(isNegated, tokenStart + 1, tokenStart)
            Dim bodyLength = Math.Max(0, tokenEnd - bodyStart)
            Dim body = text.Substring(bodyStart, bodyLength)
            Dim caretInBody = Math.Max(0, Math.Min(caret - bodyStart, body.Length))

            ' Case 1: Empty token (e.g., Ctrl+Space or after whitespace)
            If body.Length = 0 Then
                Return BuildAllFilterKeySuggestions(bodyStart, 0)
            End If

            ' Case 2: Completing a filter value (token contains unquoted ':')
            Dim colonIndex = FindUnquotedChar(body, ":"c)
            If colonIndex > 0 AndAlso caretInBody > colonIndex Then
                Dim rawKey = body.Substring(0, colonIndex)
                Dim canonicalKey = NormalizeKey(rawKey)
                If canonicalKey Is Nothing Then
                    Return New List(Of SearchSuggestion)()
                End If

                Return BuildValueSuggestions(body, bodyStart, colonIndex, caretInBody, canonicalKey, fonts)
            End If

            ' Case 3: Completing a filter key or font family name
            Dim partialBody = Unquote(body.Substring(0, caretInBody))
            Return BuildKeyAndFamilySuggestions(partialBody, bodyStart, bodyLength, fonts)
        End Function

        Private Shared Sub FindTokenBoundsAtCaret(text As String, caret As Integer, ByRef tokenStart As Integer, ByRef tokenEnd As Integer)
            If text.Length = 0 Then
                tokenStart = 0
                tokenEnd = 0
                Return
            End If

            ' If caret is surrounded by whitespace, treat as an empty token at caret
            Dim prevIsSpace = (caret = 0) OrElse Char.IsWhiteSpace(text(caret - 1))
            Dim nextIsSpace = (caret >= text.Length) OrElse Char.IsWhiteSpace(text(caret))
            If prevIsSpace AndAlso nextIsSpace Then
                tokenStart = caret
                tokenEnd = caret
                Return
            End If

            Dim inQuotes = False
            Dim idx = 0
            While idx < text.Length
                While idx < text.Length AndAlso Char.IsWhiteSpace(text(idx))
                    idx += 1
                End While
                If idx >= text.Length Then
                    Exit While
                End If

                Dim startIdx = idx
                inQuotes = False
                While idx < text.Length
                    Dim ch = text(idx)
                    If ch = """"c Then
                        inQuotes = Not inQuotes
                        idx += 1
                    ElseIf ch = "\"c AndAlso inQuotes AndAlso idx + 1 < text.Length AndAlso (text(idx + 1) = """"c OrElse text(idx + 1) = "\"c) Then
                        idx += 2
                    ElseIf Char.IsWhiteSpace(ch) AndAlso Not inQuotes Then
                        Exit While
                    Else
                        idx += 1
                    End If
                End While

                Dim endIdx = idx
                If caret >= startIdx AndAlso caret <= endIdx Then
                    tokenStart = startIdx
                    tokenEnd = endIdx
                    Return
                End If
            End While

            tokenStart = caret
            tokenEnd = caret
        End Sub

        Private Shared Function BuildAllFilterKeySuggestions(replaceStart As Integer, replaceLength As Integer) As List(Of SearchSuggestion)
            Dim list As New List(Of SearchSuggestion)()
            For Each def As SearchFilterDefinition In FilterDefinitionsCache
                list.Add(New SearchSuggestion(
                    displayText:=def.Key & ":",
                    insertText:=def.Key & ":",
                    hint:=def.Description,
                    replaceStart:=replaceStart,
                    replaceLength:=replaceLength,
                    keepPopupOpen:=True
                ))
            Next
            Return list
        End Function

        Private Shared Function BuildValueSuggestions(
            body As String,
            bodyStart As Integer,
            colonIndex As Integer,
            caretInBody As Integer,
            canonicalKey As String,
            fonts As IEnumerable(Of FontEntry)
        ) As List(Of SearchSuggestion)
            Dim def = FilterDefinitionsCache.FirstOrDefault(Function(d) String.Equals(d.Key, canonicalKey, StringComparison.OrdinalIgnoreCase))
            If def Is Nothing Then
                Return New List(Of SearchSuggestion)()
            End If

            Dim valuePartStart = colonIndex + 1
            Dim valuePart = body.Substring(valuePartStart)
            Dim caretInValuePart = Math.Max(0, caretInBody - valuePartStart)

            ' Locate active comma-separated segment around caret
            Dim lastCommaBeforeCaret = valuePart.LastIndexOf(","c, Math.Max(0, Math.Min(caretInValuePart - 1, valuePart.Length - 1)))
            If caretInValuePart = 0 Then
                lastCommaBeforeCaret = -1
            End If

            Dim segmentStartInValue = If(lastCommaBeforeCaret >= 0, lastCommaBeforeCaret + 1, 0)
            Dim nextCommaAfterCaret = valuePart.IndexOf(","c, caretInValuePart)
            Dim segmentEndInValue = If(nextCommaAfterCaret >= 0, nextCommaAfterCaret, valuePart.Length)

            Dim replaceStart = bodyStart + valuePartStart + segmentStartInValue
            Dim replaceLength = Math.Max(0, segmentEndInValue - segmentStartInValue)
            Dim partialVal = Unquote(valuePart.Substring(segmentStartInValue, Math.Max(0, caretInValuePart - segmentStartInValue)))

            ' Collect already-selected values in other comma segments to avoid duplicate suggestions
            Dim existingValues As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
            If lastCommaBeforeCaret >= 0 Then
                Dim priorText = valuePart.Substring(0, lastCommaBeforeCaret)
                For Each rawItem As String In SplitUnquotedCommas(priorText)
                    Dim normalized = NormalizeValue(canonicalKey, Unquote(rawItem))
                    If Not String.IsNullOrEmpty(normalized) Then
                        existingValues.Add(normalized)
                    End If
                Next
            End If

            Dim candidates As New List(Of KeyValuePair(Of String, String))()
            Dim seenCandidates As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)

            For Each val As String In def.Values
                If seenCandidates.Add(val) Then
                    candidates.Add(New KeyValuePair(Of String, String)(val, GetValueHint(canonicalKey, val)))
                End If
            Next

            If String.Equals(canonicalKey, "feature", StringComparison.OrdinalIgnoreCase) AndAlso fonts IsNot Nothing Then
                Dim extraTags As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
                For Each entry As FontEntry In fonts
                    If entry IsNot Nothing AndAlso entry.TypographyFeatures IsNot Nothing Then
                        For Each tag As String In entry.TypographyFeatures
                            If Not String.IsNullOrWhiteSpace(tag) AndAlso Not seenCandidates.Contains(tag) Then
                                extraTags.Add(tag)
                            End If
                        Next
                    End If
                Next
                For Each tag As String In extraTags.OrderBy(Function(t) t, StringComparer.OrdinalIgnoreCase)
                    If seenCandidates.Add(tag) Then
                        candidates.Add(New KeyValuePair(Of String, String)(tag, GetValueHint(canonicalKey, tag)))
                    End If
                Next
            End If

            Dim prefixMatches As New List(Of SearchSuggestion)()
            Dim substringMatches As New List(Of SearchSuggestion)()
            Dim appendTrailingSpace = (nextCommaAfterCaret < 0)

            For Each candidate In candidates
                Dim val = candidate.Key
                If existingValues.Contains(val) Then
                    Continue For
                End If

                Dim matchedAlias As String = Nothing
                Dim isPrefix = String.IsNullOrEmpty(partialVal) OrElse val.StartsWith(partialVal, StringComparison.OrdinalIgnoreCase)
                Dim isSubstring = Not isPrefix AndAlso val.IndexOf(partialVal, StringComparison.OrdinalIgnoreCase) >= 0

                If Not isPrefix AndAlso Not isSubstring AndAlso def.ValueAliases IsNot Nothing Then
                    For Each kvp In def.ValueAliases
                        If String.Equals(kvp.Value, val, StringComparison.OrdinalIgnoreCase) Then
                            If kvp.Key.StartsWith(partialVal, StringComparison.OrdinalIgnoreCase) Then
                                isPrefix = True
                                matchedAlias = kvp.Key
                                Exit For
                            ElseIf kvp.Key.IndexOf(partialVal, StringComparison.OrdinalIgnoreCase) >= 0 Then
                                isSubstring = True
                                matchedAlias = kvp.Key
                            End If
                        End If
                    Next
                End If

                If isPrefix OrElse isSubstring Then
                    Dim hint = candidate.Value
                    If Not String.IsNullOrEmpty(matchedAlias) Then
                        hint = If(String.IsNullOrEmpty(hint), $"alias: {matchedAlias}", $"{hint} (alias: {matchedAlias})")
                    End If
                    Dim insertText = If(appendTrailingSpace, val & " ", val)
                    Dim suggestion As New SearchSuggestion(val, insertText, hint, replaceStart, replaceLength, keepPopupOpen:=False)
                    If isPrefix Then
                        prefixMatches.Add(suggestion)
                    Else
                        substringMatches.Add(suggestion)
                    End If
                End If
            Next

            prefixMatches.AddRange(substringMatches)
            Return prefixMatches
        End Function

        Private Shared Function BuildKeyAndFamilySuggestions(
            partialBody As String,
            bodyStart As Integer,
            bodyLength As Integer,
            fonts As IEnumerable(Of FontEntry)
        ) As List(Of SearchSuggestion)
            Dim results As New List(Of SearchSuggestion)()
            Dim keySubstringMatches As New List(Of SearchSuggestion)()

            For Each def As SearchFilterDefinition In FilterDefinitionsCache
                Dim isPrefix = def.Key.StartsWith(partialBody, StringComparison.OrdinalIgnoreCase)
                Dim isSubstring = Not isPrefix AndAlso def.Key.IndexOf(partialBody, StringComparison.OrdinalIgnoreCase) >= 0
                Dim matchedAlias As String = Nothing

                If Not isPrefix AndAlso Not isSubstring AndAlso def.Aliases IsNot Nothing Then
                    For Each aliasName As String In def.Aliases
                        If aliasName.StartsWith(partialBody, StringComparison.OrdinalIgnoreCase) Then
                            isPrefix = True
                            matchedAlias = aliasName
                            Exit For
                        ElseIf aliasName.IndexOf(partialBody, StringComparison.OrdinalIgnoreCase) >= 0 Then
                            isSubstring = True
                            matchedAlias = aliasName
                        End If
                    Next
                End If

                If isPrefix OrElse isSubstring Then
                    Dim hint = If(
                        Not String.IsNullOrEmpty(matchedAlias),
                        $"{def.Description} (alias: {matchedAlias}:)",
                        def.Description
                    )
                    Dim suggestion As New SearchSuggestion(def.Key & ":", def.Key & ":", hint, bodyStart, bodyLength, keepPopupOpen:=True)
                    If isPrefix Then
                        results.Add(suggestion)
                    Else
                        keySubstringMatches.Add(suggestion)
                    End If
                End If
            Next

            results.AddRange(keySubstringMatches)

            ' Suggest matching font family names when user typed at least 2 characters
            If partialBody.Length >= 2 AndAlso fonts IsNot Nothing Then
                Dim seenFamilies As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
                Dim familyPrefix As New List(Of String)()
                Dim familySub As New List(Of String)()

                For Each entry As FontEntry In fonts
                    If entry Is Nothing OrElse String.IsNullOrWhiteSpace(entry.FamilyName) Then
                        Continue For
                    End If
                    If Not seenFamilies.Add(entry.FamilyName) Then
                        Continue For
                    End If

                    If entry.FamilyName.StartsWith(partialBody, StringComparison.OrdinalIgnoreCase) Then
                        familyPrefix.Add(entry.FamilyName)
                    ElseIf entry.FamilyName.IndexOf(partialBody, StringComparison.OrdinalIgnoreCase) >= 0 Then
                        familySub.Add(entry.FamilyName)
                    End If
                Next

                familyPrefix.Sort(StringComparer.CurrentCultureIgnoreCase)
                familySub.Sort(StringComparer.CurrentCultureIgnoreCase)

                Const MaxFamilySuggestions As Integer = 8
                Dim added = 0
                For Each familyName As String In familyPrefix.Concat(familySub)
                    If added >= MaxFamilySuggestions Then
                        Exit For
                    End If
                    Dim insertText = If(familyName.Contains(" "c), $"""{familyName}"" ", $"{familyName} ")
                    results.Add(New SearchSuggestion(familyName, insertText, "Font family", bodyStart, bodyLength, keepPopupOpen:=False))
                    added += 1
                Next
            End If

            Return results
        End Function

        Private Shared Function GetValueHint(canonicalKey As String, value As String) As String
            If String.Equals(canonicalKey, "feature", StringComparison.OrdinalIgnoreCase) Then
                Dim featureName As String = Nothing
                If OpenTypeMetadataReader.FeatureDisplayNames.TryGetValue(value, featureName) Then
                    Return featureName
                End If
                Return "OpenType feature"
            End If

            Dim friendly As String = Nothing
            If FriendlyValueHints.TryGetValue(value, friendly) Then
                Return friendly
            End If
            Return String.Empty
        End Function

        ''' <summary>
        ''' Parses a raw search string into a structured SearchQuery.
        ''' </summary>
        Public Shared Function Parse(rawQuery As String) As SearchQuery
            Dim result As New SearchQuery() With {
                .RawQuery = If(rawQuery, String.Empty)
            }

            If String.IsNullOrWhiteSpace(rawQuery) Then
                Return result
            End If

            Dim tokens = Tokenize(rawQuery)
            For Each token As RawToken In tokens
                ParseToken(token, result)
            Next

            Return result
        End Function

        ''' <summary>
        ''' Filters a sequence of FontEntry items using a raw query string.
        ''' </summary>
        Public Shared Function Filter(entries As IEnumerable(Of FontEntry), rawQuery As String) As List(Of FontEntry)
            If entries Is Nothing Then
                Return New List(Of FontEntry)()
            End If

            Dim query = Parse(rawQuery)
            Return Filter(entries, query)
        End Function

        ''' <summary>
        ''' Filters a sequence of FontEntry items using a pre-parsed SearchQuery.
        ''' </summary>
        Public Shared Function Filter(entries As IEnumerable(Of FontEntry), query As SearchQuery) As List(Of FontEntry)
            If entries Is Nothing Then
                Return New List(Of FontEntry)()
            End If

            If query Is Nothing OrElse query.IsEmpty Then
                Return entries.Where(Function(e) e IsNot Nothing).ToList()
            End If

            Dim results As New List(Of FontEntry)()
            For Each entry As FontEntry In entries
                If entry IsNot Nothing AndAlso Matches(entry, query) Then
                    results.Add(entry)
                End If
            Next
            Return results
        End Function

        ''' <summary>
        ''' Evaluates whether a single FontEntry satisfies all terms and filter clauses in a SearchQuery.
        ''' </summary>
        Public Shared Function Matches(entry As FontEntry, query As SearchQuery) As Boolean
            If entry Is Nothing Then
                Return False
            End If

            If query Is Nothing OrElse query.IsEmpty Then
                Return True
            End If

            For Each term As SearchTerm In query.FreeTextTerms
                Dim matched = MatchesFreeText(entry, term.Text)
                If term.IsNegated Then
                    If matched Then Return False
                Else
                    If Not matched Then Return False
                End If
            Next

            For Each clause As SearchFilterClause In query.Filters
                Dim matched = False
                For Each value As String In clause.Values
                    If MatchesFilterValue(entry, clause.Key, value) Then
                        matched = True
                        Exit For
                    End If
                Next

                If clause.IsNegated Then
                    If matched Then Return False
                Else
                    If Not matched Then Return False
                End If
            Next

            Return True
        End Function

        ''' <summary>
        ''' Normalizes a filter key or alias to its canonical key name, or returns Nothing if unknown.
        ''' </summary>
        Public Shared Function NormalizeKey(rawKey As String) As String
            If String.IsNullOrWhiteSpace(rawKey) Then
                Return Nothing
            End If

            Dim canonical As String = Nothing
            If KeyAliases.TryGetValue(rawKey.Trim(), canonical) Then
                Return canonical
            End If
            Return Nothing
        End Function

        ''' <summary>
        ''' Normalizes a filter value for the given canonical filter key.
        ''' </summary>
        Public Shared Function NormalizeValue(canonicalKey As String, rawValue As String) As String
            If String.IsNullOrWhiteSpace(rawValue) Then
                Return String.Empty
            End If

            Dim trimmed = rawValue.Trim()
            Dim mapped As String = Nothing

            Select Case canonicalKey
                Case "type"
                    If TypeValueAliases.TryGetValue(trimmed, mapped) Then Return mapped
                    Return trimmed.ToLowerInvariant()

                Case "lang"
                    If LangValueAliases.TryGetValue(trimmed, mapped) Then Return mapped
                    Return trimmed.ToLowerInvariant()

                Case "var"
                    If VarValueAliases.TryGetValue(trimmed, mapped) Then Return mapped
                    Return trimmed.ToLowerInvariant()

                Case "format"
                    Return trimmed.TrimStart("."c).ToLowerInvariant()

                Case "feature"
                    Return trimmed.ToLowerInvariant()

                Case "special"
                    If SpecialValueAliases.TryGetValue(trimmed, mapped) Then Return mapped
                    Return trimmed.ToLowerInvariant()

                Case Else
                    Return trimmed.ToLowerInvariant()
            End Select
        End Function

        Private Structure RawToken
            Public RawText As String
            Public IsNegated As Boolean
            Public IsEntirelyQuoted As Boolean
        End Structure

        ''' <summary>
        ''' Splits the input string into whitespace-delimited tokens while respecting
        ''' double-quoted segments and leading negation prefixes.
        ''' </summary>
        Private Shared Function Tokenize(input As String) As List(Of RawToken)
            Dim tokens As New List(Of RawToken)()
            Dim i = 0
            Dim length = input.Length

            While i < length
                ' Skip whitespace
                While i < length AndAlso Char.IsWhiteSpace(input(i))
                    i += 1
                End While
                If i >= length Then
                    Exit While
                End If

                Dim startIdx = i
                Dim isNegated = False
                If input(i) = "-"c Then
                    isNegated = True
                    i += 1
                    ' Lone "-" followed by whitespace or end of input is ignored
                    If i >= length OrElse Char.IsWhiteSpace(input(i)) Then
                        Continue While
                    End If
                End If

                Dim tokenBodyStart = i
                Dim startsWithQuote = (input(i) = """"c)
                Dim inQuotes = False
                Dim closedQuoteAtEnd = False
                Dim hadUnquotedContent = False

                While i < length
                    Dim ch = input(i)
                    If ch = """"c Then
                        If inQuotes Then
                            inQuotes = False
                            If i + 1 >= length OrElse Char.IsWhiteSpace(input(i + 1)) Then
                                closedQuoteAtEnd = True
                            End If
                        Else
                            inQuotes = True
                        End If
                        i += 1
                    ElseIf ch = "\"c AndAlso inQuotes AndAlso i + 1 < length AndAlso (input(i + 1) = """"c OrElse input(i + 1) = "\"c) Then
                        i += 2
                    ElseIf Char.IsWhiteSpace(ch) AndAlso Not inQuotes Then
                        Exit While
                    Else
                        If Not inQuotes Then
                            hadUnquotedContent = True
                        End If
                        i += 1
                    End If
                End While

                Dim body = input.Substring(tokenBodyStart, i - tokenBodyStart)
                If body.Length = 0 Then
                    Continue While
                End If

                Dim isEntirelyQuoted = startsWithQuote AndAlso Not hadUnquotedContent AndAlso (closedQuoteAtEnd OrElse inQuotes)
                tokens.Add(New RawToken() With {
                    .RawText = body,
                    .IsNegated = isNegated,
                    .IsEntirelyQuoted = isEntirelyQuoted
                })
            End While

            Return tokens
        End Function

        Private Shared Sub ParseToken(token As RawToken, target As SearchQuery)
            If token.IsEntirelyQuoted Then
                Dim unquoted = Unquote(token.RawText)
                If Not String.IsNullOrEmpty(unquoted) Then
                    target.FreeTextTerms.Add(New SearchTerm(unquoted, token.IsNegated))
                End If
                Return
            End If

            Dim colonIndex = FindUnquotedChar(token.RawText, ":"c)
            If colonIndex > 0 Then
                Dim rawKey = token.RawText.Substring(0, colonIndex)
                Dim canonicalKey = NormalizeKey(rawKey)
                If canonicalKey IsNot Nothing Then
                    Dim rawValuePart = token.RawText.Substring(colonIndex + 1)
                    Dim splitValues = SplitUnquotedCommas(rawValuePart)
                    Dim normalizedValues As New List(Of String)()
                    Dim seen As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)

                    For Each rawVal As String In splitValues
                        Dim unquotedVal = Unquote(rawVal)
                        Dim normalized = NormalizeValue(canonicalKey, unquotedVal)
                        If Not String.IsNullOrEmpty(normalized) AndAlso seen.Add(normalized) Then
                            normalizedValues.Add(normalized)
                        End If
                    Next

                    If normalizedValues.Count > 0 Then
                        Dim prefix = If(token.IsNegated, "-", String.Empty)
                        target.Filters.Add(New SearchFilterClause(canonicalKey, normalizedValues, token.IsNegated, prefix & token.RawText))
                    End If
                    Return
                End If
            End If

            ' Not a recognized filter clause: treat as free-text term
            Dim text = Unquote(token.RawText)
            If Not String.IsNullOrEmpty(text) Then
                target.FreeTextTerms.Add(New SearchTerm(text, token.IsNegated))
            End If
        End Sub

        Private Shared Function FindUnquotedChar(text As String, targetChar As Char) As Integer
            Dim inQuotes = False
            For i = 0 To text.Length - 1
                Dim ch = text(i)
                If ch = """"c Then
                    inQuotes = Not inQuotes
                ElseIf ch = "\"c AndAlso inQuotes AndAlso i + 1 < text.Length AndAlso (text(i + 1) = """"c OrElse text(i + 1) = "\"c) Then
                    i += 1
                ElseIf ch = targetChar AndAlso Not inQuotes Then
                    Return i
                End If
            Next
            Return -1
        End Function

        Private Shared Function SplitUnquotedCommas(text As String) As List(Of String)
            Dim parts As New List(Of String)()
            If String.IsNullOrEmpty(text) Then
                Return parts
            End If

            Dim inQuotes = False
            Dim segmentStart = 0
            For i = 0 To text.Length - 1
                Dim ch = text(i)
                If ch = """"c Then
                    inQuotes = Not inQuotes
                ElseIf ch = "\"c AndAlso inQuotes AndAlso i + 1 < text.Length AndAlso (text(i + 1) = """"c OrElse text(i + 1) = "\"c) Then
                    i += 1
                ElseIf ch = ","c AndAlso Not inQuotes Then
                    parts.Add(text.Substring(segmentStart, i - segmentStart))
                    segmentStart = i + 1
                End If
            Next
            parts.Add(text.Substring(segmentStart))
            Return parts
        End Function

        Private Shared Function Unquote(text As String) As String
            If String.IsNullOrEmpty(text) Then
                Return String.Empty
            End If

            Dim sb As New StringBuilder(text.Length)
            Dim inQuotes = False
            For i = 0 To text.Length - 1
                Dim ch = text(i)
                If ch = """"c Then
                    inQuotes = Not inQuotes
                ElseIf ch = "\"c AndAlso inQuotes AndAlso i + 1 < text.Length AndAlso (text(i + 1) = """"c OrElse text(i + 1) = "\"c) Then
                    sb.Append(text(i + 1))
                    i += 1
                Else
                    sb.Append(ch)
                End If
            Next
            Return sb.ToString().Trim()
        End Function

        Private Shared Function MatchesFreeText(entry As FontEntry, term As String) As Boolean
            If String.IsNullOrEmpty(term) Then
                Return True
            End If

            If ContainsIgnoreCase(entry.DisplayName, term) Then Return True
            If ContainsIgnoreCase(entry.FamilyName, term) Then Return True

            If entry.Metadata IsNot Nothing Then
                If ContainsIgnoreCase(entry.Metadata.Designer, term) Then Return True
                If ContainsIgnoreCase(entry.Metadata.Manufacturer, term) Then Return True
                If ContainsIgnoreCase(entry.Metadata.PostScriptName, term) Then Return True
            End If

            Return False
        End Function

        Private Shared Function MatchesFilterValue(entry As FontEntry, canonicalKey As String, normalizedValue As String) As Boolean
            Select Case canonicalKey
                Case "type"
                    If String.Equals(normalizedValue, "italic", StringComparison.OrdinalIgnoreCase) Then
                        Return entry.IsItalic OrElse entry.IsOblique OrElse (entry.Categories IsNot Nothing AndAlso entry.Categories.Contains("italic"))
                    End If
                    If String.Equals(normalizedValue, "symbol", StringComparison.OrdinalIgnoreCase) Then
                        Return entry.IsSymbolFont OrElse (entry.Categories IsNot Nothing AndAlso entry.Categories.Contains("symbol"))
                    End If
                    Return entry.Categories IsNot Nothing AndAlso entry.Categories.Contains(normalizedValue)

                Case "lang"
                    If entry.Languages Is Nothing Then
                        Return False
                    End If
                    If String.Equals(normalizedValue, "zh", StringComparison.OrdinalIgnoreCase) Then
                        Return entry.Languages.Contains("zh") OrElse
                               entry.Languages.Contains("zh-hant") OrElse
                               entry.Languages.Contains("zh-hans")
                    End If
                    Return entry.Languages.Contains(normalizedValue)

                Case "var"
                    If String.Equals(normalizedValue, "true", StringComparison.Ordinal) Then
                        Return entry.IsVariable
                    End If
                    If String.Equals(normalizedValue, "false", StringComparison.Ordinal) Then
                        Return Not entry.IsVariable
                    End If
                    Return False

                Case "format"
                    Return String.Equals(entry.Format, normalizedValue, StringComparison.OrdinalIgnoreCase)

                Case "feature"
                    If entry.TypographyFeatures Is Nothing OrElse entry.TypographyFeatures.Count = 0 Then
                        Return False
                    End If
                    For Each feat As String In entry.TypographyFeatures
                        If String.Equals(feat, normalizedValue, StringComparison.OrdinalIgnoreCase) Then
                            Return True
                        End If
                    Next
                    Return False

                Case "special"
                    Return MatchesSpecialCharacter(entry, normalizedValue)

                Case Else
                    Return False
            End Select
        End Function

        Private Shared Function MatchesSpecialCharacter(entry As FontEntry, normalizedValue As String) As Boolean
            If entry.SpecialCharacters Is Nothing OrElse entry.SpecialCharacters.Count = 0 Then
                Return False
            End If

            Select Case normalizedValue
                Case "emoji"
                    Return entry.SpecialCharacters.Any(Function(s) ContainsIgnoreCase(s, "emoji"))
                Case "color-emoji"
                    Return entry.SpecialCharacters.Any(Function(s) String.Equals(s, "Color Emoji", StringComparison.OrdinalIgnoreCase))
                Case "mono-emoji"
                    Return entry.SpecialCharacters.Any(Function(s) String.Equals(s, "Emoji (Mono)", StringComparison.OrdinalIgnoreCase))
                Case "nerd"
                    Return entry.SpecialCharacters.Any(Function(s) String.Equals(s, "Nerd Font", StringComparison.OrdinalIgnoreCase))
                Case "powerline"
                    Return entry.SpecialCharacters.Any(Function(s) String.Equals(s, "Powerline", StringComparison.OrdinalIgnoreCase))
                Case "math"
                    Return entry.SpecialCharacters.Any(Function(s) String.Equals(s, "Math Symbols", StringComparison.OrdinalIgnoreCase))
                Case "box"
                    Return entry.SpecialCharacters.Any(Function(s) String.Equals(s, "Box Drawing", StringComparison.OrdinalIgnoreCase))
                Case Else
                    Return entry.SpecialCharacters.Any(Function(s) ContainsIgnoreCase(s, normalizedValue))
            End Select
        End Function

        Private Shared Function ContainsIgnoreCase(source As String, value As String) As Boolean
            If String.IsNullOrEmpty(source) OrElse String.IsNullOrEmpty(value) Then
                Return False
            End If
            Return source.IndexOf(value, StringComparison.OrdinalIgnoreCase) >= 0
        End Function

        Private Shared Function BuildFilterDefinitions() As IReadOnlyList(Of SearchFilterDefinition)
            Return New List(Of SearchFilterDefinition)() From {
                New SearchFilterDefinition(
                    key:="type",
                    description:="Filter by font classification or posture.",
                    aliases:=Array.Empty(Of String)(),
                    values:={"mono", "serif", "sans", "script", "display", "symbol", "italic"},
                    valueAliases:=New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase) From {
                        {"monospace", "mono"},
                        {"sans-serif", "sans"},
                        {"oblique", "italic"}
                    },
                    examples:={"type:mono", "type:sans,serif", "-type:italic"}
                ),
                New SearchFilterDefinition(
                    key:="lang",
                    description:="Filter by supported language or script coverage.",
                    aliases:={"language"},
                    values:={"zh", "zh-hant", "zh-hans", "ja", "ko", "en", "cyrillic", "greek", "arabic"},
                    valueAliases:=New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase) From {
                        {"tc", "zh-hant"},
                        {"tw", "zh-hant"},
                        {"hk", "zh-hant"},
                        {"sc", "zh-hans"},
                        {"cn", "zh-hans"}
                    },
                    examples:={"lang:zh-hant", "lang:tc,ja", "lang:en -lang:zh"}
                ),
                New SearchFilterDefinition(
                    key:="var",
                    description:="Filter by Variable Font support (OpenType fvar table).",
                    aliases:={"variable"},
                    values:={"true", "false"},
                    valueAliases:=New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase) From {
                        {"vf", "true"},
                        {"static", "false"}
                    },
                    examples:={"var:true", "var:false"}
                ),
                New SearchFilterDefinition(
                    key:="format",
                    description:="Filter by font file format.",
                    aliases:={"fmt"},
                    values:={"ttf", "otf", "ttc", "otc"},
                    examples:={"format:otf", "format:ttf,ttc"}
                ),
                New SearchFilterDefinition(
                    key:="feature",
                    description:="Filter by OpenType GSUB/GPOS typography feature tag.",
                    aliases:={"feat"},
                    values:={"liga", "calt", "smcp", "zero", "kern"},
                    examples:={"feature:liga", "feat:calt,zero"}
                ),
                New SearchFilterDefinition(
                    key:="special",
                    description:="Filter by detected special symbol or glyph sets.",
                    aliases:={"has"},
                    values:={"emoji", "color-emoji", "mono-emoji", "nerd", "powerline", "math", "box"},
                    valueAliases:=New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase) From {
                        {"nerd-font", "nerd"},
                        {"math-symbols", "math"},
                        {"box-drawing", "box"}
                    },
                    examples:={"special:emoji", "has:nerd,powerline", "special:color-emoji"}
                )
            }
        End Function

    End Class

End Namespace

