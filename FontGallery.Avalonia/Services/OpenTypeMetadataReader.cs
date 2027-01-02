using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using FontGallery.Models;

namespace FontGallery.Services;

/// <summary>
/// One localized name-table record: BCP-47-ish language tag, value, and platform priority
/// (Windows Unicode en-US = 4, other Windows Unicode = 3, Unicode platform = 2, Mac Roman = 1).
/// </summary>
public sealed record LocalizedName(string Language, string Value, int Priority);

/// <summary>
/// Parsed binary metadata extracted directly from an OpenType/TrueType sfnt face.
/// </summary>
public class OpenTypeFileInfo
{
    public bool IsValid { get; set; }
    public bool IsCff { get; set; }
    public bool IsVariable { get; set; }
    public List<VariableAxisInfo> VariableAxes { get; set; } = new();
    public int WeightClass { get; set; }
    public byte[] Panose { get; set; } = new byte[10];
    public ushort FsSelection { get; set; }
    public bool IsFixedPitch { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string PostScriptName { get; set; } = string.Empty;
    public HashSet<string> TypographyFeatures { get; set; } = new(StringComparer.Ordinal);
    public bool HasColorTable { get; set; }
    public bool HasMathTable { get; set; }
    public int GlyphCount { get; set; }
    public ushort UnitsPerEm { get; set; }
    public Dictionary<ushort, List<LocalizedName>> LocalizedNames { get; set; } = new();
    public List<string> NamedInstanceNames { get; set; } = new();

    /// <summary>cmap coverage; populated only when ReadFace is called with readCodePoints.</summary>
    public HashSet<int>? CodePoints { get; set; }

    public bool IsItalic => (FsSelection & 0x0001) != 0;
    public bool IsOblique => (FsSelection & 0x0200) != 0;
}

/// <summary>
/// Lightweight OpenType/TrueType binary table reader (zero third-party dependencies).
/// Reads TTC/OTC headers, fvar, OS/2, post, name, GSUB, GPOS, color tables, and MATH.
/// </summary>
public static class OpenTypeMetadataReader
{
    private readonly record struct TableRecord(uint Offset, uint Length);

    /// <summary>
    /// Maps common OpenType layout feature tags to human-readable descriptions.
    /// </summary>
    public static IReadOnlyDictionary<string, string> FeatureDisplayNames { get; } = CreateFeatureDisplayNames();

    private static Dictionary<string, string> CreateFeatureDisplayNames()
    {
        var dict = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["liga"] = "Standard Ligatures",
            ["dlig"] = "Discretionary Ligatures",
            ["hlig"] = "Historical Ligatures",
            ["clig"] = "Contextual Ligatures",
            ["calt"] = "Contextual Alternates",
            ["kern"] = "Kerning",
            ["smcp"] = "Small Capitals",
            ["c2sc"] = "Small Capitals From Capitals",
            ["tnum"] = "Tabular Figures",
            ["pnum"] = "Proportional Figures",
            ["onum"] = "Oldstyle Figures",
            ["lnum"] = "Lining Figures",
            ["zero"] = "Slashed Zero",
            ["frac"] = "Fractions",
            ["sups"] = "Superscript",
            ["subs"] = "Subscript",
            ["swsh"] = "Swash",
            ["salt"] = "Stylistic Alternates",
            ["locl"] = "Localized Forms",
            ["mark"] = "Mark Positioning",
            ["mkmk"] = "Mark to Mark Positioning",
            ["vert"] = "Vertical Writing",
            ["vrt2"] = "Vertical Alternates and Rotation",
        };

        for (var i = 1; i <= 20; i++)
        {
            dict.Add($"ss{i:00}", $"Stylistic Set {i}");
        }

        return dict;
    }

