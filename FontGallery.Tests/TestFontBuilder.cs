using System.Text;

namespace FontGallery.Tests;

/// <summary>
/// Builds minimal but structurally valid sfnt/TTC fixtures in-memory so reader tests are
/// deterministic, license-clean, and identical on every platform.
/// </summary>
internal static class TestFontBuilder
{
    public static byte[] BuildSfnt(
        string fullName,
        string postScriptName,
        bool fixedPitch = true,
        ushort weight = 400,
        ushort fsSelection = 0,
        bool variable = false,
        bool color = false,
        bool math = false,
        string[]? features = null,
        int glyphCount = 500,
        ushort unitsPerEm = 1000,
        int[]? codePoints = null,
        int cmapFormat = 12,
        string[]? namedInstances = null,
        string? familyName = null,
        string? subfamilyName = null)
    {
        var tables = new List<(string Tag, byte[] Data)>
        {
            ("OS/2", BuildOs2(weight, fsSelection)),
            ("post", BuildPost(fixedPitch)),
            ("name", BuildName(fullName, postScriptName, variable, namedInstances, familyName, subfamilyName)),
            ("maxp", BuildMaxp(glyphCount)),
            ("head", BuildHead(unitsPerEm)),
        };

        if (codePoints is not null)
        {
            tables.Add(("cmap", cmapFormat == 4 ? BuildCmap4(codePoints) : BuildCmap12(codePoints)));
        }
        if (variable)
        {
            tables.Add(("fvar", BuildFvar(namedInstances)));
        }
        if (features is { Length: > 0 })
        {
            tables.Add(("GSUB", BuildGsub(features)));
        }
        if (color)
        {
            tables.Add(("COLR", new byte[] { 0, 0 }));
        }
        if (math)
        {
            tables.Add(("MATH", new byte[] { 0, 0, 0, 1, 0, 0 }));
        }

        return AssembleSfnt(tables);
    }

    public static byte[] BuildTtc(params byte[][] faces)
    {
        var w = new ByteWriter();
        w.Ascii("ttcf");
        w.U16(1);
        w.U16(0);
        w.U32((uint)faces.Length);

        var offset = 12 + 4 * faces.Length;
        var starts = new List<int>();
        foreach (var face in faces)
        {
            starts.Add(offset);
            w.U32((uint)offset);
            offset += face.Length;
        }
        for (var f = 0; f < faces.Length; f++)
        {
            // sfnt table offsets are absolute from file start: rebase for the TTC layout.
            var face = (byte[])faces[f].Clone();
            var numTables = (face[4] << 8) | face[5];
            for (var i = 0; i < numTables; i++)
            {
                var p = 12 + 16 * i + 8;
                var old = (uint)((face[p] << 24) | (face[p + 1] << 16) | (face[p + 2] << 8) | face[p + 3]);
                var rebased = old + (uint)starts[f];
                face[p] = (byte)(rebased >> 24);
                face[p + 1] = (byte)(rebased >> 16);
                face[p + 2] = (byte)(rebased >> 8);
                face[p + 3] = (byte)rebased;
            }
            w.Bytes(face);
        }
        return w.ToArray();
    }

    private static byte[] BuildOs2(ushort weight, ushort fsSelection)
    {
        var w = new ByteWriter();
        w.U16(4);              // version
        w.U16(0);              // xAvgCharWidth
        w.U16(weight);         // usWeightClass (offset 4)
        w.U16(5);              // usWidthClass
        w.U16(0);              // fsType
        for (var i = 0; i < 10; i++) w.U16(0); // subscript/superscript/strikeout etc. (offsets 10..30)
        w.U16(0);              // sFamilyClass (offset 30)
        w.Bytes(new byte[] { 2, 11, 5, 9, 0, 0, 0, 0, 0, 0 }); // panose (offset 32)
        for (var i = 0; i < 4; i++) w.U32(0);  // ulUnicodeRange1..4 (offsets 42..58)
        w.Ascii("TEST");       // achVendID (offset 58)
        w.U16(fsSelection);    // fsSelection (offset 62)
        w.U16(0x20);           // usFirstCharIndex
        w.U16(0xFFFF);         // usLastCharIndex
        while (w.Length < 96) w.U8(0);
        return w.ToArray();
    }

