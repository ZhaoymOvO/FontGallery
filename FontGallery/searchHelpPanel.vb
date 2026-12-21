Option Strict On
Option Explicit On

Imports System.Drawing
Imports System.Linq
Imports System.Windows.Forms
Imports FontGallery.Models
Imports FontGallery.Services

Public Class searchHelpPanel

    ''' <summary>
    ''' Raised when the user clicks an example query chip to insert it into the search box.
    ''' </summary>
    Public Event ExampleQuerySelected(sender As Object, queryFragment As String)

    Private _cardsPanel As FlowLayoutPanel
    Private _syntaxLabel As Label
    Private _titleFont As Font
    Private _keyFont As Font
    Private _isInitialized As Boolean

    Private Sub searchHelpPanel_Load(sender As Object, e As EventArgs) Handles MyBase.Load
        If _isInitialized Then
            Return
        End If
        _isInitialized = True
        BuildHelpUi()
    End Sub

    Private Sub BuildHelpUi()
        SuspendLayout()
        Try
            Controls.Clear()

            _titleFont = New Font(Font.FontFamily, 11.0F, FontStyle.Bold)
            _keyFont = New Font(Font.FontFamily, 9.5F, FontStyle.Bold)

            Dim headerPanel As New Panel() With {
                .Dock = DockStyle.Top,
                .AutoSize = True,
                .AutoSizeMode = AutoSizeMode.GrowAndShrink,
                .Padding = New Padding(14, 12, 14, 10),
                .BackColor = SystemColors.Window
            }

            Dim titleLabel As New Label() With {
                .AutoSize = True,
                .Dock = DockStyle.Top,
                .Font = _titleFont,
                .Text = "Search Syntax Guide",
                .Margin = New Padding(0, 0, 0, 4)
            }

            _syntaxLabel = New Label() With {
                .AutoSize = True,
                .Dock = DockStyle.Top,
                .ForeColor = SystemColors.GrayText,
                .MaximumSize = New Size(Math.Max(300, ClientSize.Width - 32), 0),
                .Text = "Combine free text with filters: key:value  |  -key:value (exclude)  |  key:v1,v2 (OR)  |  ""quoted phrase""" &
                        Environment.NewLine & "Click any example below to append it to the search box.",
                .Padding = New Padding(0, 4, 0, 0)
            }

            headerPanel.Controls.Add(_syntaxLabel)
            headerPanel.Controls.Add(titleLabel)

            Dim separator As New Panel() With {
                .Dock = DockStyle.Top,
                .Height = 1,
                .BackColor = SystemColors.ControlLight
            }

            _cardsPanel = New FlowLayoutPanel() With {
                .Dock = DockStyle.Fill,
                .AutoScroll = True,
                .AutoScrollMargin = New Size(0, 16),
                .FlowDirection = FlowDirection.TopDown,
                .WrapContents = False,
                .Padding = New Padding(12, 10, 8, 12),
                .BackColor = SystemColors.ControlLightLight
            }
            AddHandler _cardsPanel.Resize, AddressOf CardsPanel_Resize

            Dim definitions = FontSearchEngine.GetFilterDefinitions()
            Dim cardWidth = GetTargetCardWidth()

            For Each def As SearchFilterDefinition In definitions
                _cardsPanel.Controls.Add(CreateFilterCard(def, cardWidth))
            Next

            Controls.Add(_cardsPanel)
            Controls.Add(separator)
            Controls.Add(headerPanel)
        Finally
            ResumeLayout(True)
        End Try

        CardsPanel_Resize(Me, EventArgs.Empty)
    End Sub

    Private Function GetTargetCardWidth() As Integer
        If _cardsPanel IsNot Nothing AndAlso _cardsPanel.ClientSize.Width > 0 Then
            Dim reservedScrollbar = If(_cardsPanel.VerticalScroll.Visible, 0, SystemInformation.VerticalScrollBarWidth)
            Return Math.Max(360, _cardsPanel.ClientSize.Width - _cardsPanel.Padding.Horizontal - reservedScrollbar - 2)
        End If
        Return Math.Max(360, ClientSize.Width - 20 - SystemInformation.VerticalScrollBarWidth - 2)
    End Function

    Private Sub CardsPanel_Resize(sender As Object, e As EventArgs)
        If _cardsPanel Is Nothing Then
            Return
        End If

        If _syntaxLabel IsNot Nothing Then
            _syntaxLabel.MaximumSize = New Size(Math.Max(300, ClientSize.Width - 32), 0)
        End If

        Dim cardWidth = GetTargetCardWidth()
        Dim innerMaxWidth = Math.Max(200, cardWidth - 28)

        _cardsPanel.SuspendLayout()
        Try
            For Each ctrl As Control In _cardsPanel.Controls
                Dim card = TryCast(ctrl, FlowLayoutPanel)
                If card Is Nothing Then
                    Continue For
                End If

                card.MinimumSize = New Size(cardWidth, 0)
                card.MaximumSize = New Size(cardWidth, 0)

                For Each child As Control In card.Controls
                    If TypeOf child Is Label Then
                        child.MaximumSize = New Size(innerMaxWidth, 0)
                    ElseIf TypeOf child Is FlowLayoutPanel Then
                        child.MaximumSize = New Size(innerMaxWidth, 0)
                    End If
                Next
            Next
        Finally
            _cardsPanel.ResumeLayout(True)
        End Try
    End Sub

    Private Function CreateFilterCard(def As SearchFilterDefinition, width As Integer) As FlowLayoutPanel
        Dim innerMaxWidth = Math.Max(200, width - 28)

        Dim card As New FlowLayoutPanel() With {
            .FlowDirection = FlowDirection.TopDown,
            .WrapContents = False,
            .AutoSize = True,
            .AutoSizeMode = AutoSizeMode.GrowAndShrink,
            .MinimumSize = New Size(width, 0),
            .MaximumSize = New Size(width, 0),
            .BackColor = SystemColors.Window,
            .BorderStyle = BorderStyle.FixedSingle,
            .Padding = New Padding(12, 10, 12, 10),
            .Margin = New Padding(0, 0, 0, 10)
        }

        ' Header: key + aliases
        Dim headerText = $"{def.Key}:"
        If def.Aliases IsNot Nothing AndAlso def.Aliases.Count > 0 Then
            headerText &= $"   (aliases: {String.Join(", ", def.Aliases.Select(Function(a) a & ":"))})"
        End If

        Dim keyLabel As New Label() With {
            .AutoSize = True,
            .MaximumSize = New Size(innerMaxWidth, 0),
            .Font = _keyFont,
            .ForeColor = Color.FromArgb(&H1A, &H56, &HDB),
            .Text = headerText,
            .Margin = New Padding(0, 0, 0, 3)
        }
        card.Controls.Add(keyLabel)

        ' Description
        Dim descLabel As New Label() With {
            .AutoSize = True,
            .MaximumSize = New Size(innerMaxWidth, 0),
            .Text = def.Description,
            .Margin = New Padding(0, 0, 0, 4)
        }
        card.Controls.Add(descLabel)

        ' Values
        If def.Values IsNot Nothing AndAlso def.Values.Count > 0 Then
            Dim valuesLabel As New Label() With {
                .AutoSize = True,
                .MaximumSize = New Size(innerMaxWidth, 0),
                .ForeColor = SystemColors.GrayText,
                .Text = $"Values: {String.Join(", ", def.Values)}",
                .Margin = New Padding(0, 0, 0, 2)
            }
            card.Controls.Add(valuesLabel)
        End If

        ' Value aliases
        If def.ValueAliases IsNot Nothing AndAlso def.ValueAliases.Count > 0 Then
            Dim aliasParts = def.ValueAliases.Select(Function(kvp) $"{kvp.Key}→{kvp.Value}")
            Dim aliasLabel As New Label() With {
                .AutoSize = True,
                .MaximumSize = New Size(innerMaxWidth, 0),
                .ForeColor = SystemColors.GrayText,
                .Text = $"Shortcuts: {String.Join(", ", aliasParts)}",
                .Margin = New Padding(0, 0, 0, 4)
            }
            card.Controls.Add(aliasLabel)
        End If

        ' Clickable examples
        If def.Examples IsNot Nothing AndAlso def.Examples.Count > 0 Then
            Dim examplesFlow As New FlowLayoutPanel() With {
                .AutoSize = True,
                .AutoSizeMode = AutoSizeMode.GrowAndShrink,
                .MaximumSize = New Size(innerMaxWidth, 0),
                .FlowDirection = FlowDirection.LeftToRight,
                .WrapContents = True,
                .Margin = New Padding(0, 3, 0, 0)
            }

            For Each example As String In def.Examples
                Dim chipText = example
                Dim chip As New Button() With {
                    .AutoSize = True,
                    .AutoSizeMode = AutoSizeMode.GrowAndShrink,
                    .FlatStyle = FlatStyle.Flat,
                    .BackColor = Color.FromArgb(&HE8, &HF0, &HFE),
                    .ForeColor = Color.FromArgb(&H1A, &H56, &HDB),
                    .Text = chipText,
                    .Cursor = Cursors.Hand,
                    .Margin = New Padding(0, 0, 6, 4),
                    .Padding = New Padding(6, 2, 6, 2)
                }
                chip.FlatAppearance.BorderColor = Color.FromArgb(&HC5, &HD9, &HF8)
                chip.FlatAppearance.BorderSize = 1
                AddHandler chip.Click, Sub() RaiseEvent ExampleQuerySelected(Me, chipText)
                examplesFlow.Controls.Add(chip)
            Next

            card.Controls.Add(examplesFlow)
        End If

        Return card
    End Function

    Protected Overrides Sub OnFormClosed(e As FormClosedEventArgs)
        If _titleFont IsNot Nothing Then
            _titleFont.Dispose()
            _titleFont = Nothing
        End If
        If _keyFont IsNot Nothing Then
            _keyFont.Dispose()
            _keyFont = Nothing
        End If
        MyBase.OnFormClosed(e)
    End Sub

End Class