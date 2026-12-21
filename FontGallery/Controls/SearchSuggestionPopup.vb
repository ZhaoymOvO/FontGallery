Option Strict On
Option Explicit On

Imports System.Drawing
Imports System.Windows.Forms
Imports FontGallery.Models

Namespace Controls

    ''' <summary>
    ''' Lightweight owner-drawn dropdown panel displaying SearchSuggestion items beneath searchBox.
    ''' </summary>
    Public Class SearchSuggestionPopup
        Inherits Panel

        Public Event SuggestionAccepted(sender As Object, suggestion As SearchSuggestion)

        Private Const MaxVisibleRows As Integer = 8
        Private ReadOnly _listBox As ListBox
        Private _items As IReadOnlyList(Of SearchSuggestion) = Array.Empty(Of SearchSuggestion)()

        Public Sub New()
            BorderStyle = BorderStyle.FixedSingle
            BackColor = SystemColors.Window
            Visible = False
            TabStop = False

            _listBox = New ListBox() With {
                .Dock = DockStyle.Fill,
                .BorderStyle = BorderStyle.None,
                .DrawMode = DrawMode.OwnerDrawFixed,
                .IntegralHeight = False,
                .TabStop = False,
                .BackColor = SystemColors.Window,
                .ForeColor = SystemColors.ControlText
            }
            UpdateScaledMetrics()

            AddHandler _listBox.DrawItem, AddressOf ListBox_DrawItem
            AddHandler _listBox.MouseMove, AddressOf ListBox_MouseMove
            AddHandler _listBox.MouseDown, AddressOf ListBox_MouseDown

            Controls.Add(_listBox)
        End Sub

        Protected Overrides Sub OnDpiChangedAfterParent(e As EventArgs)
            MyBase.OnDpiChangedAfterParent(e)
            UpdateScaledMetrics()
        End Sub

        Private Sub UpdateScaledMetrics()
            Dim dpi = If(DeviceDpi > 0, DeviceDpi, 96)
            Dim scale = CSng(dpi) / 96.0F
            _listBox.ItemHeight = Math.Max(22, CInt(Math.Round(26.0F * scale)))
        End Sub

        Public Sub ShowSuggestions(suggestions As IReadOnlyList(Of SearchSuggestion), anchorControl As Control)
            If suggestions Is Nothing OrElse suggestions.Count = 0 OrElse anchorControl Is Nothing OrElse Parent Is Nothing Then
                HidePopup()
                Return
            End If

            _items = suggestions
            _listBox.BeginUpdate()
            Try
                _listBox.Items.Clear()
                For Each item As SearchSuggestion In suggestions
                    _listBox.Items.Add(item)
                Next
                If _listBox.Items.Count > 0 Then
                    _listBox.SelectedIndex = 0
                End If
            Finally
                _listBox.EndUpdate()
            End Try

            PositionUnder(anchorControl)

            If Not Visible Then
                Visible = True
            End If
            BringToFront()
        End Sub

        Public Sub PositionUnder(anchorControl As Control)
            If anchorControl Is Nothing OrElse Parent Is Nothing Then
                Return
            End If

            Dim screenBottomLeft = anchorControl.PointToScreen(New Point(0, anchorControl.Height + 1))
            Dim clientLocation = Parent.PointToClient(screenBottomLeft)
            Dim visibleCount = Math.Min(MaxVisibleRows, Math.Max(1, _listBox.Items.Count))
            Dim desiredHeight = visibleCount * _listBox.ItemHeight + 2
            Dim desiredWidth = Math.Max(260, Math.Min(anchorControl.Width, Parent.ClientSize.Width - clientLocation.X - 4))

            Location = clientLocation
            Size = New Size(desiredWidth, desiredHeight)
        End Sub

        Public Sub HidePopup()
            If Visible Then
                Visible = False
            End If
        End Sub

        Public Sub MoveSelection(delta As Integer)
            If _listBox.Items.Count = 0 Then
                Return
            End If

            Dim nextIndex = _listBox.SelectedIndex + delta
            If nextIndex < 0 Then
                nextIndex = _listBox.Items.Count - 1
            ElseIf nextIndex >= _listBox.Items.Count Then
                nextIndex = 0
            End If
            _listBox.SelectedIndex = nextIndex
        End Sub

        Public Function GetSelectedSuggestion() As SearchSuggestion
            If _listBox.SelectedIndex < 0 OrElse _listBox.SelectedIndex >= _listBox.Items.Count Then
                Return Nothing
            End If
            Return TryCast(_listBox.Items(_listBox.SelectedIndex), SearchSuggestion)
        End Function

        Public Function ContainsFocusOrSelf() As Boolean
            Return Focused OrElse _listBox.Focused OrElse ContainsFocus
        End Function

        Private Sub ListBox_MouseMove(sender As Object, e As MouseEventArgs)
            Dim idx = _listBox.IndexFromPoint(e.Location)
            If idx >= 0 AndAlso idx < _listBox.Items.Count AndAlso idx <> _listBox.SelectedIndex Then
                _listBox.SelectedIndex = idx
            End If
        End Sub

        Private Sub ListBox_MouseDown(sender As Object, e As MouseEventArgs)
            If e.Button <> MouseButtons.Left Then
                Return
            End If
            Dim idx = _listBox.IndexFromPoint(e.Location)
            If idx >= 0 AndAlso idx < _listBox.Items.Count Then
                _listBox.SelectedIndex = idx
                Dim selected = TryCast(_listBox.Items(idx), SearchSuggestion)
                If selected IsNot Nothing Then
                    RaiseEvent SuggestionAccepted(Me, selected)
                End If
            End If
        End Sub

        Private Sub ListBox_DrawItem(sender As Object, e As DrawItemEventArgs)
            If e.Index < 0 OrElse e.Index >= _listBox.Items.Count Then
                Return
            End If

            Dim isSelected = (e.State And DrawItemState.Selected) = DrawItemState.Selected
            Dim bgColor = If(isSelected, SystemColors.Highlight, SystemColors.Window)
            Dim primaryColor = If(isSelected, SystemColors.HighlightText, SystemColors.ControlText)
            Dim hintColor = If(isSelected, Color.FromArgb(215, Color.White), SystemColors.GrayText)

            Using bgBrush As New SolidBrush(bgColor)
                e.Graphics.FillRectangle(bgBrush, e.Bounds)
            End Using

            Dim suggestion = TryCast(_listBox.Items(e.Index), SearchSuggestion)
            If suggestion Is Nothing Then
                Return
            End If

            Dim dpi = If(DeviceDpi > 0, DeviceDpi, 96)
            Dim scale = CSng(dpi) / 96.0F
            Dim padX = CInt(Math.Round(8.0F * scale))
            Dim gap = CInt(Math.Round(12.0F * scale))

            Dim contentRect As New Rectangle(e.Bounds.Left + padX, e.Bounds.Top, Math.Max(0, e.Bounds.Width - padX * 2), e.Bounds.Height)
            Dim leftFlags = TextFormatFlags.VerticalCenter Or TextFormatFlags.Left Or TextFormatFlags.SingleLine Or TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPrefix
            Dim rightFlags = TextFormatFlags.VerticalCenter Or TextFormatFlags.Right Or TextFormatFlags.SingleLine Or TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPrefix

            If String.IsNullOrEmpty(suggestion.Hint) Then
                TextRenderer.DrawText(e.Graphics, suggestion.DisplayText, Font, contentRect, primaryColor, leftFlags)
                Return
            End If

            Dim leftMeasured = TextRenderer.MeasureText(e.Graphics, suggestion.DisplayText, Font, contentRect.Size, leftFlags)
            Dim leftWidth = Math.Min(contentRect.Width, leftMeasured.Width + 4)
            Dim leftRect As New Rectangle(contentRect.Left, contentRect.Top, leftWidth, contentRect.Height)
            TextRenderer.DrawText(e.Graphics, suggestion.DisplayText, Font, leftRect, primaryColor, leftFlags)

            Dim hintLeft = leftRect.Right + gap
            Dim hintWidth = contentRect.Right - hintLeft
            If hintWidth > 30 Then
                Dim hintRect As New Rectangle(hintLeft, contentRect.Top, hintWidth, contentRect.Height)
                TextRenderer.DrawText(e.Graphics, suggestion.Hint, Font, hintRect, hintColor, rightFlags)
            End If
        End Sub

    End Class

End Namespace

