Option Strict On
Option Explicit On

Imports System.Globalization

Namespace Models

    ''' <summary>
    ''' Describes a single variation axis from the OpenType fvar table.
    ''' </summary>
    Public Class VariableAxisInfo

        Public Property Tag As String = String.Empty
        Public Property Name As String = String.Empty
        Public Property MinValue As Double
        Public Property DefaultValue As Double
        Public Property MaxValue As Double

        ''' <summary>
        ''' Formats the axis range as "&lt;min&gt;–&lt;max&gt; (default &lt;default&gt;)".
        ''' </summary>
        Public Function FormatRange() As String
            Dim minText = MinValue.ToString("0.##", CultureInfo.InvariantCulture)
            Dim maxText = MaxValue.ToString("0.##", CultureInfo.InvariantCulture)
            Dim defaultText = DefaultValue.ToString("0.##", CultureInfo.InvariantCulture)
            Return $"{minText}–{maxText} (default {defaultText})"
        End Function

        ''' <summary>
        ''' Returns a human-readable standard name for common OpenType variation axis tags.
        ''' </summary>
        Public Shared Function GetStandardAxisName(tag As String) As String
            If String.IsNullOrEmpty(tag) Then
                Return String.Empty
            End If

            Select Case tag
                Case "wght"
                    Return "Weight"
                Case "wdth"
                    Return "Width"
                Case "opsz"
                    Return "Optical Size"
                Case "slnt"
                    Return "Slant"
                Case "ital"
                    Return "Italic"
                Case "GRAD"
                    Return "Grade"
                Case Else
                    Return tag
            End Select
        End Function

        Public Overrides Function ToString() As String
            Dim label = If(String.IsNullOrWhiteSpace(Name), GetStandardAxisName(Tag), Name)
            Return $"{label} ({Tag}): {FormatRange()}"
        End Function

    End Class

End Namespace

