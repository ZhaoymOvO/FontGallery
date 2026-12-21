Option Strict On
Option Explicit On

Imports System.Linq
Imports System.Text
Imports System.Threading
Imports System.Threading.Tasks
Imports FontGallery.Models
Imports FontGallery.Services

Public Class mainWindow

    Private ReadOnly _discoveryService As New FontDiscoveryService()
    Private ReadOnly _previewFontCache As New FontRenderCache(16)
    Private _allFonts As New List(Of FontEntry)()
    Private _searchDebounceTimer As System.Windows.Forms.Timer
    Private _loadCts As CancellationTokenSource
    Private _helpPanel As searchHelpPanel
    Private _isUpdatingList As Boolean
    Private _loadingOverlay As Panel
    Private _loadingStatusLabel As Label
    Private _loadingTitleFont As Font
    Private _suggestionPopup As Controls.SearchSuggestionPopup
    Private _suppressSuggestionRefresh As Boolean

    Private Shared ReadOnly LanguageDisplayNames As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase) From {
        {"en", "English"},
        {"zh", "Chinese"},
        {"zh-hant", "Chinese (Traditional)"},
        {"zh-hans", "Chinese (Simplified)"},
        {"ja", "Japanese"},
        {"ko", "Korean"},
        {"cyrillic", "Cyrillic"},
        {"greek", "Greek"},
        {"arabic", "Arabic"}
    }

    Private Async Sub mainWindow_Load(sender As Object, e As EventArgs) Handles MyBase.Load
        LoadWindowIcon()
        AlignHeaderControls()
        InitializeSearchDebounceTimer()
        InitializeSuggestionPopup()
        InitializeLoadingOverlay()
        Await LoadFontsAsync()
    End Sub

    Private Sub LoadWindowIcon()
        Using stream = GetType(mainWindow).Assembly.GetManifestResourceStream("FontGallery.icon.ico")
            If stream IsNot Nothing Then
                Me.Icon = New Icon(stream)
            End If
        End Using
    End Sub

    Private Sub AlignHeaderControls()
        Dim boxTop = (headerPanel.ClientSize.Height - searchBox.Height) \ 2
        searchBox.Top = boxTop

        searchHelp.Top = searchBox.Top
        searchHelp.Height = searchBox.Height
        searchHelp.TextAlign = ContentAlignment.MiddleCenter

        Label1.Top = searchBox.Top + ((searchBox.Height - Label1.Height) \ 2)
    End Sub

    Private Sub headerPanel_Resize(sender As Object, e As EventArgs) Handles headerPanel.Resize
        AlignHeaderControls()
    End Sub

    Protected Overrides Sub OnDpiChanged(e As DpiChangedEventArgs)
        MyBase.OnDpiChanged(e)
        AlignHeaderControls()
    End Sub

    Private Sub InitializeSuggestionPopup()
        _suggestionPopup = New Controls.SearchSuggestionPopup()
        AddHandler _suggestionPopup.SuggestionAccepted, AddressOf SuggestionPopup_SuggestionAccepted
        Controls.Add(_suggestionPopup)
    End Sub

    Private Sub InitializeLoadingOverlay()
        _loadingTitleFont = New Font(Font.FontFamily, 11.0F, FontStyle.Bold)

        _loadingOverlay = New Panel() With {
            .Dock = DockStyle.Fill,
            .BackColor = SystemColors.Window,
            .Visible = False
        }

        Dim centerTable As New TableLayoutPanel() With {
            .Dock = DockStyle.Fill,
            .ColumnCount = 1,
            .RowCount = 3,
            .BackColor = Color.Transparent
        }
        centerTable.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100.0F))
        centerTable.RowStyles.Add(New RowStyle(SizeType.Percent, 45.0F))
        centerTable.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        centerTable.RowStyles.Add(New RowStyle(SizeType.Percent, 55.0F))

        Dim contentStack As New FlowLayoutPanel() With {
            .AutoSize = True,
            .AutoSizeMode = AutoSizeMode.GrowAndShrink,
            .FlowDirection = FlowDirection.TopDown,
            .WrapContents = False,
            .Anchor = AnchorStyles.None,
            .Padding = New Padding(12)
        }

        Dim titleLabel As New Label() With {
            .AutoSize = True,
            .Font = _loadingTitleFont,
            .Text = "Scanning installed fonts...",
            .Anchor = AnchorStyles.None,
            .TextAlign = ContentAlignment.MiddleCenter,
            .Margin = New Padding(0, 0, 0, 10)
        }

        Dim progressBar As New ProgressBar() With {
            .Style = ProgressBarStyle.Marquee,
            .MarqueeAnimationSpeed = 25,
            .Size = New Size(280, 18),
            .Anchor = AnchorStyles.None,
            .Margin = New Padding(0, 0, 0, 8)
        }

        _loadingStatusLabel = New Label() With {
            .AutoSize = True,
            .ForeColor = SystemColors.GrayText,
            .Text = "Reading OpenType metadata and language coverage...",
            .Anchor = AnchorStyles.None,
            .TextAlign = ContentAlignment.MiddleCenter
        }

        contentStack.Controls.Add(titleLabel)
        contentStack.Controls.Add(progressBar)
        contentStack.Controls.Add(_loadingStatusLabel)
        centerTable.Controls.Add(contentStack, 0, 1)
        _loadingOverlay.Controls.Add(centerTable)

        Controls.Add(_loadingOverlay)
        _loadingOverlay.BringToFront()
    End Sub

    Private Sub InitializeSearchDebounceTimer()
        _searchDebounceTimer = New System.Windows.Forms.Timer() With {
            .Interval = 150
        }
        AddHandler _searchDebounceTimer.Tick, AddressOf SearchDebounceTimer_Tick
    End Sub

    Private Async Function LoadFontsAsync() As Task
        _loadCts?.Cancel()
        _loadCts?.Dispose()
        _loadCts = New CancellationTokenSource()
        Dim token = _loadCts.Token

        Text = "FontGallery - Loading fonts..."
        searchBox.Enabled = False
        searchHelp.Enabled = False
        If _loadingStatusLabel IsNot Nothing Then
            _loadingStatusLabel.Text = "Reading OpenType metadata and language coverage..."
        End If
        If _loadingOverlay IsNot Nothing Then
            _loadingOverlay.Visible = True
            _loadingOverlay.BringToFront()
        End If

        Dim progress As IProgress(Of Integer) = New Progress(Of Integer)(
            Sub(count As Integer)
                If Not IsDisposed AndAlso _loadingStatusLabel IsNot Nothing Then
                    _loadingStatusLabel.Text = $"Indexed {count:N0} fonts..."
                End If
            End Sub
        )

        Try
            Dim discovered = Await _discoveryService.DiscoverFontsAsync(token, progress)
            If IsDisposed OrElse token.IsCancellationRequested Then
                Return
            End If

            _allFonts = discovered
            ApplySearchFilter()
        Catch ex As OperationCanceledException
            ' Form closed or load restarted
        Catch ex As Exception
            If Not IsDisposed Then
                Text = "FontGallery - Error loading fonts"
                MessageBox.Show(Me, $"Failed to load system fonts:{Environment.NewLine}{ex.Message}", "FontGallery", MessageBoxButtons.OK, MessageBoxIcon.Error)
            End If
        Finally
            If Not IsDisposed Then
                If _loadingOverlay IsNot Nothing Then
                    _loadingOverlay.Visible = False
                End If
                searchBox.Enabled = True
                searchHelp.Enabled = True
            End If
        End Try
    End Function

    Private Sub searchBox_TextChanged(sender As Object, e As EventArgs) Handles searchBox.TextChanged
        If _searchDebounceTimer IsNot Nothing Then
            _searchDebounceTimer.Stop()
            _searchDebounceTimer.Start()
        End If

        If Not _suppressSuggestionRefresh AndAlso searchBox.Focused Then
            RefreshSuggestions(forceShowEmpty:=False)
        End If
    End Sub

    Private Sub searchBox_KeyDown(sender As Object, e As KeyEventArgs) Handles searchBox.KeyDown
        If e.Control AndAlso e.KeyCode = Keys.Space Then
            RefreshSuggestions(forceShowEmpty:=True)
            e.SuppressKeyPress = True
            e.Handled = True
            Return
        End If

        If _suggestionPopup Is Nothing OrElse Not _suggestionPopup.Visible Then
            Return
        End If

        Select Case e.KeyCode
            Case Keys.Down
                _suggestionPopup.MoveSelection(1)
                e.SuppressKeyPress = True
                e.Handled = True

            Case Keys.Up
                _suggestionPopup.MoveSelection(-1)
                e.SuppressKeyPress = True
                e.Handled = True

            Case Keys.Tab, Keys.Enter
                Dim selected = _suggestionPopup.GetSelectedSuggestion()
                If selected IsNot Nothing Then
                    AcceptSuggestion(selected)
                    e.SuppressKeyPress = True
                    e.Handled = True
                End If

            Case Keys.Escape
                _suggestionPopup.HidePopup()
                e.SuppressKeyPress = True
                e.Handled = True
        End Select
    End Sub

    Private Sub searchBox_Leave(sender As Object, e As EventArgs) Handles searchBox.Leave
        If _suggestionPopup Is Nothing OrElse Not _suggestionPopup.Visible Then
            Return
        End If

        BeginInvoke(
            Sub()
                If Not IsDisposed AndAlso _suggestionPopup IsNot Nothing AndAlso Not _suggestionPopup.ContainsFocusOrSelf() AndAlso Not searchBox.Focused Then
                    _suggestionPopup.HidePopup()
                End If
            End Sub
        )
    End Sub

    Private Sub mainWindow_Resize(sender As Object, e As EventArgs) Handles MyBase.Resize
        If _suggestionPopup IsNot Nothing AndAlso _suggestionPopup.Visible Then
            _suggestionPopup.PositionUnder(searchBox)
        End If
    End Sub

    Private Sub RefreshSuggestions(forceShowEmpty As Boolean)
        If _suggestionPopup Is Nothing Then
            Return
        End If

        Dim text = searchBox.Text
        If String.IsNullOrWhiteSpace(text) AndAlso Not forceShowEmpty Then
            _suggestionPopup.HidePopup()
            Return
        End If

        Dim suggestions = FontSearchEngine.GetSuggestions(text, searchBox.SelectionStart, _allFonts)
        If suggestions.Count = 0 Then
            _suggestionPopup.HidePopup()
            Return
        End If

        _suggestionPopup.ShowSuggestions(suggestions, searchBox)
    End Sub

    Private Sub SuggestionPopup_SuggestionAccepted(sender As Object, suggestion As SearchSuggestion)
        AcceptSuggestion(suggestion)
    End Sub

    Private Sub AcceptSuggestion(suggestion As SearchSuggestion)
        If suggestion Is Nothing Then
            Return
        End If

        Dim currentText = searchBox.Text
        Dim startIdx = Math.Max(0, Math.Min(suggestion.ReplaceStart, currentText.Length))
        Dim replaceLen = Math.Max(0, Math.Min(suggestion.ReplaceLength, currentText.Length - startIdx))
        Dim updatedText = currentText.Substring(0, startIdx) & suggestion.InsertText & currentText.Substring(startIdx + replaceLen)
        Dim newCaret = startIdx + suggestion.InsertText.Length

        _suppressSuggestionRefresh = True
        Try
            searchBox.Text = updatedText
            searchBox.SelectionStart = Math.Max(0, Math.Min(newCaret, searchBox.Text.Length))
            searchBox.SelectionLength = 0
        Finally
            _suppressSuggestionRefresh = False
        End Try

        searchBox.Focus()

        If suggestion.KeepPopupOpen Then
            RefreshSuggestions(forceShowEmpty:=True)
        Else
            _suggestionPopup?.HidePopup()
        End If
    End Sub

    Private Sub SearchDebounceTimer_Tick(sender As Object, e As EventArgs)
        _searchDebounceTimer.Stop()
        ApplySearchFilter()
    End Sub

    Private Sub ApplySearchFilter()
        Dim rawQuery = searchBox.Text
        Dim filtered = FontSearchEngine.Filter(_allFonts, rawQuery)

        If String.IsNullOrWhiteSpace(rawQuery) Then
            Text = $"FontGallery ({_allFonts.Count} fonts)"
        Else
            Text = $"FontGallery ({filtered.Count} / {_allFonts.Count} fonts)"
        End If

        ApplyFontList(filtered)
    End Sub

    Private Sub ApplyFontList(items As List(Of FontEntry))
        _isUpdatingList = True
        Try
            fontList.BeginUpdate()
            Try
                fontList.Items.Clear()
                If items.Count > 0 Then
                    fontList.Items.AddRange(items.Cast(Of Object)().ToArray())
                End If
            Finally
                fontList.EndUpdate()
            End Try

            If fontList.Items.Count > 0 Then
                fontList.SelectedIndex = 0
                UpdateSelectionDetails(TryCast(fontList.SelectedItem, FontEntry))
            Else
                UpdateSelectionDetails(Nothing)
            End If
        Finally
            _isUpdatingList = False
        End Try
    End Sub

    Private Sub fontList_SelectedIndexChanged(sender As Object, e As EventArgs) Handles fontList.SelectedIndexChanged
        If _isUpdatingList Then
            Return
        End If
        UpdateSelectionDetails(TryCast(fontList.SelectedItem, FontEntry))
    End Sub

    Private Sub UpdateSelectionDetails(entry As FontEntry)
        ' Always preserve user-typed preview text
        If entry Is Nothing Then
            fontPreviewBox.Font = _previewFontCache.GetFallbackFont(16.0F)
            fontAttributionsList.Clear()
            Return
        End If

        fontPreviewBox.Font = _previewFontCache.GetFont(entry, 16.0F)

        Dim sections As New List(Of Controls.AttributeSection)()

        ' Identity
        Dim identity As New Controls.AttributeSection("Identity")
        AddEntry(identity, "Family Name", entry.FamilyName, allowEmpty:=True)
        AddEntry(identity, "Full Name", entry.Metadata.FullName, allowEmpty:=True)
        AddEntry(identity, "PostScript Name", entry.Metadata.PostScriptName)
        sections.Add(identity)

        ' Characteristics
        Dim characteristics As New Controls.AttributeSection("Characteristics")
        AddEntry(characteristics, "Weight", entry.FormatWeightDisplay(), allowEmpty:=True)
        If entry.IsVariable AndAlso entry.VariableAxes.Count > 0 Then
            Dim axesSummary = String.Join(Environment.NewLine, entry.VariableAxes.Select(Function(a) a.ToString()))
            AddEntry(characteristics, "Variable Axes", axesSummary)
        End If
        AddEntry(characteristics, "Type", entry.FormatTypeDisplay(), allowEmpty:=True)
        AddEntry(characteristics, "Languages", FormatLanguages(entry.Languages))
        If entry.SpecialCharacters.Count > 0 Then
            AddEntry(characteristics, "Special Characters", String.Join(", ", entry.SpecialCharacters))
        End If
        sections.Add(characteristics)

        ' Typography
        If entry.TypographyFeatures.Count > 0 Then
            Dim typography As New Controls.AttributeSection("Typography")
            AddEntry(typography, "Typography Features", FormatTypographyFeatures(entry.TypographyFeatures))
            sections.Add(typography)
        End If

        ' File & Legal
        Dim fileAndLegal As New Controls.AttributeSection("File & Legal")
        AddEntry(fileAndLegal, "Format", entry.Format.ToUpperInvariant(), allowEmpty:=True)
        AddEntry(fileAndLegal, "File Path", entry.FilePath, allowEmpty:=True)
        AddEntry(fileAndLegal, "Glyph Count", entry.Metadata.GlyphCount.ToString("N0"), allowEmpty:=True)
        AddEntry(fileAndLegal, "Version", entry.Metadata.Version)
        AddEntry(fileAndLegal, "Designer", entry.Metadata.Designer)
        AddEntry(fileAndLegal, "Manufacturer", entry.Metadata.Manufacturer)
        AddEntry(fileAndLegal, "Copyright", entry.Metadata.Copyright)
        AddEntry(fileAndLegal, "License", entry.Metadata.LicenseDescription)
        sections.Add(fileAndLegal)

        fontAttributionsList.SetSections(sections)
    End Sub

    Private Shared Sub AddEntry(section As Controls.AttributeSection, attributeName As String, value As String, Optional allowEmpty As Boolean = False)
        If allowEmpty OrElse Not String.IsNullOrWhiteSpace(value) Then
            section.Entries.Add(New Controls.AttributeEntry(attributeName, If(value, String.Empty)))
        End If
    End Sub

    Private Shared Function FormatLanguages(languages As HashSet(Of String)) As String
        If languages Is Nothing OrElse languages.Count = 0 Then
            Return String.Empty
        End If

        Dim hasSpecificZh = languages.Contains("zh-hant") OrElse languages.Contains("zh-hans")
        Dim displayList As New List(Of String)()

        For Each langCode As String In languages.OrderBy(Function(c) c, StringComparer.OrdinalIgnoreCase)
            If hasSpecificZh AndAlso String.Equals(langCode, "zh", StringComparison.OrdinalIgnoreCase) Then
                Continue For
            End If

            Dim friendlyName As String = Nothing
            If LanguageDisplayNames.TryGetValue(langCode, friendlyName) Then
                displayList.Add(friendlyName)
            Else
                displayList.Add(langCode)
            End If
        Next

        Return String.Join(", ", displayList)
    End Function

    Private Shared Function FormatTypographyFeatures(features As List(Of String)) As String
        Dim parts As New List(Of String)(features.Count)
        For Each tag As String In features
            Dim displayName As String = Nothing
            If OpenTypeMetadataReader.FeatureDisplayNames.TryGetValue(tag, displayName) Then
                parts.Add($"{tag} ({displayName})")
            Else
                parts.Add(tag)
            End If
        Next
        Return String.Join(", ", parts)
    End Function

    Private Sub searchHelp_Click(sender As Object, e As EventArgs) Handles searchHelp.Click
        ' Reuse existing window instead of opening duplicates.
        If _helpPanel Is Nothing OrElse _helpPanel.IsDisposed Then
            _helpPanel = New searchHelpPanel()
            AddHandler _helpPanel.ExampleQuerySelected, AddressOf HelpPanel_ExampleQuerySelected
            _helpPanel.Show(Me)
        Else
            _helpPanel.BringToFront()
            _helpPanel.Focus()
        End If
    End Sub

    Private Sub HelpPanel_ExampleQuerySelected(sender As Object, queryFragment As String)
        If String.IsNullOrWhiteSpace(queryFragment) Then
            Return
        End If

        Dim currentText = searchBox.Text.Trim()
        If String.IsNullOrEmpty(currentText) Then
            searchBox.Text = queryFragment
        Else
            searchBox.Text = $"{currentText} {queryFragment}"
        End If

        searchBox.Focus()
        searchBox.SelectionStart = searchBox.Text.Length
        searchBox.SelectionLength = 0
    End Sub

    Protected Overrides Sub OnFormClosed(e As FormClosedEventArgs)
        If _helpPanel IsNot Nothing AndAlso Not _helpPanel.IsDisposed Then
            RemoveHandler _helpPanel.ExampleQuerySelected, AddressOf HelpPanel_ExampleQuerySelected
        End If

        If _loadCts IsNot Nothing Then
            _loadCts.Cancel()
            _loadCts.Dispose()
            _loadCts = Nothing
        End If

        If _searchDebounceTimer IsNot Nothing Then
            _searchDebounceTimer.Stop()
            _searchDebounceTimer.Dispose()
            _searchDebounceTimer = Nothing
        End If

        If _loadingTitleFont IsNot Nothing Then
            _loadingTitleFont.Dispose()
            _loadingTitleFont = Nothing
        End If

        _previewFontCache.Dispose()
        MyBase.OnFormClosed(e)
    End Sub

End Class
