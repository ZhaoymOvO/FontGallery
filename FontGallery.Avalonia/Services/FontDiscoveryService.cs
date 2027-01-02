using FontGallery.Models;
using FontGallery.Platform;

namespace FontGallery.Services;

/// <summary>
/// Discovers installed system fonts by enumerating platform font files and enriching them
/// with OpenType binary metadata, cmap language sampling, and special-character detection.
/// Variable Fonts are merged per (path, faceIndex); static faces stay independent.
/// </summary>
public sealed class FontDiscoveryService
{
    private const double LanguageCoverageThreshold = 0.8;

    private static readonly int[] BasicLatinSample =
        Enumerable.Range(0x41, 26).Concat(Enumerable.Range(0x61, 26)).ToArray();
    private static readonly int[] TraditionalChineseSample = ToCodePoints("體國學書說對這為發會開關點網語繁");
    private static readonly int[] SimplifiedChineseSample = ToCodePoints("体国学书说对这为发会开关点网语简");
    private static readonly int[] JapaneseSample = ToCodePoints("あいうえおかきくけこアイウエオカキクケコ");
    private static readonly int[] KoreanSample = ToCodePoints("가나다라마바사아자차카타파하한글");
    private static readonly int[] CyrillicSample = ToCodePoints("АБВГДЕЖЗИЙКЛМНОП");
    private static readonly int[] GreekSample = ToCodePoints("ΑΒΓΔΕΖΗΘΙΚΛΜΝΞΟΠ");
    private static readonly int[] ArabicSample = ToCodePoints("ابتثجحخدذرزسشصضط");

    private static readonly int[] EmojiSample = [0x1F600, 0x1F601, 0x1F602, 0x1F603, 0x1F60D, 0x1F525, 0x1F44D, 0x2764];
    private static readonly int[] PowerlineSample = [0xE0A0, 0xE0B0, 0xE0B2];
    private static readonly int[] NerdFontSample = [0xE700, 0xF000, 0xF013, 0xF113, 0xF121, 0xFC00];
    private static readonly int[] MathSample = [0x2200, 0x2202, 0x2206, 0x220F, 0x2211, 0x221A, 0x221E, 0x222B, 0x2248, 0x2260];
    private static readonly int[] BoxDrawingSample = [0x2500, 0x2502, 0x250C, 0x2510, 0x2514, 0x2518, 0x251C, 0x2524, 0x253C];

    // Union of all sample code points, sorted ascending so OpenTypeMetadataReader only
    // checks these code points instead of materializing full cmap sets for large CJK fonts.
    private static readonly int[] AllSampleCodePoints = BuildAllSampleCodePoints();

    private readonly IFontFileEnumerator _enumerator;

    public FontDiscoveryService(IFontFileEnumerator? enumerator = null) =>
        _enumerator = enumerator ?? FontFileEnumerator.CreateForCurrentPlatform();

    /// <summary>
    /// Asynchronously enumerates and indexes all installed system font faces.
    /// </summary>
    public Task<List<FontEntry>> DiscoverFontsAsync(
        CancellationToken cancellationToken = default,
        IProgress<int>? progress = null) =>
        Task.Run(() => DiscoverFontsInternal(cancellationToken, progress), cancellationToken);

    private List<FontEntry> DiscoverFontsInternal(CancellationToken cancellationToken, IProgress<int>? progress)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var filePaths = _enumerator.EnumerateFontFiles().ToList();
        var entriesByKey = new Dictionary<string, FontEntry>(FontFileEnumerator.PathComparer);
        var mergeLock = new object();
        var lastReportedCount = 0;