    private static byte[] BuildPost(bool fixedPitch)
    {
        var w = new ByteWriter();
        w.U32(0x00030000);     // format 3.0
        w.U32(0);              // italicAngle
        w.U16(0);              // underlinePosition
        w.U16(0);              // underlineThickness
        w.U32(fixedPitch ? 1u : 0u); // isFixedPitch (offset 12)
        while (w.Length < 32) w.U8(0);
        return w.ToArray();
    }

    private static byte[] BuildMaxp(int glyphCount)
    {
        var w = new ByteWriter();
        w.U32(0x00010000);     // version 1.0
        w.U16((ushort)glyphCount);
        return w.ToArray();
    }

    private static byte[] BuildHead(ushort unitsPerEm)
    {
        var w = new ByteWriter();
        w.U32(0x00010000);     // version
        w.U32(0);              // fontRevision
        w.U32(0);              // checkSumAdjustment
        w.U32(0x5F0F3CF5);     // magicNumber
        w.U16(0);              // flags
        w.U16(unitsPerEm);     // unitsPerEm (offset 18)
        while (w.Length < 54) w.U8(0);
        return w.ToArray();
    }

    private static byte[] BuildName(
        string fullName,
        string postScriptName,
        bool variable,
        string[]? namedInstances,
        string? familyName,
        string? subfamilyName)
    {
        var records = new List<(ushort Platform, ushort Encoding, ushort Language, ushort NameId, string Value)>
        {
            (3, 1, 0x409, 4, fullName),
            (3, 1, 0x409, 6, postScriptName),
            (3, 1, 0x404, 4, "TC " + fullName),   // priority 3, must lose to en-US
            (1, 0, 0, 4, "Mac " + fullName),      // priority 1, must lose to Windows
        };
        if (familyName is not null)
        {
            records.Add((3, 1, 0x409, 1, familyName));
            records.Add((3, 1, 0x404, 1, "TC " + familyName));
        }
        if (subfamilyName is not null)
        {
            records.Add((3, 1, 0x409, 2, subfamilyName));
        }
        if (variable)
        {
            records.Add((3, 1, 0x409, 256, "Weight"));
        }
        if (namedInstances is not null)
        {
            for (var i = 0; i < namedInstances.Length; i++)
            {
                records.Add((3, 1, 0x409, (ushort)(257 + i), namedInstances[i]));
            }
        }

        var storage = new ByteWriter();
        var offsets = new List<int>();
        foreach (var r in records)
        {
            offsets.Add(storage.Length);
            storage.Bytes(Encoding.BigEndianUnicode.GetBytes(r.Value));
        }

        var w = new ByteWriter();
        w.U16(0);              // format
        w.U16((ushort)records.Count);
        w.U16((ushort)(6 + records.Count * 12)); // stringOffset
        for (var i = 0; i < records.Count; i++)
        {
            var r = records[i];
            w.U16(r.Platform);
            w.U16(r.Encoding);
            w.U16(r.Language);
            w.U16(r.NameId);
            w.U16((ushort)(Encoding.BigEndianUnicode.GetByteCount(r.Value)));
            w.U16((ushort)offsets[i]);
        }
        w.Bytes(storage.ToArray());
        return w.ToArray();
    }

    private static byte[] BuildFvar(string[]? namedInstances)
    {
        var instanceCount = namedInstances?.Length ?? 0;
        var w = new ByteWriter();
        w.U16(1);              // majorVersion
        w.U16(0);              // minorVersion
        w.U16(16);             // axesArrayOffset
        w.U16(2);              // reserved
        w.U16(1);              // axisCount
        w.U16(20);             // axisSize
        w.U16((ushort)instanceCount);
        w.U16((ushort)(4 + 4 * 1)); // instanceSize (nameID + flags + 1 coord)
        w.Ascii("wght");
        w.U32(100 * 65536);    // minValue 100.0
        w.U32(400 * 65536);    // defaultValue 400.0
        w.U32(900 * 65536);    // maxValue 900.0
        w.U16(0);              // flags
        w.U16(256);            // axisNameID
        for (var i = 0; i < instanceCount; i++)
        {
            w.U16((ushort)(257 + i)); // subfamilyNameID
            w.U16(0);              // flags
            w.U32(400 * 65536);    // wght coordinate
        }
        return w.ToArray();
    }

