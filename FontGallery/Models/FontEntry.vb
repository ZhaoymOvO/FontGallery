Option Strict On
Option Explicit On

Imports System.Drawing
Imports System.Linq

Namespace Models

    ''' <summary>
    ''' Represents a single list item in FontGallery:
    ''' merged by (LocalPath, FaceIndex) for Variable Fonts, or one entry per static font face.
    ''' </summary>
    Public Class FontEntry

        Public Property GroupKey As String = String.Empty
        Public Property DisplayName As String = String.Empty
        Public Property FamilyName As String = String.Empty
        Public Property SubfamilyName As String = String.Empty
        Public Property GdiFamilyName As String = String.Empty
        Public Property GdiFamilyNameCandidates As New List(Of String)()
        Public Property GdiStyle As System.Drawing.FontStyle = System.Drawing.FontStyle.Regular
        Public Property FilePath As String = String.Empty
        Public Property FaceIndex As Integer
        Public Property Format As String = String.Empty
        Public Property IsVariable As Boolean
        Public Property WeightClass As Integer = 400
        Public Property IsItalic As Boolean
        Public Property IsOblique As Boolean
        Public Property VariableAxes As New List(Of VariableAxisInfo)()
        Public Property NamedInstances As New List(Of String)()
        Public Property Categories As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        Public Property Languages As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        Public Property TypographyFeatures As New List(Of String)()
        Public Property SpecialCharacters As New List(Of String)()
        Public Property IsSymbolFont As Boolean
        Public Property Metadata As New FontMetadata()

        ''' <summary>
        ''' Formats the weight display string for both variable and static fonts.
        ''' </summary>
        Public Function FormatWeightDisplay() As String
            If IsVariable Then
                Dim wghtAxis = VariableAxes.FirstOrDefault(Function(a) String.Equals(a.Tag, "wght", StringComparison.Ordinal))
                If wghtAxis IsNot Nothing Then
                    Return wghtAxis.FormatRange()
                End If
                Return $"{WeightClass} (Variable)"
            End If

            Dim weightLabel = GetWeightClassName(WeightClass)
            If String.IsNullOrWhiteSpace(weightLabel) Then
                Return WeightClass.ToString()
            End If
            Return $"{WeightClass} ({weightLabel})"
        End Function

        ''' <summary>
        ''' Formats combined font classification and posture (e.g., "Sans-Serif, Normal").
        ''' </summary>
        Public Function FormatTypeDisplay() As String
            Dim parts As New List(Of String)()

            If Categories.Contains("mono") Then parts.Add("Monospace")
            If Categories.Contains("serif") Then parts.Add("Serif")
            If Categories.Contains("sans") Then parts.Add("Sans-Serif")
            If Categories.Contains("script") Then parts.Add("Script")
            If Categories.Contains("display") Then parts.Add("Display")
            If Categories.Contains("symbol") Then parts.Add("Symbol")

            If IsItalic Then
                parts.Add("Italic")
            ElseIf IsOblique Then
                parts.Add("Oblique")
            Else
                parts.Add("Normal")
            End If

            Return String.Join(", ", parts)
        End Function

        Private Function GetWeightClassName(weight As Integer) As String
            Select Case weight
                Case 100
                    Return "Thin"
                Case 200
                    Return "ExtraLight"
                Case 300
                    Return "Light"
                Case 400
                    Return "Regular"
                Case 500
                    Return "Medium"
                Case 600
                    Return "SemiBold"
                Case 700
                    Return "Bold"
                Case 800
                    Return "ExtraBold"
                Case 900
                    Return "Black"
                Case Else
                    If Not String.IsNullOrWhiteSpace(SubfamilyName) Then
                        Return SubfamilyName
                    End If
                    Return GetNearestWeightName(weight)
            End Select
        End Function

        Private Shared Function GetNearestWeightName(weight As Integer) As String
            If weight <= 150 Then Return "Thin"
            If weight <= 250 Then Return "ExtraLight"
            If weight <= 350 Then Return "Light"
            If weight <= 450 Then Return "Regular"
            If weight <= 550 Then Return "Medium"
            If weight <= 650 Then Return "SemiBold"
            If weight <= 750 Then Return "Bold"
            If weight <= 850 Then Return "ExtraBold"
            Return "Black"
        End Function

        Public Overrides Function ToString() As String
            Return DisplayName
        End Function

    End Class

End Namespace

