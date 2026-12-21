Option Strict On
Option Explicit On

Namespace Models

    ''' <summary>
    ''' Holds descriptive OpenType and WPF metadata strings for a font face.
    ''' </summary>
    Public Class FontMetadata

        Public Property FullName As String = String.Empty
        Public Property PostScriptName As String = String.Empty
        Public Property Version As String = String.Empty
        Public Property Designer As String = String.Empty
        Public Property Manufacturer As String = String.Empty
        Public Property Copyright As String = String.Empty
        Public Property LicenseDescription As String = String.Empty
        Public Property LicenseUrl As String = String.Empty
        Public Property GlyphCount As Integer

    End Class

End Namespace