    private static byte[] BuildCmap12(int[] codePoints)
    {
        var groups = GroupRuns(codePoints);
        var subtableLength = 16 + 12 * groups.Count;

        var w = new ByteWriter();
        w.U16(0);              // version
        w.U16(1);              // numTables
        w.U16(3);              // platformID
        w.U16(10);             // encodingID (UCS-4)
        w.U32(12);             // subtable offset

        w.U16(12);             // format
        w.U16(0);              // reserved
        w.U32((uint)subtableLength);
        w.U32(0);              // language
        w.U32((uint)groups.Count);
        foreach (var (start, end) in groups)
        {
            w.U32((uint)start);
            w.U32((uint)end);
            w.U32(1);          // startGlyphID (non-zero => covered)
        }
        return w.ToArray();
    }

    private static byte[] BuildCmap4(int[] codePoints)
    {
        var bmp = codePoints.Where(cp => cp <= 0xFFFF).ToArray();
        var groups = GroupRuns(bmp);
        var segCount = groups.Count + 1; // final 0xFFFF sentinel
        var subtableLength = 16 + 8 * segCount;

        var w = new ByteWriter();
        w.U16(0);
        w.U16(1);
        w.U16(3);              // platformID
        w.U16(1);              // encodingID (BMP)
        w.U32(12);

        w.U16(4);              // format
        w.U16((ushort)subtableLength);
        w.U16(0);              // language
        w.U16((ushort)(segCount * 2));
        w.U16(0);              // searchRange
        w.U16(0);              // entrySelector
        w.U16(0);              // rangeShift
        foreach (var (_, end) in groups) w.U16((ushort)end);
        w.U16(0xFFFF);
        w.U16(0);              // reservedPad
        foreach (var (start, _) in groups) w.U16((ushort)start);
        w.U16(0xFFFF);
        foreach (var (start, _) in groups) w.U16((ushort)((1 - start) & 0xFFFF)); // idDelta: glyph = 1 + (cp - start)
        w.U16(1);              // sentinel delta
        for (var i = 0; i < segCount; i++) w.U16(0); // idRangeOffset = 0
        return w.ToArray();
    }

    private static List<(int Start, int End)> GroupRuns(int[] codePoints)
    {
        var groups = new List<(int Start, int End)>();
        foreach (var cp in codePoints.Distinct().OrderBy(x => x))
        {
            if (groups.Count > 0 && groups[^1].End == cp - 1)
            {
                groups[^1] = (groups[^1].Start, cp);
            }
            else
            {
                groups.Add((cp, cp));
            }
        }
        return groups;
    }

    private static byte[] BuildGsub(string[] features)
    {
        var w = new ByteWriter();
        w.U32(0x00010000);     // version
        w.U16(0);              // scriptListOffset
        w.U16(10);             // featureListOffset (reader reads at +6)
        w.U16(0);              // lookupListOffset
        w.U16((ushort)features.Length);
        foreach (var f in features)
        {
            w.Ascii(f);
            w.U16(0);          // featureOffset (unused by reader)
        }
        return w.ToArray();
    }

    private static byte[] AssembleSfnt(List<(string Tag, byte[] Data)> tables)
    {
        var w = new ByteWriter();
        w.U32(0x00010000);     // sfntVersion (TrueType)
        w.U16((ushort)tables.Count);
        w.U16(0);              // searchRange
        w.U16(0);              // entrySelector
        w.U16(0);              // rangeShift

        var offset = 12 + 16 * tables.Count;
        foreach (var t in tables)
        {
            w.Ascii(t.Tag);
            w.U32(0);          // checkSum
            w.U32((uint)offset);
            w.U32((uint)t.Data.Length);
            offset += t.Data.Length;
        }
        foreach (var t in tables)
        {
            w.Bytes(t.Data);
        }
        return w.ToArray();
    }

    private sealed class ByteWriter
    {
        private readonly List<byte> _bytes = new();

        public int Length => _bytes.Count;

        public void U8(byte value) => _bytes.Add(value);

        public void U16(ushort value)
        {
            _bytes.Add((byte)(value >> 8));
            _bytes.Add((byte)value);
        }

        public void U32(uint value)
        {
            _bytes.Add((byte)(value >> 24));
            _bytes.Add((byte)(value >> 16));
            _bytes.Add((byte)(value >> 8));
            _bytes.Add((byte)value);
        }

        public void Ascii(string text)
        {
            foreach (var ch in text)
            {
                _bytes.Add((byte)ch);
            }
        }

        public void Bytes(byte[] data) => _bytes.AddRange(data);

        public byte[] ToArray() => _bytes.ToArray();
    }
}