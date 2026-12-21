Option Strict On
Option Explicit On

Imports System.Drawing
Imports System.Drawing.Drawing2D
Imports System.Windows.Forms
Imports FontGallery.Models
Imports FontGallery.Services

Namespace Controls

    ''' <summary>
    ''' Owner-drawn ListBox that renders each font entry using its own typeface,
    ''' draws a right-aligned soft-blue VF badge for Variable Fonts, and falls back
    ''' to the system UI font plus a short glyph sample for symbol/icon fonts.
    ''' </summary>
    Public Class FontListBox
        Inherits ListBox

        Private Shared ReadOnly BadgeFillColor As Color = Color.FromArgb(&HE8, &HF0, &HFE)
        Private Shared ReadOnly BadgeBorderColor As Color = Color.FromArgb(&HC5, &HD9, &HF8)
        Private Shared ReadOnly BadgeTextColor As Color = Color.FromArgb(&H1A, &H56, &HDB)
        Private Shared ReadOnly SelectedBadgeFillColor As Color = Color.FromArgb(45, Color.White)
        Private Shared ReadOnly SelectedBadgeBorderColor As Color = Color.FromArgb(140, Color.White)

        Private ReadOnly _renderCache As New FontRenderCache(100)
        Private _badgeFont As Font

        Public Sub New()
            DrawMode = DrawMode.OwnerDrawFixed
            IntegralHeight = False
            DoubleBuffered = True
            SetStyle(ControlStyles.OptimizedDoubleBuffer Or ControlStyles.ResizeRedraw, True)
            UpdateScaledMetrics()
        End Sub

        Protected Overrides Sub OnDpiChangedAfterParent(e As EventArgs)
            MyBase.OnDpiChangedAfterParent(e)
            UpdateScaledMetrics()
            Invalidate()
        End Sub

        Private Sub UpdateScaledMetrics()
            Dim scale = GetDpiScale()
            ItemHeight = Math.Max(28, CInt(Math.Round(34.0F * scale)))

            Dim oldBadgeFont = _badgeFont
            _badgeFont = New Font(_renderCache.GetFallbackFont(7.5F, FontStyle.Bold).FontFamily, 7.5F, FontStyle.Bold, GraphicsUnit.Point)
            If oldBadgeFont IsNot Nothing Then
                oldBadgeFont.Dispose()
            End If
        End Sub

        Private Function GetDpiScale() As Single
            Dim dpi = If(DeviceDpi > 0, DeviceDpi, 96)
            Return CSng(dpi) / 96.0F
        End Function

        Protected Overrides Sub OnDrawItem(e As DrawItemEventArgs)
            If e.Index < 0 OrElse e.Index >= Items.Count Then
                MyBase.OnDrawItem(e)
                Return
            End If

            Dim isSelected = (e.State And DrawItemState.Selected) = DrawItemState.Selected
            Dim bgColor = If(isSelected, SystemColors.Highlight, BackColor)
            Dim textColor = If(isSelected, SystemColors.HighlightText, ForeColor)

            Using bgBrush As New SolidBrush(bgColor)
                e.Graphics.FillRectangle(bgBrush, e.Bounds)
            End Using

            Dim entry = TryCast(Items(e.Index), FontEntry)
            If entry Is Nothing Then
                Dim fallbackText = If(Items(e.Index)?.ToString(), String.Empty)
                TextRenderer.DrawText(
                    e.Graphics,
                    fallbackText,
                    Font,
                    e.Bounds,
                    textColor,
                    TextFormatFlags.VerticalCenter Or TextFormatFlags.EndEllipsis Or TextFormatFlags.SingleLine Or TextFormatFlags.NoPrefix
                )
                If (e.State And DrawItemState.Focus) = DrawItemState.Focus Then
                    e.DrawFocusRectangle()
                End If
                Return
            End If

            Dim scale = GetDpiScale()
            Dim leftPadding = CInt(Math.Round(10.0F * scale))
            Dim rightPadding = CInt(Math.Round(8.0F * scale))
            Dim badgeGap = CInt(Math.Round(8.0F * scale))
            Dim availableRight = e.Bounds.Right - rightPadding

            ' Right-aligned VF pill badge for Variable Fonts
            If entry.IsVariable Then
                Dim badgeWidth = CInt(Math.Round(26.0F * scale))
                Dim badgeHeight = CInt(Math.Round(18.0F * scale))
                Dim badgeRadius = CInt(Math.Round(4.0F * scale))
                Dim badgeX = availableRight - badgeWidth
                Dim badgeY = e.Bounds.Top + ((e.Bounds.Height - badgeHeight) \ 2)
                Dim badgeRect As New Rectangle(badgeX, badgeY, badgeWidth, badgeHeight)

                DrawVariableBadge(e.Graphics, badgeRect, badgeRadius, isSelected)
                availableRight = badgeRect.Left - badgeGap
            End If

            Dim textLeft = e.Bounds.Left + leftPadding
            Dim textWidth = Math.Max(0, availableRight - textLeft)
            Dim textRect As New Rectangle(textLeft, e.Bounds.Top, textWidth, e.Bounds.Height)

            If textWidth > 0 Then
                If entry.IsSymbolFont Then
                    DrawSymbolFontItem(e.Graphics, entry, textRect, textColor, scale)
                Else
                    Dim itemFont = _renderCache.GetFont(entry, 12.5F)
                    TextRenderer.DrawText(
                        e.Graphics,
                        entry.DisplayName,
                        itemFont,
                        textRect,
                        textColor,
                        TextFormatFlags.VerticalCenter Or TextFormatFlags.EndEllipsis Or TextFormatFlags.SingleLine Or TextFormatFlags.NoPrefix
                    )
                End If
            End If

            If (e.State And DrawItemState.Focus) = DrawItemState.Focus Then
                e.DrawFocusRectangle()
            End If
        End Sub

        Private Sub DrawSymbolFontItem(g As Graphics, entry As FontEntry, textRect As Rectangle, textColor As Color, scale As Single)
            Dim uiFont = _renderCache.GetFallbackFont(11.0F)
            Dim flags = TextFormatFlags.VerticalCenter Or TextFormatFlags.EndEllipsis Or TextFormatFlags.SingleLine Or TextFormatFlags.NoPrefix

            Dim nameSize = TextRenderer.MeasureText(g, entry.DisplayName, uiFont, textRect.Size, flags)
            Dim sampleGap = CInt(Math.Round(8.0F * scale))
            Dim minSampleWidth = CInt(Math.Round(36.0F * scale))
            Dim remainingWidth = textRect.Width - nameSize.Width - sampleGap

            If remainingWidth >= minSampleWidth Then
                Dim nameRect As New Rectangle(textRect.Left, textRect.Top, nameSize.Width + 2, textRect.Height)
                TextRenderer.DrawText(g, entry.DisplayName, uiFont, nameRect, textColor, flags)

                Dim sampleRect As New Rectangle(nameRect.Right + sampleGap, textRect.Top, textRect.Right - (nameRect.Right + sampleGap), textRect.Height)
                Dim symbolFont = _renderCache.GetFont(entry, 12.0F)
                TextRenderer.DrawText(
                    g,
                    "Abc",
                    symbolFont,
                    sampleRect,
                    textColor,
                    TextFormatFlags.VerticalCenter Or TextFormatFlags.SingleLine Or TextFormatFlags.NoPrefix
                )
            Else
                TextRenderer.DrawText(g, entry.DisplayName, uiFont, textRect, textColor, flags)
            End If
        End Sub

        Private Sub DrawVariableBadge(g As Graphics, rect As Rectangle, radius As Integer, isSelected As Boolean)
            Dim prevMode = g.SmoothingMode
            g.SmoothingMode = SmoothingMode.AntiAlias

            Try
                Dim fillColor = If(isSelected, SelectedBadgeFillColor, BadgeFillColor)
                Dim borderColor = If(isSelected, SelectedBadgeBorderColor, BadgeBorderColor)
                Dim txtColor = If(isSelected, SystemColors.HighlightText, BadgeTextColor)

                Using path = CreateRoundedRectPath(rect, radius)
                    Using fillBrush As New SolidBrush(fillColor)
                        g.FillPath(fillBrush, path)
                    End Using
                    Using borderPen As New Pen(borderColor, 1.0F)
                        g.DrawPath(borderPen, path)
                    End Using
                End Using

                Dim badgeFont = If(_badgeFont, Font)
                TextRenderer.DrawText(
                    g,
                    "VF",
                    badgeFont,
                    rect,
                    txtColor,
                    TextFormatFlags.HorizontalCenter Or TextFormatFlags.VerticalCenter Or TextFormatFlags.NoPadding Or TextFormatFlags.SingleLine
                )
            Finally
                g.SmoothingMode = prevMode
            End Try
        End Sub

        Private Shared Function CreateRoundedRectPath(rect As Rectangle, radius As Integer) As GraphicsPath
            Dim path As New GraphicsPath()
            Dim diameter = Math.Max(1, radius * 2)
            If diameter > rect.Width Then diameter = rect.Width
            If diameter > rect.Height Then diameter = rect.Height

            Dim arc As New Rectangle(rect.Location, New Size(diameter, diameter))
            ' Top-left
            path.AddArc(arc, 180, 90)
            ' Top-right
            arc.X = rect.Right - diameter
            path.AddArc(arc, 270, 90)
            ' Bottom-right
            arc.Y = rect.Bottom - diameter
            path.AddArc(arc, 0, 90)
            ' Bottom-left
            arc.X = rect.Left
            path.AddArc(arc, 90, 90)
            path.CloseFigure()
            Return path
        End Function

        Protected Overrides Sub Dispose(disposing As Boolean)
            If disposing Then
                If _badgeFont IsNot Nothing Then
                    _badgeFont.Dispose()
                    _badgeFont = Nothing
                End If
                _renderCache.Dispose()
            End If
            MyBase.Dispose(disposing)
        End Sub

    End Class

End Namespace

