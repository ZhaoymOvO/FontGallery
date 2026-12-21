Option Strict On
Option Explicit On

Namespace Models

    ''' <summary>
    ''' Represents a single free-text search term (optionally negated).
    ''' </summary>
    Public Class SearchTerm

        Public Sub New()
        End Sub

        Public Sub New(text As String, Optional isNegated As Boolean = False)
            Me.Text = If(text, String.Empty)
            Me.IsNegated = isNegated
        End Sub

        Public Property Text As String = String.Empty
        Public Property IsNegated As Boolean

    End Class

    ''' <summary>
    ''' Represents a structured filter clause (e.g., "lang:zh-hant,ja" or "-type:italic").
    ''' Values within a single clause are evaluated with OR semantics; negation inverts the clause.
    ''' </summary>
    Public Class SearchFilterClause

        Public Sub New()
        End Sub

        Public Sub New(key As String, values As IEnumerable(Of String), Optional isNegated As Boolean = False, Optional rawToken As String = "")
            Me.Key = If(key, String.Empty)
            If values IsNot Nothing Then
                Me.Values.AddRange(values)
            End If
            Me.IsNegated = isNegated
            Me.RawToken = If(rawToken, String.Empty)
        End Sub

        Public Property Key As String = String.Empty
        Public Property Values As New List(Of String)()
        Public Property IsNegated As Boolean
        Public Property RawToken As String = String.Empty

    End Class

    ''' <summary>
    ''' Represents a parsed search query combining free-text terms and structured filter clauses.
    ''' </summary>
    Public Class SearchQuery

        Public Property RawQuery As String = String.Empty
        Public Property FreeTextTerms As New List(Of SearchTerm)()
        Public Property Filters As New List(Of SearchFilterClause)()

        Public ReadOnly Property IsEmpty As Boolean
            Get
                Return FreeTextTerms.Count = 0 AndAlso Filters.Count = 0
            End Get
        End Property

    End Class

    ''' <summary>
    ''' Describes a supported search filter key, its aliases, values, and examples.
    ''' Serves as the single source of truth for searchHelpPanel.
    ''' </summary>
    Public Class SearchFilterDefinition

        Public Sub New(
            key As String,
            description As String,
            Optional aliases As IEnumerable(Of String) = Nothing,
            Optional values As IEnumerable(Of String) = Nothing,
            Optional valueAliases As IDictionary(Of String, String) = Nothing,
            Optional examples As IEnumerable(Of String) = Nothing
        )
            Me.Key = If(key, String.Empty)
            Me.Description = If(description, String.Empty)
            Me.Aliases = If(aliases IsNot Nothing, New List(Of String)(aliases), New List(Of String)())
            Me.Values = If(values IsNot Nothing, New List(Of String)(values), New List(Of String)())
            Me.ValueAliases = If(
                valueAliases IsNot Nothing,
                New Dictionary(Of String, String)(valueAliases, StringComparer.OrdinalIgnoreCase),
                New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
            )
            Me.Examples = If(examples IsNot Nothing, New List(Of String)(examples), New List(Of String)())
        End Sub

        Public Property Key As String
        Public Property Description As String
        Public Property Aliases As IReadOnlyList(Of String)
        Public Property Values As IReadOnlyList(Of String)
        Public Property ValueAliases As IReadOnlyDictionary(Of String, String)
        Public Property Examples As IReadOnlyList(Of String)

    End Class

    ''' <summary>
    ''' Represents a single autocomplete suggestion for searchBox.
    ''' </summary>
    Public Class SearchSuggestion

        Public Sub New(
            displayText As String,
            insertText As String,
            hint As String,
            replaceStart As Integer,
            replaceLength As Integer,
            Optional keepPopupOpen As Boolean = False
        )
            Me.DisplayText = If(displayText, String.Empty)
            Me.InsertText = If(insertText, String.Empty)
            Me.Hint = If(hint, String.Empty)
            Me.ReplaceStart = replaceStart
            Me.ReplaceLength = replaceLength
            Me.KeepPopupOpen = keepPopupOpen
        End Sub

        Public Property DisplayText As String
        Public Property InsertText As String
        Public Property Hint As String
        Public Property ReplaceStart As Integer
        Public Property ReplaceLength As Integer
        Public Property KeepPopupOpen As Boolean

        Public Overrides Function ToString() As String
            Return DisplayText
        End Function

    End Class

End Namespace

