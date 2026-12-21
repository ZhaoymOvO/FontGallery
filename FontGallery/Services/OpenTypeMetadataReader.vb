Option Strict On
Option Explicit On

Imports System.IO
Imports System.Text
Imports FontGallery.Models

Namespace Services

    ''' <summary>
    ''' Parsed binary metadata extracted directly from an OpenType/TrueType sfnt face.
    ''' </summary>
    Public Class OpenTypeFileInfo

        Public Property IsValid As Boolean
        Public Property IsCff As Boolean
        Public Property IsVariable As Boolean
        Public Property VariableAxes As New List(Of VariableAxisInfo)()
        Public Property WeightClass As Integer
        Public Property Panose As Byte() = New Byte(9) {}
        Public Property FsSelection As UShort
        Public Property IsFixedPitch As Boolean
        Public Property FullName As String = String.Empty
        Public Property PostScriptName As String = String.Empty
        Public Property TypographyFeatures As New HashSet(Of String)(StringComparer.Ordinal)
        Public Property HasColorTable As Boolean
        Public Property HasMathTable As Boolean

    End Class

    ''' <summary>
    ''' Lightweight OpenType/TrueType binary table reader (zero third-party dependencies).
    ''' Reads TTC/OTC headers, fvar, OS/2, post, name, GSUB, GPOS, color tables, and MATH.
    ''' </summary>
    Public NotInheritable Class OpenTypeMetadataReader

        Private Structure TableRecord
            Public Offset As UInteger
            Public Length As UInteger
        End Structure

        Private Sub New()
        End Sub

        ''' <summary>
        ''' Maps common OpenType layout feature tags to human-readable descriptions.
        ''' </summary>
        Public Shared ReadOnly FeatureDisplayNames As IReadOnlyDictionary(Of String, String) = CreateFeatureDisplayNames()

        Private Shared Function CreateFeatureDisplayNames() As Dictionary(Of String, String)
            Dim dict As New Dictionary(Of String, String)(StringComparer.Ordinal) From {
                {"liga", "Standard Ligatures"},
                {"dlig", "Discretionary Ligatures"},
                {"hlig", "Historical Ligatures"},
                {"clig", "Contextual Ligatures"},
                {"calt", "Contextual Alternates"},
                {"kern", "Kerning"},
                {"smcp", "Small Capitals"},
                {"c2sc", "Small Capitals From Capitals"},
                {"tnum", "Tabular Figures"},
                {"pnum", "Proportional Figures"},
                {"onum", "Oldstyle Figures"},
                {"lnum", "Lining Figures"},
                {"zero", "Slashed Zero"},
                {"frac", "Fractions"},
                {"sups", "Superscript"},
                {"subs", "Subscript"},
                {"swsh", "Swash"},
                {"salt", "Stylistic Alternates"},
                {"locl", "Localized Forms"},
                {"mark", "Mark Positioning"},
                {"mkmk", "Mark to Mark Positioning"},
                {"vert", "Vertical Writing"},
                {"vrt2", "Vertical Alternates and Rotation"}
            }

            For i As Integer = 1 To 20
                dict.Add($"ss{i:00}", $"Stylistic Set {i}")
            Next

            Return dict
        End Function

        ''' <summary>
        ''' Reads OpenType metadata for the specified font file and TTC/OTC face index.
        ''' Returns a safe default object if the file is inaccessible or malformed.
        ''' </summary>
        Public Shared Function ReadFace(filePath As String, faceIndex As Integer) As OpenTypeFileInfo
            Dim info As New OpenTypeFileInfo()

            If String.IsNullOrWhiteSpace(filePath) OrElse Not File.Exists(filePath) Then
                Return info
            End If

            Try
                Using fs As New FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)
                    If fs.Length < 12 Then
                        Return info
                    End If

                    Dim sfntOffset As Long = 0
                    Dim headerTag = ReadTag(fs)

                    If headerTag = "ttcf" Then
                        ' TrueType/OpenType Collection header: tag(4), majorVersion(2), minorVersion(2), numFonts(4)
                        If fs.Length < 12 Then
                            Return info
                        End If
                        fs.Seek(8, SeekOrigin.Begin)
                        Dim numFonts = ReadUInt32BE(fs)
                        If faceIndex < 0 OrElse CLng(faceIndex) >= CLng(numFonts) Then
                            Return info
                        End If
                        Dim offsetPos = 12L + CLng(faceIndex) * 4L
                        If offsetPos + 4 > fs.Length Then
                            Return info
                        End If
                        fs.Seek(offsetPos, SeekOrigin.Begin)
                        sfntOffset = CLng(ReadUInt32BE(fs))
                    End If

                    If sfntOffset < 0 OrElse sfntOffset + 12 > fs.Length Then
                        Return info
                    End If

                    fs.Seek(sfntOffset, SeekOrigin.Begin)
                    Dim sfntVersionBytes = ReadBytesExact(fs, 4)
                    If sfntVersionBytes Is Nothing Then
                        Return info
                    End If

                    Dim sfntVersionTag = Encoding.ASCII.GetString(sfntVersionBytes)
                    Dim sfntVersionNum = ToUInt32BE(sfntVersionBytes, 0)
                    info.IsCff = (sfntVersionTag = "OTTO")

                    Dim isValidSfnt = info.IsCff OrElse sfntVersionNum = &H10000UI OrElse sfntVersionTag = "true" OrElse sfntVersionTag = "typ1"
                    If Not isValidSfnt Then
                        Return info
                    End If

                    Dim numTables = ReadUInt16BE(fs)
                    fs.Seek(6, SeekOrigin.Current) ' searchRange, entrySelector, rangeShift

                    Dim tables As New Dictionary(Of String, TableRecord)(StringComparer.Ordinal)
                    For i As Integer = 0 To CInt(numTables) - 1
                        If fs.Position + 16 > fs.Length Then
                            Exit For
                        End If
                        Dim tag = ReadTag(fs)
                        fs.Seek(4, SeekOrigin.Current) ' checkSum
                        Dim offset = ReadUInt32BE(fs)
                        Dim length = ReadUInt32BE(fs)

                        If CLng(offset) >= 0 AndAlso CLng(offset) + CLng(length) <= fs.Length Then
                            tables(tag) = New TableRecord With {.Offset = offset, .Length = length}
                        End If
                    Next

                    info.IsValid = True
                    info.HasColorTable = tables.ContainsKey("COLR") OrElse tables.ContainsKey("CBDT") OrElse tables.ContainsKey("sbix") OrElse tables.ContainsKey("SVG ")
                    info.HasMathTable = tables.ContainsKey("MATH")

                    Dim record As TableRecord = Nothing

                    If tables.TryGetValue("OS/2", record) Then
                        ReadOs2Table(fs, record, info)
                    End If

                    If tables.TryGetValue("post", record) Then
                        ReadPostTable(fs, record, info)
                    End If

                    Dim nameById As New Dictionary(Of UShort, String)()
                    If tables.TryGetValue("name", record) Then
                        nameById = ReadNameTable(fs, record)
                        Dim value As String = Nothing
                        If nameById.TryGetValue(4US, value) Then
                            info.FullName = value
                        End If
                        If nameById.TryGetValue(6US, value) Then
                            info.PostScriptName = value
                        End If
                    End If

                    If tables.TryGetValue("fvar", record) Then
                        ReadFvarTable(fs, record, nameById, info)
                    End If

                    If tables.TryGetValue("GSUB", record) Then
                        ReadLayoutFeatureList(fs, record, info.TypographyFeatures)
                    End If

                    If tables.TryGetValue("GPOS", record) Then
                        ReadLayoutFeatureList(fs, record, info.TypographyFeatures)
                    End If
                End Using
            Catch ex As IOException
                Return info
            Catch ex As UnauthorizedAccessException
                Return info
            Catch ex As InvalidDataException
                Return info
            Catch ex As ArgumentException
                Return info
            End Try

            Return info
        End Function

        Private Shared Sub ReadOs2Table(fs As FileStream, record As TableRecord, info As OpenTypeFileInfo)
            If record.Length < 42UI Then
                Return
            End If

            fs.Seek(CLng(record.Offset) + 4L, SeekOrigin.Begin)
            info.WeightClass = CInt(ReadUInt16BE(fs))

            fs.Seek(CLng(record.Offset) + 32L, SeekOrigin.Begin)
            Dim panose = ReadBytesExact(fs, 10)
            If panose IsNot Nothing Then
                info.Panose = panose
            End If

            If record.Length >= 64UI Then
                fs.Seek(CLng(record.Offset) + 62L, SeekOrigin.Begin)
                info.FsSelection = ReadUInt16BE(fs)
            End If
        End Sub

        Private Shared Sub ReadPostTable(fs As FileStream, record As TableRecord, info As OpenTypeFileInfo)
            If record.Length < 16UI Then
                Return
            End If

            fs.Seek(CLng(record.Offset) + 12L, SeekOrigin.Begin)
            Dim isFixedPitch = ReadUInt32BE(fs)
            info.IsFixedPitch = (isFixedPitch <> 0UI)
        End Sub

        Private Shared Function ReadNameTable(fs As FileStream, record As TableRecord) As Dictionary(Of UShort, String)
            Dim result As New Dictionary(Of UShort, String)()
            If record.Length < 6UI Then
                Return result
            End If

            Dim bestPriority As New Dictionary(Of UShort, Integer)()
            fs.Seek(CLng(record.Offset), SeekOrigin.Begin)
            Dim format = ReadUInt16BE(fs)
            If format > 1US Then
                Return result
            End If

            Dim count = ReadUInt16BE(fs)
            Dim stringOffset = ReadUInt16BE(fs)
            Dim stringStorageStart = CLng(record.Offset) + CLng(stringOffset)
            Dim tableEnd = CLng(record.Offset) + CLng(record.Length)

            If stringStorageStart > tableEnd Then
                Return result
            End If

            For i As Integer = 0 To CInt(count) - 1
                Dim recPos = CLng(record.Offset) + 6L + CLng(i) * 12L
                If recPos + 12L > tableEnd Then
                    Exit For
                End If

                fs.Seek(recPos, SeekOrigin.Begin)
                Dim platformId = ReadUInt16BE(fs)
                Dim encodingId = ReadUInt16BE(fs)
                Dim languageId = ReadUInt16BE(fs)
                Dim nameId = ReadUInt16BE(fs)
                Dim strLength = ReadUInt16BE(fs)
                Dim strOffset = ReadUInt16BE(fs)

                Dim priority = GetNameRecordPriority(platformId, encodingId, languageId)
                If priority <= 0 Then
                    Continue For
                End If

                Dim existingPriority As Integer = 0
                If bestPriority.TryGetValue(nameId, existingPriority) AndAlso priority <= existingPriority Then
                    Continue For
                End If

                Dim strPos = stringStorageStart + CLng(strOffset)
                If strLength = 0US OrElse strPos < stringStorageStart OrElse strPos + CLng(strLength) > tableEnd Then
                    Continue For
                End If

                fs.Seek(strPos, SeekOrigin.Begin)
                Dim strBytes = ReadBytesExact(fs, CInt(strLength))
                If strBytes Is Nothing Then
                    Continue For
                End If

                Dim decoded As String
                If platformId = 3US OrElse platformId = 0US Then
                    decoded = Encoding.BigEndianUnicode.GetString(strBytes)
                Else
                    decoded = Encoding.Latin1.GetString(strBytes)
                End If

                decoded = decoded.Trim().Trim(ChrW(0))
                If Not String.IsNullOrEmpty(decoded) Then
                    result(nameId) = decoded
                    bestPriority(nameId) = priority
                End If
            Next

            Return result
        End Function

        Private Shared Function GetNameRecordPriority(platformId As UShort, encodingId As UShort, languageId As UShort) As Integer
            If platformId = 3US AndAlso (encodingId = 1US OrElse encodingId = 10US) Then
                If languageId = &H409US Then
                    Return 4 ' Windows Unicode English (US)
                End If
                Return 3 ' Other Windows Unicode
            End If
            If platformId = 0US Then
                Return 2 ' Unicode platform
            End If
            If platformId = 1US AndAlso encodingId = 0US Then
                If languageId = 0US Then
                    Return 1 ' Mac Roman English
                End If
            End If
            Return 0
        End Function

        Private Shared Sub ReadFvarTable(fs As FileStream, record As TableRecord, nameById As Dictionary(Of UShort, String), info As OpenTypeFileInfo)
            If record.Length < 16UI Then
                Return
            End If

            Dim tableStart = CLng(record.Offset)
            Dim tableEnd = tableStart + CLng(record.Length)

            fs.Seek(tableStart, SeekOrigin.Begin)
            Dim majorVersion = ReadUInt16BE(fs)
            If majorVersion <> 1US Then
                Return
            End If

            fs.Seek(2, SeekOrigin.Current) ' minorVersion
            Dim axesArrayOffset = ReadUInt16BE(fs)
            fs.Seek(2, SeekOrigin.Current) ' reserved
            Dim axisCount = ReadUInt16BE(fs)
            Dim axisSize = ReadUInt16BE(fs)

            If axisCount = 0US OrElse axisSize < 20US Then
                Return
            End If

            Dim axesStart = tableStart + CLng(axesArrayOffset)
            For i As Integer = 0 To CInt(axisCount) - 1
                Dim pos = axesStart + CLng(i) * CLng(axisSize)
                If pos + 20L > tableEnd Then
                    Exit For
                End If

                fs.Seek(pos, SeekOrigin.Begin)
                Dim tag = ReadTag(fs)
                Dim minVal = ReadFixed1616BE(fs)
                Dim defaultVal = ReadFixed1616BE(fs)
                Dim maxVal = ReadFixed1616BE(fs)
                fs.Seek(2, SeekOrigin.Current) ' flags
                Dim axisNameId = ReadUInt16BE(fs)

                Dim axisName As String = Nothing
                If Not nameById.TryGetValue(axisNameId, axisName) OrElse String.IsNullOrWhiteSpace(axisName) Then
                    axisName = VariableAxisInfo.GetStandardAxisName(tag)
                End If

                info.VariableAxes.Add(New VariableAxisInfo With {
                    .Tag = tag,
                    .Name = axisName,
                    .MinValue = minVal,
                    .DefaultValue = defaultVal,
                    .MaxValue = maxVal
                })
            Next

            info.IsVariable = (info.VariableAxes.Count > 0)
        End Sub

        Private Shared Sub ReadLayoutFeatureList(fs As FileStream, record As TableRecord, features As HashSet(Of String))
            If record.Length < 10UI Then
                Return
            End If

            Dim tableStart = CLng(record.Offset)
            Dim tableEnd = tableStart + CLng(record.Length)

            fs.Seek(tableStart + 6L, SeekOrigin.Begin)
            Dim featureListOffset = ReadUInt16BE(fs)
            If featureListOffset = 0US Then
                Return
            End If

            Dim featureListPos = tableStart + CLng(featureListOffset)
            If featureListPos + 2L > tableEnd Then
                Return
            End If

            fs.Seek(featureListPos, SeekOrigin.Begin)
            Dim featureCount = ReadUInt16BE(fs)

            For i As Integer = 0 To CInt(featureCount) - 1
                Dim recPos = featureListPos + 2L + CLng(i) * 6L
                If recPos + 6L > tableEnd Then
                    Exit For
                End If

                fs.Seek(recPos, SeekOrigin.Begin)
                Dim tag = ReadTag(fs)
                If IsPrintableAsciiTag(tag) Then
                    features.Add(tag)
                End If
            Next
        End Sub

        Private Shared Function IsPrintableAsciiTag(tag As String) As Boolean
            If String.IsNullOrEmpty(tag) OrElse tag.Length <> 4 Then
                Return False
            End If

            For Each ch As Char In tag
                Dim code = AscW(ch)
                If code < &H20 OrElse code > &H7E Then
                    Return False
                End If
            Next

            Return True
        End Function

        Private Shared Function ReadBytesExact(fs As FileStream, count As Integer) As Byte()
            If count <= 0 OrElse fs.Position + count > fs.Length Then
                Return Nothing
            End If
            Dim buffer(count - 1) As Byte
            Dim totalRead = 0
            While totalRead < count
                Dim read = fs.Read(buffer, totalRead, count - totalRead)
                If read <= 0 Then
                    Return Nothing
                End If
                totalRead += read
            End While
            Return buffer
        End Function

        Private Shared Function ReadTag(fs As FileStream) As String
            Dim bytes = ReadBytesExact(fs, 4)
            If bytes Is Nothing Then
                Return String.Empty
            End If
            Return Encoding.ASCII.GetString(bytes)
        End Function

        Private Shared Function ReadUInt16BE(fs As FileStream) As UShort
            Dim bytes = ReadBytesExact(fs, 2)
            If bytes Is Nothing Then
                Return 0US
            End If
            Return CUShort((CInt(bytes(0)) << 8) Or CInt(bytes(1)))
        End Function

        Private Shared Function ReadInt16BE(fs As FileStream) As Short
            Dim bytes = ReadBytesExact(fs, 2)
            If bytes Is Nothing Then
                Return 0S
            End If
            Return CShort((CInt(bytes(0)) << 8) Or CInt(bytes(1)))
        End Function

        Private Shared Function ReadUInt32BE(fs As FileStream) As UInteger
            Dim bytes = ReadBytesExact(fs, 4)
            If bytes Is Nothing Then
                Return 0UI
            End If
            Return ToUInt32BE(bytes, 0)
        End Function

        Private Shared Function ReadInt32BE(fs As FileStream) As Integer
            Dim bytes = ReadBytesExact(fs, 4)
            If bytes Is Nothing Then
                Return 0
            End If
            Return (CInt(bytes(0)) << 24) Or (CInt(bytes(1)) << 16) Or (CInt(bytes(2)) << 8) Or CInt(bytes(3))
        End Function

        Private Shared Function ReadFixed1616BE(fs As FileStream) As Double
            Dim raw = ReadInt32BE(fs)
            Return CDbl(raw) / 65536.0R
        End Function

        Private Shared Function ToUInt32BE(bytes As Byte(), startIndex As Integer) As UInteger
            Return (CUInt(bytes(startIndex)) << 24) Or
                   (CUInt(bytes(startIndex + 1)) << 16) Or
                   (CUInt(bytes(startIndex + 2)) << 8) Or
                   CUInt(bytes(startIndex + 3))
        End Function

    End Class

End Namespace

