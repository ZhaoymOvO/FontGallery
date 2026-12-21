Option Strict On
Option Explicit On

Imports System.Drawing
Imports System.Linq
Imports System.Text
Imports System.Windows.Forms

Namespace Controls

    ''' <summary>
    ''' Represents a single attribute name/value pair displayed inside FontAttributesView.
    ''' </summary>
    Public Class AttributeEntry

        Public Sub New(name As String, value As String)
            Me.Name = If(name, String.Empty)
            Me.Value = If(value, String.Empty)
        End Sub

        Public Property Name As String
        Public Property Value As String

    End Class

    ''' <summary>
    ''' Represents a titled group of attribute entries displayed with ListViewGroup styling.
    ''' </summary>
    Public Class AttributeSection

        Public Sub New(title As String, Optional entries As IEnumerable(Of AttributeEntry) = Nothing)
            Me.Title = If(title, String.Empty)
            If entries IsNot Nothing Then
                Me.Entries.AddRange(entries)
            End If
        End Sub

        Public Property Title As String
        Public Property Entries As New List(Of AttributeEntry)()

    End Class

    ''' <summary>
    ''' Custom pixel-scrolling, native ListView-styled attribute viewer supporting multi-line
    ''' wrapping, smooth scrolling for arbitrarily tall rows (e.g. full licenses), and
    ''' default collapsing with clickable blue "click to expand" / "click to collapse" links.
    ''' </summary>
    Public Class FontAttributesView
        Inherits UserControl

        Private Const CollapseLengthThreshold As Integer = 220
        Private Const CollapseLineThreshold As Integer = 3
        Private Const CollapsedPreviewChars As Integer = 190
        Private Const ExpandText As String = "click to expand"
        Private Const CollapseText As String = "click to collapse"

        Private Shared ReadOnly HeaderBackColor As Color = Color.FromArgb(&HF9, &HF9, &HF9)
        Private Shared ReadOnly HeaderBottomBorderColor As Color = Color.FromArgb(&HD9, &HD9, &HD9)
        Private Shared ReadOnly HeaderDividerColor As Color = Color.FromArgb(&HE5, &HE5, &HE5)
        Private Shared ReadOnly GroupTitleColor As Color = Color.FromArgb(0, 51, 153)
        Private Shared ReadOnly GroupLineColor As Color = Color.FromArgb(215, 225, 240)
        Private Shared ReadOnly RowHoverColor As Color = Color.FromArgb(&HF5, &HF9, &HFF)
        Private Shared ReadOnly RowSelectedBackColor As Color = Color.FromArgb(&HCC, &HE8, &HFF)
        Private Shared ReadOnly RowSelectedBorderColor As Color = Color.FromArgb(&H99, &HD1, &HFF)
        Private Shared ReadOnly RowDividerColor As Color = Color.FromArgb(&HF0, &HF0, &HF0)
        Private Shared ReadOnly LinkColor As Color = Color.FromArgb(&H1A, &H56, &HDB)

        Private NotInheritable Class LayoutRow
            Public IsGroup As Boolean
            Public GroupTitle As String = String.Empty
            Public Name As String = String.Empty
            Public FullValue As String = String.Empty
            Public CollapsedValue As String = String.Empty
            Public DisplayValue As String = String.Empty
            Public IsCollapsible As Boolean
            Public IsExpanded As Boolean
            Public IsSelected As Boolean
            Public Bounds As Rectangle
            Public NameBounds As Rectangle
            Public ValueBounds As Rectangle
            Public ToggleLinkBounds As Rectangle
        End Class

        Private NotInheritable Class DoubleBufferedPanel
            Inherits Panel

            Public Sub New()
                DoubleBuffered = True
                SetStyle(ControlStyles.OptimizedDoubleBuffer Or ControlStyles.AllPaintingInWmPaint Or ControlStyles.UserPaint Or ControlStyles.ResizeRedraw, True)
            End Sub
        End Class

        Private ReadOnly _headerPanel As DoubleBufferedPanel
        Private ReadOnly _bodyPanel As DoubleBufferedPanel
        Private ReadOnly _contextMenu As ContextMenuStrip
        Private ReadOnly _rows As New List(Of LayoutRow)()

        Private _groupFont As Font
        Private _linkFont As Font
        Private _linkHoverFont As Font
        Private _attributeColumnWidth As Integer = 170
        Private _isResizingColumn As Boolean
        Private _hoveredRowIndex As Integer = -1
        Private _hoveredLinkRowIndex As Integer = -1
        Private _lastSelectedRowIndex As Integer = -1
        Private _totalContentHeight As Integer
        Private _lastBodyWidth As Integer

        Public Sub New()
            BackColor = SystemColors.Window
            BorderStyle = BorderStyle.None
            TabStop = True

            _attributeColumnWidth = ScaleInt(185)
            UpdateFonts()

            _headerPanel = New DoubleBufferedPanel() With {
                .Dock = DockStyle.Top,
                .Height = ScaleInt(26),
                .BackColor = HeaderBackColor
            }

            _bodyPanel = New DoubleBufferedPanel() With {
                .Dock = DockStyle.Fill,
                .AutoScroll = True,
                .BackColor = SystemColors.Window,
                .TabStop = True
            }

            _contextMenu = New ContextMenuStrip()
            Dim copyValueItem As New ToolStripMenuItem("Copy Value")
            AddHandler copyValueItem.Click, Sub() CopySelectedRows(includeAttributeName:=False)
            Dim copyRowItem As New ToolStripMenuItem("Copy Row")
            AddHandler copyRowItem.Click, Sub() CopySelectedRows(includeAttributeName:=True)
            _contextMenu.Items.Add(copyValueItem)
            _contextMenu.Items.Add(copyRowItem)
            _bodyPanel.ContextMenuStrip = _contextMenu

            AddHandler _headerPanel.Paint, AddressOf HeaderPanel_Paint
            AddHandler _headerPanel.MouseDown, AddressOf HeaderPanel_MouseDown
            AddHandler _headerPanel.MouseMove, AddressOf HeaderPanel_MouseMove
            AddHandler _headerPanel.MouseUp, AddressOf HeaderPanel_MouseUp
            AddHandler _headerPanel.MouseLeave, AddressOf HeaderPanel_MouseLeave

            AddHandler _bodyPanel.Paint, AddressOf BodyPanel_Paint
            AddHandler _bodyPanel.Resize, AddressOf BodyPanel_Resize
            AddHandler _bodyPanel.MouseDown, AddressOf BodyPanel_MouseDown
            AddHandler _bodyPanel.MouseMove, AddressOf BodyPanel_MouseMove
            AddHandler _bodyPanel.MouseLeave, AddressOf BodyPanel_MouseLeave
            AddHandler _bodyPanel.MouseWheel, AddressOf BodyPanel_MouseWheel
            AddHandler _bodyPanel.Scroll, AddressOf BodyPanel_Scroll

            Controls.Add(_bodyPanel)
            Controls.Add(_headerPanel)
        End Sub

        ''' <summary>
        ''' Replaces all displayed attribute sections and resets scroll position to the top.
        ''' </summary>
        Public Sub SetSections(sections As IEnumerable(Of AttributeSection))
            _rows.Clear()
            _hoveredRowIndex = -1
            _hoveredLinkRowIndex = -1
            _lastSelectedRowIndex = -1

            If sections IsNot Nothing Then
                For Each section As AttributeSection In sections
                    If section Is Nothing OrElse section.Entries Is Nothing OrElse section.Entries.Count = 0 Then
                        Continue For
                    End If

                    _rows.Add(New LayoutRow() With {
                        .IsGroup = True,
                        .GroupTitle = section.Title
                    })

                    For Each entry As AttributeEntry In section.Entries
                        If entry Is Nothing Then
                            Continue For
                        End If

                        Dim fullVal = If(entry.Value, String.Empty)
                        Dim collapsedVal As String = Nothing
                        Dim isCollapsible = ShouldCollapseValue(fullVal, collapsedVal)

                        _rows.Add(New LayoutRow() With {
                            .IsGroup = False,
                            .Name = If(entry.Name, String.Empty),
                            .FullValue = fullVal,
                            .CollapsedValue = If(isCollapsible, collapsedVal, fullVal),
                            .DisplayValue = If(isCollapsible, collapsedVal, fullVal),
                            .IsCollapsible = isCollapsible,
                            .IsExpanded = False
                        })
                    Next
                Next
            End If

            _bodyPanel.AutoScrollPosition = New Point(0, 0)
            RecalculateLayout()
            _bodyPanel.Invalidate()
            _headerPanel.Invalidate()
        End Sub

        ''' <summary>
        ''' Clears all displayed attribute rows and resets scroll position.
        ''' </summary>
        Public Sub Clear()
            _rows.Clear()
            _hoveredRowIndex = -1
            _hoveredLinkRowIndex = -1
            _lastSelectedRowIndex = -1
            _totalContentHeight = 0
            _bodyPanel.AutoScrollMinSize = Size.Empty
            _bodyPanel.AutoScrollPosition = New Point(0, 0)
            _bodyPanel.Invalidate()
        End Sub

        Protected Overrides Sub OnDpiChangedAfterParent(e As EventArgs)
            MyBase.OnDpiChangedAfterParent(e)
            UpdateFonts()
            _headerPanel.Height = ScaleInt(26)
            _attributeColumnWidth = ClampColumnWidth(_attributeColumnWidth)
            RecalculateLayout()
            _headerPanel.Invalidate()
            _bodyPanel.Invalidate()
        End Sub

        Protected Overrides Function ProcessCmdKey(ByRef msg As Message, keyData As Keys) As Boolean
            If keyData = (Keys.Control Or Keys.C) Then
                If CopySelectedRows(includeAttributeName:=False) Then
                    Return True
                End If
            End If
            Return MyBase.ProcessCmdKey(msg, keyData)
        End Function

        Private Sub UpdateFonts()
            DisposeFonts()
            _groupFont = New Font(Font.FontFamily, Font.Size, FontStyle.Regular)
            _linkFont = New Font(Font.FontFamily, Font.Size, FontStyle.Regular)
            _linkHoverFont = New Font(Font.FontFamily, Font.Size, FontStyle.Underline)
        End Sub

        Private Sub DisposeFonts()
            If _groupFont IsNot Nothing Then
                _groupFont.Dispose()
                _groupFont = Nothing
            End If
            If _linkFont IsNot Nothing Then
                _linkFont.Dispose()
                _linkFont = Nothing
            End If
            If _linkHoverFont IsNot Nothing Then
                _linkHoverFont.Dispose()
                _linkHoverFont = Nothing
            End If
        End Sub

        Private Function GetDpiScale() As Single
            Dim dpi = If(DeviceDpi > 0, DeviceDpi, 96)
            Return CSng(dpi) / 96.0F
        End Function

        Private Function ScaleInt(value As Integer) As Integer
            Return Math.Max(1, CInt(Math.Round(CSng(value) * GetDpiScale())))
        End Function

        Private Function ClampColumnWidth(width As Integer) As Integer
            Dim minW = ScaleInt(110)
            Dim maxW = Math.Max(minW, CInt(Math.Floor(_bodyPanel.ClientSize.Width * 0.6F)))
            Return Math.Max(minW, Math.Min(width, maxW))
        End Function

        Private Shared Function ShouldCollapseValue(value As String, ByRef collapsedPreview As String) As Boolean
            collapsedPreview = value
            If String.IsNullOrEmpty(value) Then
                Return False
            End If

            Dim normalized = value.Replace(vbCrLf, vbLf).Replace(vbCr, vbLf)
            Dim lines = normalized.Split(ChrW(10))
            Dim exceedsLines = lines.Length > CollapseLineThreshold
            Dim exceedsLength = value.Length > CollapseLengthThreshold

            If Not exceedsLines AndAlso Not exceedsLength Then
                Return False
            End If

            Dim candidate As String
            If exceedsLines Then
                candidate = String.Join(Environment.NewLine, lines.Take(CollapseLineThreshold))
            Else
                candidate = value
            End If

            If candidate.Length > CollapsedPreviewChars Then
                Dim cut = candidate.LastIndexOfAny({" "c, ","c, ";"c, vbLf(0)}, CollapsedPreviewChars)
                If cut < CollapsedPreviewChars \ 2 Then
                    cut = CollapsedPreviewChars
                End If
                candidate = candidate.Substring(0, cut).TrimEnd(" "c, ","c, ";"c, vbCr(0), vbLf(0))
            End If

            collapsedPreview = candidate & "..."
            Return True
        End Function

        Private Sub RecalculateLayout()
            Dim clientWidth = _bodyPanel.ClientSize.Width
            If clientWidth <= 0 Then
                Return
            End If

            _attributeColumnWidth = ClampColumnWidth(_attributeColumnWidth)
            _lastBodyWidth = clientWidth

            Dim leftPad = ScaleInt(10)
            Dim rightPad = ScaleInt(10)
            Dim colGap = ScaleInt(10)
            Dim rowPadY = ScaleInt(5)
            Dim linkTopGap = ScaleInt(3)
            Dim groupTopPad = ScaleInt(10)
            Dim groupHeight = ScaleInt(26)

            Dim nameColWidth = Math.Max(ScaleInt(60), _attributeColumnWidth - leftPad - (colGap \ 2))
            Dim valueLeft = _attributeColumnWidth + (colGap \ 2)
            Dim valueColWidth = Math.Max(ScaleInt(80), clientWidth - valueLeft - rightPad)

            Dim wrapFlags = TextFormatFlags.WordBreak Or TextFormatFlags.TextBoxControl Or TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding
            Dim linkFlags = TextFormatFlags.SingleLine Or TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding

            Dim y = 0
            Dim firstGroup = True

            Using g = _bodyPanel.CreateGraphics()
                Dim singleLineHeight = TextRenderer.MeasureText(g, "Ag", Font, New Size(valueColWidth, Integer.MaxValue), wrapFlags).Height
                Dim linkSize = TextRenderer.MeasureText(g, ExpandText, _linkFont, New Size(valueColWidth, Integer.MaxValue), linkFlags)
                Dim collapseLinkSize = TextRenderer.MeasureText(g, CollapseText, _linkFont, New Size(valueColWidth, Integer.MaxValue), linkFlags)

                For Each row As LayoutRow In _rows
                    If row.IsGroup Then
                        If Not firstGroup Then
                            y += groupTopPad
                        End If
                        firstGroup = False
                        row.Bounds = New Rectangle(0, y, clientWidth, groupHeight)
                        row.ToggleLinkBounds = Rectangle.Empty
                        y += groupHeight
                    Else
                        Dim textToMeasure = If(row.IsCollapsible AndAlso Not row.IsExpanded, row.CollapsedValue, row.FullValue)
                        row.DisplayValue = textToMeasure

                        Dim valHeight As Integer
                        If String.IsNullOrEmpty(textToMeasure) Then
                            valHeight = singleLineHeight
                        Else
                            valHeight = TextRenderer.MeasureText(g, textToMeasure, Font, New Size(valueColWidth, Integer.MaxValue), wrapFlags).Height
                        End If
                        valHeight = Math.Max(singleLineHeight, valHeight)

                        Dim contentHeight = valHeight
                        Dim toggleRect = Rectangle.Empty

                        If row.IsCollapsible Then
                            Dim activeLinkSize = If(row.IsExpanded, collapseLinkSize, linkSize)
                            Dim linkY = y + rowPadY + valHeight + linkTopGap
                            toggleRect = New Rectangle(valueLeft, linkY, Math.Min(valueColWidth, activeLinkSize.Width + 2), activeLinkSize.Height + 2)
                            contentHeight = valHeight + linkTopGap + activeLinkSize.Height
                        End If

                        Dim totalRowHeight = contentHeight + (rowPadY * 2)
                        row.Bounds = New Rectangle(0, y, clientWidth, totalRowHeight)
                        row.NameBounds = New Rectangle(leftPad, y + rowPadY, nameColWidth, singleLineHeight + 2)
                        row.ValueBounds = New Rectangle(valueLeft, y + rowPadY, valueColWidth, valHeight + 2)
                        row.ToggleLinkBounds = toggleRect
                        y += totalRowHeight
                    End If
                Next
            End Using

            Dim bottomPadding = ScaleInt(12)
            _totalContentHeight = y + bottomPadding
            _bodyPanel.AutoScrollMinSize = New Size(0, _totalContentHeight)
        End Sub

        Private Sub HeaderPanel_Paint(sender As Object, e As PaintEventArgs)
            Dim g = e.Graphics
            Dim rect = _headerPanel.ClientRectangle
            Using bgBrush As New SolidBrush(HeaderBackColor)
                g.FillRectangle(bgBrush, rect)
            End Using

            Dim textFlags = TextFormatFlags.VerticalCenter Or TextFormatFlags.Left Or TextFormatFlags.SingleLine Or TextFormatFlags.NoPrefix Or TextFormatFlags.EndEllipsis
            Dim leftPad = ScaleInt(10)
            Dim attrRect As New Rectangle(leftPad, 0, Math.Max(0, _attributeColumnWidth - leftPad - 4), rect.Height)
            Dim valLeft = _attributeColumnWidth + ScaleInt(6)
            Dim valRect As New Rectangle(valLeft, 0, Math.Max(0, rect.Width - valLeft - 4), rect.Height)

            TextRenderer.DrawText(g, "Attribute", Font, attrRect, SystemColors.ControlText, textFlags)
            TextRenderer.DrawText(g, "Value", Font, valRect, SystemColors.ControlText, textFlags)

            Using dividerPen As New Pen(HeaderDividerColor, 1.0F)
                g.DrawLine(dividerPen, _attributeColumnWidth, ScaleInt(3), _attributeColumnWidth, rect.Height - ScaleInt(3))
            End Using
            Using bottomPen As New Pen(HeaderBottomBorderColor, 1.0F)
                g.DrawLine(bottomPen, 0, rect.Height - 1, rect.Width, rect.Height - 1)
            End Using
        End Sub

        Private Sub HeaderPanel_MouseDown(sender As Object, e As MouseEventArgs)
            If e.Button = MouseButtons.Left AndAlso IsNearColumnDivider(e.X) Then
                _isResizingColumn = True
                _headerPanel.Capture = True
            End If
        End Sub

        Private Sub HeaderPanel_MouseMove(sender As Object, e As MouseEventArgs)
            If _isResizingColumn Then
                Dim newWidth = ClampColumnWidth(e.X)
                If newWidth <> _attributeColumnWidth Then
                    _attributeColumnWidth = newWidth
                    RecalculateLayout()
                    _headerPanel.Invalidate()
                    _bodyPanel.Invalidate()
                End If
                _headerPanel.Cursor = Cursors.VSplit
            Else
                _headerPanel.Cursor = If(IsNearColumnDivider(e.X), Cursors.VSplit, Cursors.Default)
            End If
        End Sub

        Private Sub HeaderPanel_MouseUp(sender As Object, e As MouseEventArgs)
            If _isResizingColumn Then
                _isResizingColumn = False
                _headerPanel.Capture = False
            End If
        End Sub

        Private Sub HeaderPanel_MouseLeave(sender As Object, e As EventArgs)
            If Not _isResizingColumn Then
                _headerPanel.Cursor = Cursors.Default
            End If
        End Sub

        Private Function IsNearColumnDivider(x As Integer) As Boolean
            Return Math.Abs(x - _attributeColumnWidth) <= ScaleInt(4)
        End Function

        Private Sub BodyPanel_Resize(sender As Object, e As EventArgs)
            If _bodyPanel.ClientSize.Width <> _lastBodyWidth Then
                RecalculateLayout()
                _headerPanel.Invalidate()
                _bodyPanel.Invalidate()
            End If
        End Sub

        Private Sub BodyPanel_Scroll(sender As Object, e As ScrollEventArgs)
            _bodyPanel.Invalidate()
        End Sub

        Private Sub BodyPanel_MouseWheel(sender As Object, e As MouseEventArgs)
            Dim stepPixels = ScaleInt(48)
            Dim deltaY = If(e.Delta > 0, -stepPixels, stepPixels)
            Dim currentY = -_bodyPanel.AutoScrollPosition.Y
            Dim maxScroll = Math.Max(0, _totalContentHeight - _bodyPanel.ClientSize.Height)
            Dim targetY = Math.Max(0, Math.Min(maxScroll, currentY + deltaY))

            If targetY <> currentY Then
                _bodyPanel.AutoScrollPosition = New Point(0, targetY)
                _bodyPanel.Invalidate()
            End If

            Dim handledArgs = TryCast(e, HandledMouseEventArgs)
            If handledArgs IsNot Nothing Then
                handledArgs.Handled = True
            End If
        End Sub

        Private Sub BodyPanel_Paint(sender As Object, e As PaintEventArgs)
            Dim g = e.Graphics
            g.Clear(SystemColors.Window)

            If _rows.Count = 0 Then
                Return
            End If

            Dim scrollY = _bodyPanel.AutoScrollPosition.Y ' Negative or 0
            Dim viewTop = -scrollY
            Dim viewBottom = viewTop + _bodyPanel.ClientSize.Height
            Dim leftPad = ScaleInt(10)
            Dim rightPad = ScaleInt(10)

            Dim nameFlags = TextFormatFlags.Top Or TextFormatFlags.Left Or TextFormatFlags.SingleLine Or TextFormatFlags.EndEllipsis Or TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding
            Dim valueFlags = TextFormatFlags.WordBreak Or TextFormatFlags.TextBoxControl Or TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding
            Dim linkFlags = TextFormatFlags.SingleLine Or TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding

            For i As Integer = 0 To _rows.Count - 1
                Dim row = _rows(i)
                If row.Bounds.Bottom < viewTop Then
                    Continue For
                End If
                If row.Bounds.Top > viewBottom Then
                    Exit For
                End If

                Dim drawBounds = OffsetRectY(row.Bounds, scrollY)

                If row.IsGroup Then
                    Dim groupTitleFlags = TextFormatFlags.VerticalCenter Or TextFormatFlags.Left Or TextFormatFlags.SingleLine Or TextFormatFlags.NoPrefix Or TextFormatFlags.NoPadding
                    Dim titleSize = TextRenderer.MeasureText(g, row.GroupTitle, _groupFont, New Size(drawBounds.Width, drawBounds.Height), groupTitleFlags)
                    Dim titleRect As New Rectangle(leftPad, drawBounds.Top, Math.Min(drawBounds.Width - leftPad - rightPad, titleSize.Width + ScaleInt(4)), drawBounds.Height)
                    TextRenderer.DrawText(g, row.GroupTitle, _groupFont, titleRect, GroupTitleColor, groupTitleFlags)

                    Dim lineStartX = titleRect.Right + ScaleInt(8)
                    Dim lineEndX = drawBounds.Right - rightPad
                    If lineEndX > lineStartX Then
                        Dim lineY = drawBounds.Top + (drawBounds.Height \ 2) + 1
                        Using groupPen As New Pen(GroupLineColor, 1.0F)
                            g.DrawLine(groupPen, lineStartX, lineY, lineEndX, lineY)
                        End Using
                    End If
                Else
                    If row.IsSelected Then
                        Using selBrush As New SolidBrush(RowSelectedBackColor)
                            g.FillRectangle(selBrush, drawBounds)
                        End Using
                        Using selPen As New Pen(RowSelectedBorderColor, 1.0F)
                            g.DrawRectangle(selPen, drawBounds.X, drawBounds.Y, Math.Max(0, drawBounds.Width - 1), Math.Max(0, drawBounds.Height - 1))
                        End Using
                    ElseIf i = _hoveredRowIndex Then
                        Using hoverBrush As New SolidBrush(RowHoverColor)
                            g.FillRectangle(hoverBrush, drawBounds)
                        End Using
                    End If

                    Dim drawNameBounds = OffsetRectY(row.NameBounds, scrollY)
                    Dim drawValueBounds = OffsetRectY(row.ValueBounds, scrollY)

                    TextRenderer.DrawText(g, row.Name, Font, drawNameBounds, SystemColors.ControlText, nameFlags)
                    TextRenderer.DrawText(g, row.DisplayValue, Font, drawValueBounds, SystemColors.ControlText, valueFlags)

                    If row.IsCollapsible AndAlso Not row.ToggleLinkBounds.IsEmpty Then
                        Dim drawLinkBounds = OffsetRectY(row.ToggleLinkBounds, scrollY)
                        Dim linkText = If(row.IsExpanded, CollapseText, ExpandText)
                        Dim activeLinkFont = If(i = _hoveredLinkRowIndex, _linkHoverFont, _linkFont)
                        TextRenderer.DrawText(g, linkText, activeLinkFont, drawLinkBounds, LinkColor, linkFlags)
                    End If

                    If Not row.IsSelected Then
                        Using divPen As New Pen(RowDividerColor, 1.0F)
                            g.DrawLine(divPen, leftPad, drawBounds.Bottom - 1, drawBounds.Right - rightPad, drawBounds.Bottom - 1)
                        End Using
                    End If
                End If
            Next
        End Sub

        Private Sub BodyPanel_MouseMove(sender As Object, e As MouseEventArgs)
            Dim contentPoint As New Point(e.X, e.Y - _bodyPanel.AutoScrollPosition.Y)
            Dim newHoverRow = FindRowIndexAt(contentPoint.Y)
            Dim newHoverLink = -1

            If newHoverRow >= 0 AndAlso _rows(newHoverRow).IsCollapsible AndAlso _rows(newHoverRow).ToggleLinkBounds.Contains(contentPoint) Then
                newHoverLink = newHoverRow
            End If

            _bodyPanel.Cursor = If(newHoverLink >= 0, Cursors.Hand, Cursors.Default)

            If newHoverRow <> _hoveredRowIndex OrElse newHoverLink <> _hoveredLinkRowIndex Then
                _hoveredRowIndex = newHoverRow
                _hoveredLinkRowIndex = newHoverLink
                _bodyPanel.Invalidate()
            End If
        End Sub

        Private Sub BodyPanel_MouseLeave(sender As Object, e As EventArgs)
            _bodyPanel.Cursor = Cursors.Default
            If _hoveredRowIndex <> -1 OrElse _hoveredLinkRowIndex <> -1 Then
                _hoveredRowIndex = -1
                _hoveredLinkRowIndex = -1
                _bodyPanel.Invalidate()
            End If
        End Sub

        Private Sub BodyPanel_MouseDown(sender As Object, e As MouseEventArgs)
            _bodyPanel.Focus()
            Dim contentPoint As New Point(e.X, e.Y - _bodyPanel.AutoScrollPosition.Y)
            Dim rowIndex = FindRowIndexAt(contentPoint.Y)

            If rowIndex < 0 OrElse _rows(rowIndex).IsGroup Then
                If e.Button = MouseButtons.Left Then
                    ClearSelection()
                End If
                Return
            End If

            Dim row = _rows(rowIndex)

            ' Left-clicking the blue toggle link expands/collapses without altering selection unnecessarily
            If e.Button = MouseButtons.Left AndAlso row.IsCollapsible AndAlso row.ToggleLinkBounds.Contains(contentPoint) Then
                Dim prevScrollY = -_bodyPanel.AutoScrollPosition.Y
                row.IsExpanded = Not row.IsExpanded
                RecalculateLayout()

                Dim maxScroll = Math.Max(0, _totalContentHeight - _bodyPanel.ClientSize.Height)
                _bodyPanel.AutoScrollPosition = New Point(0, Math.Max(0, Math.Min(maxScroll, prevScrollY)))
                _bodyPanel.Invalidate()
                Return
            End If

            If e.Button = MouseButtons.Right Then
                If Not row.IsSelected Then
                    ClearSelection()
                    row.IsSelected = True
                    _lastSelectedRowIndex = rowIndex
                    _bodyPanel.Invalidate()
                End If
                Return
            End If

            If e.Button = MouseButtons.Left Then
                Dim ctrlDown = (ModifierKeys And Keys.Control) = Keys.Control
                Dim shiftDown = (ModifierKeys And Keys.Shift) = Keys.Shift

                If shiftDown AndAlso _lastSelectedRowIndex >= 0 Then
                    If Not ctrlDown Then
                        ClearSelectionInternal()
                    End If
                    Dim startIdx = Math.Min(_lastSelectedRowIndex, rowIndex)
                    Dim endIdx = Math.Max(_lastSelectedRowIndex, rowIndex)
                    For i As Integer = startIdx To endIdx
                        If Not _rows(i).IsGroup Then
                            _rows(i).IsSelected = True
                        End If
                    Next
                ElseIf ctrlDown Then
                    row.IsSelected = Not row.IsSelected
                    _lastSelectedRowIndex = rowIndex
                Else
                    ClearSelectionInternal()
                    row.IsSelected = True
                    _lastSelectedRowIndex = rowIndex
                End If

                _bodyPanel.Invalidate()
            End If
        End Sub

        Private Function FindRowIndexAt(contentY As Integer) As Integer
            For i As Integer = 0 To _rows.Count - 1
                If contentY >= _rows(i).Bounds.Top AndAlso contentY < _rows(i).Bounds.Bottom Then
                    Return i
                End If
            Next
            Return -1
        End Function

        Private Sub ClearSelection()
            ClearSelectionInternal()
            _lastSelectedRowIndex = -1
            _bodyPanel.Invalidate()
        End Sub

        Private Sub ClearSelectionInternal()
            For Each r As LayoutRow In _rows
                r.IsSelected = False
            Next
        End Sub

        Private Function CopySelectedRows(includeAttributeName As Boolean) As Boolean
            Dim selected = _rows.Where(Function(r) Not r.IsGroup AndAlso r.IsSelected).ToList()
            If selected.Count = 0 Then
                Return False
            End If

            Dim sb As New StringBuilder()
            For Each row As LayoutRow In selected
                If sb.Length > 0 Then
                    sb.AppendLine()
                End If
                If includeAttributeName Then
                    sb.Append(row.Name).Append(": ").Append(row.FullValue)
                Else
                    sb.Append(row.FullValue)
                End If
            Next

            Dim textToCopy = sb.ToString()
            If Not String.IsNullOrEmpty(textToCopy) Then
                Clipboard.SetText(textToCopy)
                Return True
            End If
            Return False
        End Function

        Private Shared Function OffsetRectY(rect As Rectangle, offsetY As Integer) As Rectangle
            Return New Rectangle(rect.X, rect.Y + offsetY, rect.Width, rect.Height)
        End Function

        Protected Overrides Sub Dispose(disposing As Boolean)
            If disposing Then
                DisposeFonts()
                If _contextMenu IsNot Nothing Then
                    _contextMenu.Dispose()
                End If
            End If
            MyBase.Dispose(disposing)
        End Sub

    End Class

End Namespace