    /// <summary>
    /// Reads OpenType metadata for the specified font file and TTC/OTC face index.
    /// Returns a safe default object if the file is inaccessible or malformed.
    /// </summary>
    public static OpenTypeFileInfo ReadFace(string filePath, int faceIndex, bool readCodePoints = false)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return new OpenTypeFileInfo();
        }

        try
        {
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (fs.Length < 12)
            {
                return new OpenTypeFileInfo();
            }

            long sfntOffset = 0;
            var headerTag = ReadTag(fs);

            if (headerTag == "ttcf")
            {
                // TrueType/OpenType Collection header: tag(4), majorVersion(2), minorVersion(2), numFonts(4)
                fs.Seek(8, SeekOrigin.Begin);
                var numFonts = ReadUInt32BE(fs);
                if (faceIndex < 0 || (long)faceIndex >= (long)numFonts)
                {
                    return new OpenTypeFileInfo();
                }
                var offsetPos = 12L + (long)faceIndex * 4L;
                if (offsetPos + 4 > fs.Length)
                {
                    return new OpenTypeFileInfo();
                }
                fs.Seek(offsetPos, SeekOrigin.Begin);
                sfntOffset = (long)ReadUInt32BE(fs);
            }
            else if (faceIndex != 0)
            {
                return new OpenTypeFileInfo();
            }

            return ReadFaceFromStream(fs, sfntOffset, readCodePoints, sortedSampleCodePoints: null);
        }
        catch (IOException)
        {
            return new OpenTypeFileInfo();
        }
        catch (UnauthorizedAccessException)
        {
            return new OpenTypeFileInfo();
        }
        catch (InvalidDataException)
        {
            return new OpenTypeFileInfo();
        }
        catch (ArgumentException)
        {
            return new OpenTypeFileInfo();
        }
    }

    /// <summary>
    /// Reads OpenType metadata for all faces in a font file using a single open stream.
    /// When <paramref name="sortedSampleCodePoints"/> is supplied (must be sorted ascending),
    /// only those code points are checked against the cmap table instead of materializing
    /// every mapped code point in the font.
    /// </summary>
    public static List<OpenTypeFileInfo> ReadAllFaces(
        string filePath,
        bool readCodePoints = false,
        int[]? sortedSampleCodePoints = null)
    {
        var results = new List<OpenTypeFileInfo>();
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return results;
        }

        var normalizedSamples = EnsureSorted(sortedSampleCodePoints);

        try
        {
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (fs.Length < 12)
            {
                return results;
            }

            var headerTag = ReadTag(fs);
            if (headerTag == "ttcf")
            {
                fs.Seek(8, SeekOrigin.Begin);
                var numFonts = ReadUInt32BE(fs);
                var maxPossibleFaces = (fs.Length - 12L) / 4L;
                var faceCount = (int)Math.Min((long)numFonts, Math.Min(maxPossibleFaces, int.MaxValue));
                if (faceCount <= 0)
                {
                    return results;
                }

                var offsets = new long[faceCount];
                for (var i = 0; i < faceCount; i++)
                {
                    offsets[i] = (long)ReadUInt32BE(fs);
                }

                results.Capacity = faceCount;
                for (var i = 0; i < faceCount; i++)
                {
                    results.Add(ReadFaceFromStream(fs, offsets[i], readCodePoints, normalizedSamples));
                }
            }
            else
            {
                results.Add(ReadFaceFromStream(fs, 0, readCodePoints, normalizedSamples));
            }
        }
        catch (IOException)
        {
            return results;
        }
        catch (UnauthorizedAccessException)
        {
            return results;
        }
        catch (InvalidDataException)
        {
            return results;
        }
        catch (ArgumentException)
        {
            return results;
        }

        return results;
    }

    private static OpenTypeFileInfo ReadFaceFromStream(
        FileStream fs,
        long sfntOffset,
        bool readCodePoints,
        int[]? sortedSampleCodePoints)
    {
        var info = new OpenTypeFileInfo();
        if (sfntOffset < 0 || sfntOffset + 12 > fs.Length)
        {
            return info;
        }

        fs.Seek(sfntOffset, SeekOrigin.Begin);
        var sfntVersionBytes = ReadBytesExact(fs, 4);
        if (sfntVersionBytes is null)
        {
            return info;
        }

        var sfntVersionTag = Encoding.ASCII.GetString(sfntVersionBytes);
        var sfntVersionNum = ToUInt32BE(sfntVersionBytes, 0);
        info.IsCff = sfntVersionTag == "OTTO";

        var isValidSfnt = info.IsCff || sfntVersionNum == 0x10000u || sfntVersionTag == "true" || sfntVersionTag == "typ1";
        if (!isValidSfnt)
        {
            return info;
        }

        var numTables = ReadUInt16BE(fs);
        fs.Seek(6, SeekOrigin.Current); // searchRange, entrySelector, rangeShift

        var tables = new Dictionary<string, TableRecord>(StringComparer.Ordinal);
        for (var i = 0; i < (int)numTables; i++)
        {
            if (fs.Position + 16 > fs.Length)
            {
                break;
            }
            var tag = ReadTag(fs);
            fs.Seek(4, SeekOrigin.Current); // checkSum
            var offset = ReadUInt32BE(fs);
            var length = ReadUInt32BE(fs);

            if ((long)offset >= 0 && (long)offset + (long)length <= fs.Length)
            {
                tables[tag] = new TableRecord(offset, length);
            }
        }

        info.IsValid = true;
        info.HasColorTable = tables.ContainsKey("COLR") || tables.ContainsKey("CBDT") || tables.ContainsKey("sbix") || tables.ContainsKey("SVG ");
        info.HasMathTable = tables.ContainsKey("MATH");

        if (tables.TryGetValue("OS/2", out var os2))
        {
            ReadOs2Table(fs, os2, info);
        }

        if (tables.TryGetValue("post", out var post))
        {
            ReadPostTable(fs, post, info);
        }

        var nameById = new Dictionary<ushort, string>();
        if (tables.TryGetValue("name", out var name))
        {
            nameById = ReadNameTable(fs, name, info);
            if (nameById.TryGetValue(4, out var fullName))
            {
                info.FullName = fullName;
            }
            if (nameById.TryGetValue(6, out var postScriptName))
            {
                info.PostScriptName = postScriptName;
            }
        }

        if (tables.TryGetValue("maxp", out var maxp))
        {
            ReadMaxpTable(fs, maxp, info);
        }

        if (tables.TryGetValue("head", out var head))
        {
            ReadHeadTable(fs, head, info);
        }

        if ((readCodePoints || sortedSampleCodePoints is not null) && tables.TryGetValue("cmap", out var cmap))
        {
            info.CodePoints = ReadCmapTable(fs, cmap, sortedSampleCodePoints);
        }

        if (tables.TryGetValue("fvar", out var fvar))
        {
            ReadFvarTable(fs, fvar, nameById, info);
        }

        if (tables.TryGetValue("GSUB", out var gsub))
        {
            ReadLayoutFeatureList(fs, gsub, info.TypographyFeatures);
        }

        if (tables.TryGetValue("GPOS", out var gpos))
        {
            ReadLayoutFeatureList(fs, gpos, info.TypographyFeatures);
        }

        return info;
    }

    /// <summary>
    /// Reads the number of faces in a TTC/OTC file; returns 1 for single-face sfnt files
    /// and 0 for inaccessible/unrecognized files.
    /// </summary>
    public static int ReadFaceCount(string filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            return 0;
        }

        try
        {
            using var fs = new FileStream(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (fs.Length < 12)
            {
                return 0;
            }

            if (ReadTag(fs) != "ttcf")
            {
                return 1;
            }

            fs.Seek(8, SeekOrigin.Begin);
            var numFonts = ReadUInt32BE(fs);
            return numFonts > int.MaxValue ? int.MaxValue : (int)numFonts;
        }
        catch (IOException)
        {
            return 0;
        }
        catch (UnauthorizedAccessException)
        {
            return 0;
        }
        catch (ArgumentException)
        {
            return 0;
        }
    }

    private static void ReadOs2Table(FileStream fs, TableRecord record, OpenTypeFileInfo info)
    {
        if (record.Length < 42u)
        {
            return;
        }

        fs.Seek((long)record.Offset + 4L, SeekOrigin.Begin);
        info.WeightClass = (int)ReadUInt16BE(fs);

        fs.Seek((long)record.Offset + 32L, SeekOrigin.Begin);
        var panose = ReadBytesExact(fs, 10);
        if (panose is not null)
        {
            info.Panose = panose;
        }

        if (record.Length >= 64u)
        {
            fs.Seek((long)record.Offset + 62L, SeekOrigin.Begin);
            info.FsSelection = ReadUInt16BE(fs);
        }
    }

    private static void ReadPostTable(FileStream fs, TableRecord record, OpenTypeFileInfo info)
    {
        if (record.Length < 16u)
        {
            return;
        }

        fs.Seek((long)record.Offset + 12L, SeekOrigin.Begin);
        var isFixedPitch = ReadUInt32BE(fs);
        info.IsFixedPitch = isFixedPitch != 0u;
    }

    private static Dictionary<ushort, string> ReadNameTable(FileStream fs, TableRecord record, OpenTypeFileInfo info)
    {
        var result = new Dictionary<ushort, string>();
        if (record.Length < 6u)
        {
            return result;
        }

        var bestPriority = new Dictionary<ushort, int>();
        fs.Seek((long)record.Offset, SeekOrigin.Begin);
        var format = ReadUInt16BE(fs);
        if (format > 1)
        {
            return result;
        }

        var count = ReadUInt16BE(fs);
        var stringOffset = ReadUInt16BE(fs);
        var stringStorageStart = (long)record.Offset + (long)stringOffset;
        var tableEnd = (long)record.Offset + (long)record.Length;

        if (stringStorageStart > tableEnd)
        {
            return result;
        }

        for (var i = 0; i < (int)count; i++)
        {
            var recPos = (long)record.Offset + 6L + (long)i * 12L;
            if (recPos + 12L > tableEnd)
            {
                break;
            }

            fs.Seek(recPos, SeekOrigin.Begin);
            var platformId = ReadUInt16BE(fs);
            var encodingId = ReadUInt16BE(fs);
            var languageId = ReadUInt16BE(fs);
            var nameId = ReadUInt16BE(fs);
            var strLength = ReadUInt16BE(fs);
            var strOffset = ReadUInt16BE(fs);

            var priority = GetNameRecordPriority(platformId, encodingId, languageId);
            if (priority <= 0)
            {
                continue;
            }

            var strPos = stringStorageStart + (long)strOffset;
            if (strLength == 0 || strPos < stringStorageStart || strPos + (long)strLength > tableEnd)
            {
                continue;
            }

            fs.Seek(strPos, SeekOrigin.Begin);
            var strBytes = ReadBytesExact(fs, (int)strLength);
            if (strBytes is null)
            {
                continue;
            }

            var decoded = platformId is 3 or 0
                ? Encoding.BigEndianUnicode.GetString(strBytes)
                : Encoding.Latin1.GetString(strBytes);

            decoded = decoded.Trim().Trim('\0');
            if (string.IsNullOrEmpty(decoded))
            {
                continue;
            }

            var language = LanguageTag(platformId, languageId);
            if (!info.LocalizedNames.TryGetValue(nameId, out var list))
            {
                list = new List<LocalizedName>();
                info.LocalizedNames[nameId] = list;
            }
            var existingSameLanguage = list.FindIndex(n => string.Equals(n.Language, language, StringComparison.OrdinalIgnoreCase));
            if (existingSameLanguage >= 0)
            {
                if (priority > list[existingSameLanguage].Priority)
                {
                    list[existingSameLanguage] = new LocalizedName(language, decoded, priority);
                }
            }
            else
            {
                list.Add(new LocalizedName(language, decoded, priority));
            }

            if (bestPriority.TryGetValue(nameId, out var existingPriority) && priority <= existingPriority)
            {
                continue;
            }

            result[nameId] = decoded;
            bestPriority[nameId] = priority;
        }

        return result;
    }

    /// <summary>
    /// Selects a localized name: current UI culture, then en-US/en, then highest platform priority.
    /// </summary>
    public static string GetPreferredName(OpenTypeFileInfo info, ushort nameId, string fallback = "")
    {
        if (!info.LocalizedNames.TryGetValue(nameId, out var list) || list.Count == 0)
        {
            return fallback;
        }

        var current = CultureInfo.CurrentUICulture.Name;
        foreach (var n in list)
        {
            if (string.Equals(n.Language, current, StringComparison.OrdinalIgnoreCase))
            {
                return n.Value;
            }
        }
        foreach (var n in list)
        {
            if (string.Equals(n.Language, "en-US", StringComparison.OrdinalIgnoreCase))
            {
                return n.Value;
            }
        }
        foreach (var n in list)
        {
            if (string.Equals(n.Language, "en", StringComparison.OrdinalIgnoreCase))
            {
                return n.Value;
            }
        }
        return list.OrderByDescending(n => n.Priority).First().Value;
    }

    private static string LanguageTag(ushort platformId, ushort languageId)
    {
        if (platformId is 0 or 3)
        {
            try
            {
                return new CultureInfo(languageId).Name;
            }
            catch (CultureNotFoundException)
            {
                return languageId == 0 ? "en" : $"und-{languageId:x4}";
            }
        }

        // Macintosh platform: only the common languages matter (priority 1 records rarely win).
        return languageId switch
        {
            0 => "en",
            11 => "ja",
            19 => "zh-Hant",
            23 => "ko",
            _ => $"mac-{languageId}",
        };
    }

    private static void ReadMaxpTable(FileStream fs, TableRecord record, OpenTypeFileInfo info)
    {
        if (record.Length < 6u)
        {
            return;
        }
        fs.Seek((long)record.Offset + 4L, SeekOrigin.Begin);
        info.GlyphCount = ReadUInt16BE(fs);
    }

    private static void ReadHeadTable(FileStream fs, TableRecord record, OpenTypeFileInfo info)
    {
        if (record.Length < 54u)
        {
            return;
        }
        fs.Seek((long)record.Offset + 18L, SeekOrigin.Begin);
        info.UnitsPerEm = ReadUInt16BE(fs);
    }

    /// <summary>
    /// Reads cmap coverage (format 4 BMP and format 12 full Unicode), preferring the
    /// UCS-4 subtable. The whole table is read into memory once so parsing never seeks
    /// per code point (important on slow filesystems such as WSL 9p mounts).
    /// Returns null when no supported subtable exists.
    /// </summary>
    private static HashSet<int>? ReadCmapTable(FileStream fs, TableRecord record, int[]? sortedSampleCodePoints)
    {
        if (record.Length < 4u || record.Length > 64_000_000u)
        {
            return null;
        }

        fs.Seek((long)record.Offset, SeekOrigin.Begin);
        var data = ReadBytesExact(fs, (int)record.Length);
        if (data is null)
        {
            return null;
        }

        var numTables = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(2));
        int format12Offset = -1;
        int format4Offset = -1;
        for (var i = 0; i < numTables; i++)
        {
            var recPos = 4 + i * 8;
            if (recPos + 8 > data.Length)
            {
                break;
            }
            var platformId = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(recPos));
            var encodingId = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(recPos + 2));
            var subtableOffset = (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(recPos + 4));
            if (subtableOffset + 2 > data.Length)
            {
                continue;
            }

            if (platformId == 0 && encodingId is 4 or 6 || platformId == 3 && encodingId == 10)
            {
                if (format12Offset < 0) format12Offset = subtableOffset;
            }
            else if (platformId == 0 && encodingId == 3 || platformId == 3 && encodingId == 1)
            {
                if (format4Offset < 0) format4Offset = subtableOffset;
            }
        }

        if (format12Offset >= 0)
        {
            var full = ParseCmapFormat12(data, format12Offset, sortedSampleCodePoints);
            if (full is not null)
            {
                return full;
            }
        }
        if (format4Offset >= 0)
        {
            return ParseCmapFormat4(data, format4Offset, sortedSampleCodePoints);
        }
        return null;
    }

    private static HashSet<int>? ParseCmapFormat12(byte[] data, int offset, int[]? sortedSamples)
    {
        if (offset + 16 > data.Length)
        {
            return null;
        }
        if (BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(offset)) != 12)
        {
            return null;
        }
        var length = (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(offset + 4));
        var numGroups = (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(offset + 12));
        var subtableEnd = (int)Math.Min((long)offset + length, data.Length);

        var points = new HashSet<int>();
        for (var i = 0; i < numGroups; i++)
        {
            var pos = offset + 16 + i * 12;
            if (pos + 12 > subtableEnd)
            {
                break;
            }
            var startChar = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(pos));
            var endChar = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(pos + 4));
            var startGlyph = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(pos + 8));
            if (endChar < startChar || endChar > 0x10FFFF)
            {
                continue;
            }

            if (sortedSamples is not null)
            {
                var idx = LowerBound(sortedSamples, (int)startChar);
                while (idx < sortedSamples.Length && sortedSamples[idx] <= (int)endChar)
                {
                    var cp = sortedSamples[idx];
                    if ((long)startGlyph + (cp - (long)startChar) != 0)
                    {
                        points.Add(cp);
                    }
                    idx++;
                }
            }
            else
            {
                for (var cp = (long)startChar; cp <= (long)endChar; cp++)
                {
                    if (startGlyph + (cp - startChar) != 0)
                    {
                        points.Add((int)cp);
                    }
                    if (points.Count > 1_000_000)
                    {
                        return points;
                    }
                }
            }
        }
        return points;
    }

    private static HashSet<int>? ParseCmapFormat4(byte[] data, int offset, int[]? sortedSamples)
    {
        if (offset + 14 > data.Length)
        {
            return null;
        }
        if (BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(offset)) != 4)
        {
            return null;
        }
        var length = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(offset + 2));
        var segCount = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(offset + 6)) / 2;
        if (segCount == 0)
        {
            return null;
        }
        var subtableEnd = (int)Math.Min((long)offset + length, data.Length);

        var endCodePos = offset + 14;
        var startCodePos = endCodePos + segCount * 2 + 2; // reservedPad
        var idDeltaPos = startCodePos + segCount * 2;
        var idRangeOffsetPos = idDeltaPos + segCount * 2;
        if (idRangeOffsetPos + segCount * 2 > subtableEnd)
        {
            return null;
        }

        var points = new HashSet<int>();
        for (var s = 0; s < segCount; s++)
        {
            var start = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(startCodePos + s * 2));
            var end = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(endCodePos + s * 2));
            var idDelta = (short)BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(idDeltaPos + s * 2));
            var idRangeOffset = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(idRangeOffsetPos + s * 2));
            if (start > end)
            {
                continue;
            }

            if (sortedSamples is not null)
            {
                var idx = LowerBound(sortedSamples, start);
                while (idx < sortedSamples.Length && sortedSamples[idx] <= end)
                {
                    var cp = sortedSamples[idx];
                    if (TryResolveFormat4Glyph(data, subtableEnd, idRangeOffsetPos, s, start, idDelta, idRangeOffset, cp, out var glyph) && glyph != 0)
                    {
                        points.Add(cp);
                    }
                    idx++;
                }
            }
            else
            {
                for (int cp = start; cp <= end; cp++)
                {
                    if (!TryResolveFormat4Glyph(data, subtableEnd, idRangeOffsetPos, s, start, idDelta, idRangeOffset, cp, out var glyph))
                    {
                        break;
                    }
                    if (glyph != 0)
                    {
                        points.Add(cp);
                    }
                }
            }
        }
        return points;
    }

    private static bool TryResolveFormat4Glyph(
        byte[] data,
        int subtableEnd,
        int idRangeOffsetPos,
        int segIndex,
        int start,
        short idDelta,
        ushort idRangeOffset,
        int cp,
        out int glyph)
    {
        if (idRangeOffset == 0)
        {
            glyph = (cp + idDelta) & 0xFFFF;
            return true;
        }

        var glyphPos = idRangeOffsetPos + segIndex * 2 + idRangeOffset + 2 * (cp - start);
        if (glyphPos + 2 > subtableEnd)
        {
            glyph = 0;
            return false;
        }
        glyph = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(glyphPos));
        if (glyph != 0)
        {
            glyph = (glyph + idDelta) & 0xFFFF;
        }
        return true;
    }

    private static int[]? EnsureSorted(int[]? codePoints)
    {
        if (codePoints is null || codePoints.Length <= 1)
        {
            return codePoints;
        }
        for (var i = 1; i < codePoints.Length; i++)
        {
            if (codePoints[i] < codePoints[i - 1])
            {
                var copy = (int[])codePoints.Clone();
                Array.Sort(copy);
                return copy;
            }
        }
        return codePoints;
    }

    private static int LowerBound(int[] sorted, int target)
    {
        int lo = 0, hi = sorted.Length;
        while (lo < hi)
        {
            var mid = lo + ((hi - lo) >> 1);
            if (sorted[mid] < target)
            {
                lo = mid + 1;
            }
            else
            {
                hi = mid;
            }
        }
        return lo;
    }

    private static int GetNameRecordPriority(ushort platformId, ushort encodingId, ushort languageId)
    {
        if (platformId == 3 && (encodingId == 1 || encodingId == 10))
        {
            if (languageId == 0x409)
            {
                return 4; // Windows Unicode English (US)
            }
            return 3; // Other Windows Unicode
        }
        if (platformId == 0)
        {
            return 2; // Unicode platform
        }
        if (platformId == 1 && encodingId == 0)
        {
            if (languageId == 0)
            {
                return 1; // Mac Roman English
            }
        }
        return 0;
    }

    private static void ReadFvarTable(FileStream fs, TableRecord record, Dictionary<ushort, string> nameById, OpenTypeFileInfo info)
    {
        if (record.Length < 16u)
        {
            return;
        }

        var tableStart = (long)record.Offset;
        var tableEnd = tableStart + (long)record.Length;

        fs.Seek(tableStart, SeekOrigin.Begin);
        var majorVersion = ReadUInt16BE(fs);
        if (majorVersion != 1)
        {
            return;
        }

        fs.Seek(2, SeekOrigin.Current); // minorVersion
        var axesArrayOffset = ReadUInt16BE(fs);
        fs.Seek(2, SeekOrigin.Current); // reserved
        var axisCount = ReadUInt16BE(fs);
        var axisSize = ReadUInt16BE(fs);

        if (axisCount == 0 || axisSize < 20)
        {
            return;
        }

        var axesStart = tableStart + (long)axesArrayOffset;
        for (var i = 0; i < (int)axisCount; i++)
        {
            var pos = axesStart + (long)i * (long)axisSize;
            if (pos + 20L > tableEnd)
            {
                break;
            }

            fs.Seek(pos, SeekOrigin.Begin);
            var tag = ReadTag(fs);
            var minVal = ReadFixed1616BE(fs);
            var defaultVal = ReadFixed1616BE(fs);
            var maxVal = ReadFixed1616BE(fs);
            fs.Seek(2, SeekOrigin.Current); // flags
            var axisNameId = ReadUInt16BE(fs);

            if (!nameById.TryGetValue(axisNameId, out var axisName) || string.IsNullOrWhiteSpace(axisName))
            {
                axisName = VariableAxisInfo.GetStandardAxisName(tag);
            }

            info.VariableAxes.Add(new VariableAxisInfo
            {
                Tag = tag,
                Name = axisName,
                MinValue = minVal,
                DefaultValue = defaultVal,
                MaxValue = maxVal,
            });
        }

        // Named instances (fvar header offsets 12/14); names resolved via the name table.
        fs.Seek(tableStart + 12L, SeekOrigin.Begin);
        var instanceCount = ReadUInt16BE(fs);
        var instanceSize = ReadUInt16BE(fs);
        var minInstanceSize = 4 + 4 * (long)axisCount;
        var instancesStart = axesStart + (long)axisCount * axisSize;
        if (instanceSize >= minInstanceSize)
        {
            for (var i = 0; i < (int)instanceCount; i++)
            {
                var pos = instancesStart + (long)i * instanceSize;
                if (pos + minInstanceSize > tableEnd)
                {
                    break;
                }
                fs.Seek(pos, SeekOrigin.Begin);
                var subfamilyNameId = ReadUInt16BE(fs);
                if (nameById.TryGetValue(subfamilyNameId, out var instanceName) && !string.IsNullOrWhiteSpace(instanceName))
                {
                    info.NamedInstanceNames.Add(instanceName);
                }
            }
        }

        info.IsVariable = info.VariableAxes.Count > 0;
    }

    private static void ReadLayoutFeatureList(FileStream fs, TableRecord record, HashSet<string> features)
    {
        if (record.Length < 10u)
        {
            return;
        }

        var tableStart = (long)record.Offset;
        var tableEnd = tableStart + (long)record.Length;

        fs.Seek(tableStart + 6L, SeekOrigin.Begin);
        var featureListOffset = ReadUInt16BE(fs);
        if (featureListOffset == 0)
        {
            return;
        }

        var featureListPos = tableStart + (long)featureListOffset;
        if (featureListPos + 2L > tableEnd)
        {
            return;
        }

        fs.Seek(featureListPos, SeekOrigin.Begin);
        var featureCount = ReadUInt16BE(fs);

        for (var i = 0; i < (int)featureCount; i++)
        {
            var recPos = featureListPos + 2L + (long)i * 6L;
            if (recPos + 6L > tableEnd)
            {
                break;
            }

            fs.Seek(recPos, SeekOrigin.Begin);
            var tag = ReadTag(fs);
            if (IsPrintableAsciiTag(tag))
            {
                features.Add(tag);
            }
        }
    }

    private static bool IsPrintableAsciiTag(string tag)
    {
        if (string.IsNullOrEmpty(tag) || tag.Length != 4)
        {
            return false;
        }

        foreach (var ch in tag)
        {
            var code = (int)ch;
            if (code < 0x20 || code > 0x7E)
            {
                return false;
            }
        }

        return true;
    }

    private static byte[]? ReadBytesExact(FileStream fs, int count)
    {
        if (count <= 0 || fs.Position + count > fs.Length)
        {
            return null;
        }
        var buffer = new byte[count];
        var totalRead = 0;
        while (totalRead < count)
        {
            var read = fs.Read(buffer, totalRead, count - totalRead);
            if (read <= 0)
            {
                return null;
            }
            totalRead += read;
        }
        return buffer;
    }

    private static string ReadTag(FileStream fs)
    {
        var bytes = ReadBytesExact(fs, 4);
        if (bytes is null)
        {
            return string.Empty;
        }
        return Encoding.ASCII.GetString(bytes);
    }

    private static ushort ReadUInt16BE(FileStream fs)
    {
        var bytes = ReadBytesExact(fs, 2);
        if (bytes is null)
        {
            return 0;
        }
        return (ushort)((bytes[0] << 8) | bytes[1]);
    }

    private static uint ReadUInt32BE(FileStream fs)
    {
        var bytes = ReadBytesExact(fs, 4);
        if (bytes is null)
        {
            return 0;
        }
        return ToUInt32BE(bytes, 0);
    }

    private static int ReadInt32BE(FileStream fs)
    {
        var bytes = ReadBytesExact(fs, 4);
        if (bytes is null)
        {
            return 0;
        }
        return (bytes[0] << 24) | (bytes[1] << 16) | (bytes[2] << 8) | bytes[3];
    }

    private static double ReadFixed1616BE(FileStream fs)
    {
        var raw = ReadInt32BE(fs);
        return (double)raw / 65536.0;
    }

    private static uint ToUInt32BE(byte[] bytes, int startIndex)
    {
        return ((uint)bytes[startIndex] << 24) |
               ((uint)bytes[startIndex + 1] << 16) |
               ((uint)bytes[startIndex + 2] << 8) |
               bytes[startIndex + 3];
    }
}