        var parallelOptions = new ParallelOptions
        {
            CancellationToken = cancellationToken,
            MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount),
        };

        Parallel.ForEach(filePaths, parallelOptions, filePath =>
        {
            parallelOptions.CancellationToken.ThrowIfCancellationRequested();

            var faces = OpenTypeMetadataReader.ReadAllFaces(
                filePath,
                readCodePoints: true,
                sortedSampleCodePoints: AllSampleCodePoints);

            if (faces.Count == 0)
            {
                return;
            }

            var normalizedPath = OperatingSystem.IsLinux() ? filePath : filePath.ToLowerInvariant();
            List<(string GroupKey, OpenTypeFileInfo Info, FontEntry Entry)>? parsed = null;

            for (var faceIndex = 0; faceIndex < faces.Count; faceIndex++)
            {
                parallelOptions.CancellationToken.ThrowIfCancellationRequested();

                var info = faces[faceIndex];
                if (!info.IsValid)
                {
                    continue;
                }

                var groupKey = $"{normalizedPath}#{faceIndex}";
                var entry = BuildFontEntry(info, filePath, faceIndex, groupKey);
                parsed ??= new List<(string, OpenTypeFileInfo, FontEntry)>(faces.Count);
                parsed.Add((groupKey, info, entry));
            }

            if (parsed is null)
            {
                return;
            }

            int reportCount = -1;
            lock (mergeLock)
            {
                foreach (var (groupKey, info, entry) in parsed)
                {
                    if (entriesByKey.TryGetValue(groupKey, out var existing))
                    {
                        if (existing.IsVariable)
                        {
                            AddUniqueRange(existing.NamedInstances, info.NamedInstanceNames);
                        }
                        continue;
                    }

                    entriesByKey[groupKey] = entry;
                }

                if (progress is not null && entriesByKey.Count - lastReportedCount >= 15)
                {
                    lastReportedCount = entriesByKey.Count;
                    reportCount = lastReportedCount;
                }
            }

            if (reportCount >= 0)
            {
                progress!.Report(reportCount);
            }
        });

        if (progress is not null && entriesByKey.Count != lastReportedCount)
        {
            progress.Report(entriesByKey.Count);
        }

        var results = entriesByKey.Values.ToList();
        results.Sort((a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.DisplayName, b.DisplayName));
        return results;
    }

    private static int[] BuildAllSampleCodePoints() =>
        BasicLatinSample
            .Concat(TraditionalChineseSample)
            .Concat(SimplifiedChineseSample)
            .Concat(JapaneseSample)
            .Concat(KoreanSample)
            .Concat(CyrillicSample)
            .Concat(GreekSample)
            .Concat(ArabicSample)
            .Concat(EmojiSample)
            .Concat(PowerlineSample)
            .Concat(NerdFontSample)
            .Concat(MathSample)
            .Concat(BoxDrawingSample)
            .Distinct()
            .OrderBy(cp => cp)
            .ToArray();

    private static FontEntry BuildFontEntry(OpenTypeFileInfo info, string filePath, int faceIndex, string groupKey)
    {
        var familyFallback = Path.GetFileNameWithoutExtension(filePath);
        var familyName = OpenTypeMetadataReader.GetPreferredName(
            info, 16, OpenTypeMetadataReader.GetPreferredName(info, 1, familyFallback));
        var faceName = OpenTypeMetadataReader.GetPreferredName(
            info, 17, OpenTypeMetadataReader.GetPreferredName(info, 2));

        var entry = new FontEntry
        {
            GroupKey = groupKey,
            FilePath = filePath,
            FaceIndex = faceIndex,
            Scope = FontFileEnumerator.ClassifyScope(filePath),
            Format = DetermineFormat(filePath, info),
            IsVariable = info.IsVariable,
            FamilyName = familyName,
            SubfamilyName = info.IsVariable ? "Variable" : faceName,
            WeightClass = info.WeightClass > 0 ? info.WeightClass : 400,
            IsItalic = info.IsItalic,
            IsOblique = info.IsOblique,
        };

        if (info.IsVariable)
        {
            entry.DisplayName = familyName;
            entry.VariableAxes.AddRange(info.VariableAxes);
            AddUniqueRange(entry.NamedInstances, info.NamedInstanceNames);
        }
        else if (!string.IsNullOrWhiteSpace(info.FullName))
        {
            entry.DisplayName = info.FullName;
        }
        else if (string.IsNullOrWhiteSpace(faceName) || string.Equals(faceName, "Regular", StringComparison.OrdinalIgnoreCase))
        {
            entry.DisplayName = familyName;
        }
        else
        {
            entry.DisplayName = $"{familyName} {faceName}";
        }

        entry.Metadata.FullName = !string.IsNullOrWhiteSpace(info.FullName) ? info.FullName : entry.DisplayName;
        entry.Metadata.PostScriptName = info.PostScriptName;
        entry.Metadata.Version = OpenTypeMetadataReader.GetPreferredName(info, 5);
        entry.Metadata.Designer = OpenTypeMetadataReader.GetPreferredName(info, 9);
        entry.Metadata.Manufacturer = OpenTypeMetadataReader.GetPreferredName(info, 8);
        entry.Metadata.Copyright = OpenTypeMetadataReader.GetPreferredName(info, 0);
        entry.Metadata.LicenseDescription = OpenTypeMetadataReader.GetPreferredName(info, 13);
        entry.Metadata.LicenseUrl = OpenTypeMetadataReader.GetPreferredName(info, 14);
        entry.Metadata.GlyphCount = info.GlyphCount;

        if (info.TypographyFeatures.Count > 0)
        {
            entry.TypographyFeatures.AddRange(info.TypographyFeatures.OrderBy(t => t, StringComparer.Ordinal));
        }

        var codePoints = info.CodePoints ?? new HashSet<int>();
        var hasBasicLatin = HasCoverage(codePoints, BasicLatinSample, LanguageCoverageThreshold);
        SampleLanguages(codePoints, hasBasicLatin, entry.Languages);
        SampleSpecialCharacters(codePoints, info, entry.SpecialCharacters);

        var panoseFamilyType = info.Panose.Length > 0 ? info.Panose[0] : 0;
        entry.IsSymbolFont = panoseFamilyType == 5 || (entry.Languages.Count == 0 && !hasBasicLatin);

        ClassifyCategories(entry, info, panoseFamilyType);
        return entry;
    }

    private static void ClassifyCategories(FontEntry entry, OpenTypeFileInfo info, int panoseFamilyType)
    {
        if (entry.IsSymbolFont)
        {
            entry.Categories.Add("symbol");
        }

        var panoseProportion = info.Panose.Length > 3 ? info.Panose[3] : 0;
        var panoseSerifStyle = info.Panose.Length > 1 ? info.Panose[1] : 0;

        var isMono = info.IsFixedPitch || (panoseFamilyType == 2 && panoseProportion == 9);
        if (!isMono && panoseFamilyType == 0)
        {
            var lowerName = entry.FamilyName.ToLowerInvariant();
            if (lowerName.Contains("mono") || lowerName.Contains("console") || lowerName.Contains("code") || lowerName.Contains("courier"))
            {
                isMono = true;
            }
        }
        if (isMono)
        {
            entry.Categories.Add("mono");
        }

        switch (panoseFamilyType)
        {
            case 2: // Latin Text
                if (panoseSerifStyle is >= 11 and <= 15)
                {
                    entry.Categories.Add("sans");
                }
                else if (panoseSerifStyle is >= 2 and <= 10)
                {
                    entry.Categories.Add("serif");
                }
                break;
            case 3: // Latin Hand Written
                entry.Categories.Add("script");
                break;
            case 4: // Latin Decorative
                entry.Categories.Add("display");
                break;
        }

        if (entry.IsItalic || entry.IsOblique)
        {
            entry.Categories.Add("italic");
        }
    }

    private static void SampleLanguages(HashSet<int> codePoints, bool hasBasicLatin, HashSet<string> languages)
    {
        if (hasBasicLatin)
        {
            languages.Add("en");
        }

        if (HasCoverage(codePoints, TraditionalChineseSample, LanguageCoverageThreshold))
        {
            languages.Add("zh-hant");
            languages.Add("zh");
        }
        if (HasCoverage(codePoints, SimplifiedChineseSample, LanguageCoverageThreshold))
        {
            languages.Add("zh-hans");
            languages.Add("zh");
        }
        if (HasCoverage(codePoints, JapaneseSample, LanguageCoverageThreshold))
        {
            languages.Add("ja");
        }
        if (HasCoverage(codePoints, KoreanSample, LanguageCoverageThreshold))
        {
            languages.Add("ko");
        }
        if (HasCoverage(codePoints, CyrillicSample, LanguageCoverageThreshold))
        {
            languages.Add("cyrillic");
        }
        if (HasCoverage(codePoints, GreekSample, LanguageCoverageThreshold))
        {
            languages.Add("greek");
        }
        if (HasCoverage(codePoints, ArabicSample, LanguageCoverageThreshold))
        {
            languages.Add("arabic");
        }
    }

    private static void SampleSpecialCharacters(HashSet<int> codePoints, OpenTypeFileInfo info, List<string> specialChars)
    {
        var hasEmojiGlyphs = HasCoverage(codePoints, EmojiSample, 0.5);
        if (info.HasColorTable && hasEmojiGlyphs)
        {
            specialChars.Add("Color Emoji");
        }
        else if (hasEmojiGlyphs)
        {
            specialChars.Add("Emoji (Mono)");
        }

        if (HasCoverage(codePoints, PowerlineSample, 1.0))
        {
            specialChars.Add("Powerline");
        }
        if (HasCoverage(codePoints, NerdFontSample, 0.65))
        {
            specialChars.Add("Nerd Font");
        }
        if (info.HasMathTable || HasCoverage(codePoints, MathSample, 0.8))
        {
            specialChars.Add("Math Symbols");
        }
        if (HasCoverage(codePoints, BoxDrawingSample, 0.8))
        {
            specialChars.Add("Box Drawing");
        }
    }

    private static bool HasCoverage(HashSet<int> codePoints, int[] sample, double threshold)
    {
        if (sample.Length == 0)
        {
            return false;
        }
        var hits = sample.Count(codePoints.Contains);
        return (double)hits / sample.Length >= threshold;
    }

    private static string DetermineFormat(string filePath, OpenTypeFileInfo info)
    {
        var ext = Path.GetExtension(filePath).TrimStart('.').ToLowerInvariant();
        if (!string.IsNullOrEmpty(ext))
        {
            return ext;
        }
        return info.IsCff ? "otf" : "ttf";
    }

    private static void AddUniqueRange(List<string> target, IEnumerable<string> values)
    {
        foreach (var value in values)
        {
            if (!string.IsNullOrWhiteSpace(value) &&
                !target.Any(item => string.Equals(item, value, StringComparison.OrdinalIgnoreCase)))
            {
                target.Add(value);
            }
        }
    }

    private static int[] ToCodePoints(string text)
    {
        var list = new List<int>();
        var i = 0;
        while (i < text.Length)
        {
            list.Add(char.ConvertToUtf32(text, i));
            i += char.IsHighSurrogate(text, i) ? 2 : 1;
        }
        return list.ToArray();
    }
}