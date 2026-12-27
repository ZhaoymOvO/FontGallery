Option Strict On
Option Explicit On

Imports System.Globalization
Imports System.IO
Imports System.Linq
Imports System.Threading
Imports System.Threading.Tasks
Imports FontGallery.Models
Imports Media = System.Windows.Media
Imports Win = System.Windows

Namespace Services

    ''' <summary>
    ''' Discovers installed system fonts via WPF GlyphTypeface and enriches them with
    ''' OpenType binary metadata, language sampling, and special-character detection.
    ''' </summary>
    Public Class FontDiscoveryService

        Private Const LanguageCoverageThreshold As Double = 0.8R

        Private Shared ReadOnly EnglishUsCulture As CultureInfo = CultureInfo.GetCultureInfo("en-US")
        Private Shared ReadOnly BasicLatinSample As Integer() = CreateCodePointRange(&H41, &H5A).Concat(CreateCodePointRange(&H61, &H7A)).ToArray()
        Private Shared ReadOnly TraditionalChineseSample As Integer() = ToCodePoints("體國學書說對這為發會開關點網語繁")
        Private Shared ReadOnly SimplifiedChineseSample As Integer() = ToCodePoints("体国学书说对这为发会开关点网语简")
        Private Shared ReadOnly JapaneseSample As Integer() = ToCodePoints("あいうえおかきくけこアイウエオカキクケコ")
        Private Shared ReadOnly KoreanSample As Integer() = ToCodePoints("가나다라마바사아자차카타파하한글")
        Private Shared ReadOnly CyrillicSample As Integer() = ToCodePoints("АБВГДЕЖЗИЙКЛМНОП")
        Private Shared ReadOnly GreekSample As Integer() = ToCodePoints("ΑΒΓΔΕΖΗΘΙΚΛΜΝΞΟΠ")
        Private Shared ReadOnly ArabicSample As Integer() = ToCodePoints("ابتثجحخدذرزسشصضط")

        Private Shared ReadOnly EmojiSample As Integer() = {&H1F600, &H1F601, &H1F602, &H1F603, &H1F60D, &H1F525, &H1F44D, &H2764}
        Private Shared ReadOnly PowerlineSample As Integer() = {&HE0A0, &HE0B0, &HE0B2}
        Private Shared ReadOnly NerdFontSample As Integer() = {&HE700, &HF000, &HF013, &HF113, &HF121, &HFC00}
        Private Shared ReadOnly MathSample As Integer() = {&H2200, &H2202, &H2206, &H220F, &H2211, &H221A, &H221E, &H222B, &H2248, &H2260}
        Private Shared ReadOnly BoxDrawingSample As Integer() = {&H2500, &H2502, &H250C, &H2510, &H2514, &H2518, &H251C, &H2524, &H253C}

        ''' <summary>
        ''' Asynchronously enumerates and indexes all installed system font faces.
        ''' Variable Fonts are merged per (LocalPath, FaceIndex); static faces stay independent.
        ''' </summary>
        Public Async Function DiscoverFontsAsync(
            Optional cancellationToken As CancellationToken = Nothing,
            Optional progress As IProgress(Of Integer) = Nothing
        ) As Task(Of List(Of FontEntry))
            Return Await Task.Run(Function() DiscoverFontsInternal(cancellationToken, progress), cancellationToken)
        End Function

        Private Function DiscoverFontsInternal(cancellationToken As CancellationToken, progress As IProgress(Of Integer)) As List(Of FontEntry)
            Dim entriesByKey As New Dictionary(Of String, FontEntry)(StringComparer.OrdinalIgnoreCase)
            Dim lastReportedCount = 0

            For Each family As Media.FontFamily In Media.Fonts.SystemFontFamilies
                cancellationToken.ThrowIfCancellationRequested()

                Dim familyDisplayFallback = If(family.Source, String.Empty)

                For Each typeface As Media.Typeface In family.GetTypefaces()
                    cancellationToken.ThrowIfCancellationRequested()

                    Dim glyph As Media.GlyphTypeface = Nothing
                    If Not typeface.TryGetGlyphTypeface(glyph) OrElse glyph Is Nothing Then
                        Continue For
                    End If

                    Dim fontUri = glyph.FontUri
                    If fontUri Is Nothing OrElse Not fontUri.IsFile Then
                        Continue For
                    End If

                    Dim localPath = fontUri.LocalPath
                    If String.IsNullOrWhiteSpace(localPath) Then
                        Continue For
                    End If

                    Dim faceIndex = ParseFaceIndex(fontUri.Fragment)
                    Dim groupKey = $"{localPath.ToLowerInvariant()}#{faceIndex}"
                    Dim faceName = GetPreferredLocalizedString(glyph.FaceNames, String.Empty)

                    Dim existing As FontEntry = Nothing
                    If entriesByKey.TryGetValue(groupKey, existing) Then
                        If existing.IsVariable AndAlso Not String.IsNullOrWhiteSpace(faceName) Then
                            AddUniqueCaseInsensitive(existing.NamedInstances, faceName)
                        End If
                        Continue For
                    End If

                    Dim otInfo = OpenTypeMetadataReader.ReadFace(localPath, faceIndex)
                    Dim entry = BuildFontEntry(glyph, otInfo, localPath, faceIndex, groupKey, familyDisplayFallback, faceName)
                    entriesByKey(groupKey) = entry

                    If progress IsNot Nothing AndAlso (entriesByKey.Count - lastReportedCount) >= 15 Then
                        lastReportedCount = entriesByKey.Count
                        progress.Report(lastReportedCount)
                    End If
                Next
            Next

            If progress IsNot Nothing AndAlso entriesByKey.Count <> lastReportedCount Then
                progress.Report(entriesByKey.Count)
            End If

            Dim results = entriesByKey.Values.ToList()
            results.Sort(Function(a, b) StringComparer.CurrentCultureIgnoreCase.Compare(a.DisplayName, b.DisplayName))
            Return results
        End Function

        Private Shared Function BuildFontEntry(
            glyph As Media.GlyphTypeface,
            otInfo As OpenTypeFileInfo,
            localPath As String,
            faceIndex As Integer,
            groupKey As String,
            familyFallback As String,
            faceName As String
        ) As FontEntry

            Dim entry As New FontEntry()
            entry.GroupKey = groupKey
            entry.FilePath = localPath
            entry.FaceIndex = faceIndex
            entry.Format = DetermineFormat(localPath, otInfo)
            entry.IsVariable = otInfo.IsVariable

            Dim familyName = GetPreferredLocalizedString(glyph.FamilyNames, familyFallback)
            entry.FamilyName = familyName
            entry.SubfamilyName = If(entry.IsVariable, "Variable", faceName)
            Dim gdiCandidates = CollectGdiFamilyNameCandidates(glyph.Win32FamilyNames, glyph.FamilyNames, familyName, familyFallback)
            entry.GdiFamilyNameCandidates.AddRange(gdiCandidates)
            entry.GdiFamilyName = If(gdiCandidates.Count > 0, gdiCandidates(0), familyName)

            Dim isItalic = (glyph.Style = Win.FontStyles.Italic)
            Dim isOblique = (glyph.Style = Win.FontStyles.Oblique)
            entry.IsItalic = isItalic
            entry.IsOblique = isOblique

            Dim weightClass = If(otInfo.WeightClass > 0, otInfo.WeightClass, glyph.Weight.ToOpenTypeWeight())
            entry.WeightClass = weightClass

            Dim gdiStyle = System.Drawing.FontStyle.Regular
            If glyph.Weight.ToOpenTypeWeight() >= 600 Then
                gdiStyle = gdiStyle Or System.Drawing.FontStyle.Bold
            End If
            If isItalic OrElse isOblique Then
                gdiStyle = gdiStyle Or System.Drawing.FontStyle.Italic
            End If
            entry.GdiStyle = gdiStyle

            If entry.IsVariable Then
                entry.DisplayName = familyName
                entry.VariableAxes.AddRange(otInfo.VariableAxes)
                If Not String.IsNullOrWhiteSpace(faceName) Then
                    AddUniqueCaseInsensitive(entry.NamedInstances, faceName)
                End If
            Else
                If Not String.IsNullOrWhiteSpace(otInfo.FullName) Then
                    entry.DisplayName = otInfo.FullName
                ElseIf String.IsNullOrWhiteSpace(faceName) OrElse String.Equals(faceName, "Regular", StringComparison.OrdinalIgnoreCase) Then
                    entry.DisplayName = familyName
                Else
                    entry.DisplayName = $"{familyName} {faceName}"
                End If
            End If

            ' Metadata strings
            entry.Metadata.FullName = If(Not String.IsNullOrWhiteSpace(otInfo.FullName), otInfo.FullName, entry.DisplayName)
            entry.Metadata.PostScriptName = otInfo.PostScriptName
            entry.Metadata.Version = GetPreferredLocalizedString(glyph.VersionStrings, String.Empty)
            entry.Metadata.Designer = GetPreferredLocalizedString(glyph.DesignerNames, String.Empty)
            entry.Metadata.Manufacturer = GetPreferredLocalizedString(glyph.ManufacturerNames, String.Empty)
            entry.Metadata.Copyright = GetPreferredLocalizedString(glyph.Copyrights, String.Empty)
            entry.Metadata.LicenseDescription = GetPreferredLocalizedString(glyph.LicenseDescriptions, String.Empty)
            entry.Metadata.GlyphCount = glyph.GlyphCount

            ' Typography features sorted alphabetically
            If otInfo.TypographyFeatures.Count > 0 Then
                Dim sortedFeatures = otInfo.TypographyFeatures.ToList()
                sortedFeatures.Sort(StringComparer.Ordinal)
                entry.TypographyFeatures.AddRange(sortedFeatures)
            End If

            ' Language and special-character sampling
            Dim cmap = glyph.CharacterToGlyphMap
            Dim hasBasicLatin = HasCoverage(cmap, BasicLatinSample, LanguageCoverageThreshold)
            SampleLanguages(cmap, hasBasicLatin, entry.Languages)
            SampleSpecialCharacters(cmap, otInfo, entry.SpecialCharacters)

            ' Symbol font detection
            Dim panoseFamilyType = If(otInfo.Panose IsNot Nothing AndAlso otInfo.Panose.Length > 0, CInt(otInfo.Panose(0)), 0)
            entry.IsSymbolFont = glyph.Symbol OrElse panoseFamilyType = 5 OrElse (entry.Languages.Count = 0 AndAlso Not hasBasicLatin)

            ' Categories classification
            ClassifyCategories(entry, otInfo, panoseFamilyType)

            Return entry
        End Function

        Private Shared Sub ClassifyCategories(entry As FontEntry, otInfo As OpenTypeFileInfo, panoseFamilyType As Integer)
            If entry.IsSymbolFont Then
                entry.Categories.Add("symbol")
            End If

            Dim panoseProportion = If(otInfo.Panose IsNot Nothing AndAlso otInfo.Panose.Length > 3, CInt(otInfo.Panose(3)), 0)
            Dim panoseSerifStyle = If(otInfo.Panose IsNot Nothing AndAlso otInfo.Panose.Length > 1, CInt(otInfo.Panose(1)), 0)

            Dim isMono = otInfo.IsFixedPitch OrElse (panoseFamilyType = 2 AndAlso panoseProportion = 9)
            If Not isMono AndAlso panoseFamilyType = 0 Then
                Dim lowerName = entry.FamilyName.ToLowerInvariant()
                If lowerName.Contains("mono") OrElse lowerName.Contains("console") OrElse lowerName.Contains("code") OrElse lowerName.Contains("courier") Then
                    isMono = True
                End If
            End If
            If isMono Then
                entry.Categories.Add("mono")
            End If

            Select Case panoseFamilyType
                Case 2 ' Latin Text
                    If panoseSerifStyle >= 11 AndAlso panoseSerifStyle <= 15 Then
                        entry.Categories.Add("sans")
                    ElseIf panoseSerifStyle >= 2 AndAlso panoseSerifStyle <= 10 Then
                        entry.Categories.Add("serif")
                    End If
                Case 3 ' Latin Hand Written
                    entry.Categories.Add("script")
                Case 4 ' Latin Decorative
                    entry.Categories.Add("display")
            End Select

            If entry.IsItalic OrElse entry.IsOblique Then
                entry.Categories.Add("italic")
            End If
        End Sub

        Private Shared Sub SampleLanguages(cmap As IDictionary(Of Integer, UShort), hasBasicLatin As Boolean, languages As HashSet(Of String))
            If hasBasicLatin Then
                languages.Add("en")
            End If

            Dim hasTrad = HasCoverage(cmap, TraditionalChineseSample, LanguageCoverageThreshold)
            Dim hasSimp = HasCoverage(cmap, SimplifiedChineseSample, LanguageCoverageThreshold)

            If hasTrad Then
                languages.Add("zh-hant")
                languages.Add("zh")
            End If
            If hasSimp Then
                languages.Add("zh-hans")
                languages.Add("zh")
            End If

            If HasCoverage(cmap, JapaneseSample, LanguageCoverageThreshold) Then
                languages.Add("ja")
            End If
            If HasCoverage(cmap, KoreanSample, LanguageCoverageThreshold) Then
                languages.Add("ko")
            End If
            If HasCoverage(cmap, CyrillicSample, LanguageCoverageThreshold) Then
                languages.Add("cyrillic")
            End If
            If HasCoverage(cmap, GreekSample, LanguageCoverageThreshold) Then
                languages.Add("greek")
            End If
            If HasCoverage(cmap, ArabicSample, LanguageCoverageThreshold) Then
                languages.Add("arabic")
            End If
        End Sub

        Private Shared Sub SampleSpecialCharacters(cmap As IDictionary(Of Integer, UShort), otInfo As OpenTypeFileInfo, specialChars As List(Of String))
            Dim hasEmojiGlyphs = HasCoverage(cmap, EmojiSample, 0.5R)
            If otInfo.HasColorTable AndAlso hasEmojiGlyphs Then
                specialChars.Add("Color Emoji")
            ElseIf hasEmojiGlyphs Then
                specialChars.Add("Emoji (Mono)")
            End If

            If HasCoverage(cmap, PowerlineSample, 1.0R) Then
                specialChars.Add("Powerline")
            End If

            If HasCoverage(cmap, NerdFontSample, 0.65R) Then
                specialChars.Add("Nerd Font")
            End If

            If otInfo.HasMathTable OrElse HasCoverage(cmap, MathSample, 0.8R) Then
                specialChars.Add("Math Symbols")
            End If

            If HasCoverage(cmap, BoxDrawingSample, 0.8R) Then
                specialChars.Add("Box Drawing")
            End If
        End Sub

        Private Shared Function HasCoverage(cmap As IDictionary(Of Integer, UShort), sample As Integer(), threshold As Double) As Boolean
            If cmap Is Nothing OrElse sample Is Nothing OrElse sample.Length = 0 Then
                Return False
            End If

            Dim hits = 0
            For Each cp As Integer In sample
                If cmap.ContainsKey(cp) Then
                    hits += 1
                End If
            Next

            Return (CDbl(hits) / CDbl(sample.Length)) >= threshold
        End Function

        Private Shared Function ParseFaceIndex(fragment As String) As Integer
            If String.IsNullOrWhiteSpace(fragment) Then
                Return 0
            End If

            Dim trimmed = fragment.TrimStart("#"c)
            Dim index As Integer
            If Integer.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, index) AndAlso index >= 0 Then
                Return index
            End If
            Return 0
        End Function

        Private Shared Function DetermineFormat(localPath As String, otInfo As OpenTypeFileInfo) As String
            Dim ext = Path.GetExtension(localPath).TrimStart("."c).ToLowerInvariant()
            If Not String.IsNullOrEmpty(ext) Then
                Return ext
            End If
            Return If(otInfo.IsCff, "otf", "ttf")
        End Function

        Private Shared Function CollectGdiFamilyNameCandidates(
            win32FamilyNames As IDictionary(Of CultureInfo, String),
            familyNames As IDictionary(Of CultureInfo, String),
            preferredFamilyName As String,
            familyFallback As String
        ) As List(Of String)
            Dim candidates As New List(Of String)()

            ' Win32 family names must precede typographic FamilyNames so subfamilies
            ' (e.g., "Geource Sans CHS Medium") resolve to the right face instead of Regular.
            AppendLocalizedCandidates(candidates, win32FamilyNames)
            AppendLocalizedCandidates(candidates, familyNames)
            AddUniqueCaseInsensitive(candidates, If(preferredFamilyName, String.Empty).Trim())
            AddUniqueCaseInsensitive(candidates, If(familyFallback, String.Empty).Trim())

            Return candidates
        End Function

        Private Shared Sub AppendLocalizedCandidates(target As List(Of String), dict As IDictionary(Of CultureInfo, String))
            If dict Is Nothing OrElse dict.Count = 0 Then
                Return
            End If

            Dim value As String = Nothing
            If dict.TryGetValue(EnglishUsCulture, value) AndAlso Not String.IsNullOrWhiteSpace(value) Then
                AddUniqueCaseInsensitive(target, value.Trim())
            End If

            If dict.TryGetValue(CultureInfo.CurrentUICulture, value) AndAlso Not String.IsNullOrWhiteSpace(value) Then
                AddUniqueCaseInsensitive(target, value.Trim())
            End If

            If dict.TryGetValue(CultureInfo.InstalledUICulture, value) AndAlso Not String.IsNullOrWhiteSpace(value) Then
                AddUniqueCaseInsensitive(target, value.Trim())
            End If

            For Each kvp In dict
                If Not String.IsNullOrWhiteSpace(kvp.Value) Then
                    AddUniqueCaseInsensitive(target, kvp.Value.Trim())
                End If
            Next
        End Sub

        Private Shared Function GetPreferredLocalizedString(dict As IDictionary(Of CultureInfo, String), fallback As String) As String
            If dict Is Nothing OrElse dict.Count = 0 Then
                Return fallback
            End If

            Dim value As String = Nothing
            If dict.TryGetValue(CultureInfo.CurrentUICulture, value) AndAlso Not String.IsNullOrWhiteSpace(value) Then
                Return value.Trim()
            End If

            Dim englishCulture = CultureInfo.GetCultureInfo("en-US")
            If dict.TryGetValue(englishCulture, value) AndAlso Not String.IsNullOrWhiteSpace(value) Then
                Return value.Trim()
            End If

            For Each kvp In dict
                If Not String.IsNullOrWhiteSpace(kvp.Value) Then
                    Return kvp.Value.Trim()
                End If
            Next

            Return fallback
        End Function

        Private Shared Sub AddUniqueCaseInsensitive(target As List(Of String), value As String)
            If String.IsNullOrWhiteSpace(value) Then
                Return
            End If
            If Not target.Any(Function(item) String.Equals(item, value, StringComparison.OrdinalIgnoreCase)) Then
                target.Add(value)
            End If
        End Sub

        Private Shared Function ToCodePoints(text As String) As Integer()
            Dim list As New List(Of Integer)()
            Dim i = 0
            While i < text.Length
                Dim cp = Char.ConvertToUtf32(text, i)
                list.Add(cp)
                i += If(Char.IsHighSurrogate(text, i), 2, 1)
            End While
            Return list.ToArray()
        End Function

        Private Shared Function CreateCodePointRange(startCode As Integer, endCode As Integer) As Integer()
            Dim count = endCode - startCode + 1
            Dim arr(count - 1) As Integer
            For i As Integer = 0 To count - 1
                arr(i) = startCode + i
            Next
            Return arr
        End Function

    End Class

End Namespace
