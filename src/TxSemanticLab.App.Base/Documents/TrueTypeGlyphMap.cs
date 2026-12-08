using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace TxSemanticLab.App.Base.Documents;

// Font evidence, not a Korean vocabulary/substitution list. Only unique Hangul cmap entries
// whose stored glyf bytes match the embedded glyph can supply replacement Unicode.
public sealed class TrueTypeGlyphMap
{
    private readonly byte[] bytes;
    private readonly Dictionary<string, (int Offset, int Length)> tables = [];
    private readonly Dictionary<int, int> hangulByGlyph = [];
    public string Sha256 { get; }
    public int GlyphCount { get; }
    public TrueTypeGlyphMap(byte[] font)
    {
        bytes = font.ToArray();
        if (bytes.Length is < 12 or > 32 * 1024 * 1024) throw new InvalidDataException("Unsupported font size.");
        Sha256 = Convert.ToHexString(SHA256.HashData(bytes));
        var count = U16(4);
        for (var i = 0; i < count; i++)
        {
            var p = 12 + i * 16; var tag = Encoding.ASCII.GetString(Slice(p, 4));
            var offset = checked((int)U32(p + 8)); var length = checked((int)U32(p + 12));
            Slice(offset, length); tables.Add(tag, (offset, length));
        }
        GlyphCount = U16(Table("maxp").Offset + 4);
        if (!tables.TryGetValue("cmap", out var cmap)) return;
        var mappings = new Dictionary<int, HashSet<int>>();
        for (var i = 0; i < U16(cmap.Offset + 2); i++)
        {
            var record = cmap.Offset + 4 + i * 8;
            var platform = U16(record); var encoding = U16(record + 2);
            if (platform != 0 && !(platform == 3 && encoding == 1)) continue;
            var start = checked(cmap.Offset + (int)U32(record + 4));
            if (U16(start) != 4) continue;
            var length = U16(start + 2); Slice(start, length);
            var segments = U16(start + 6) / 2;
            for (var j = 0; j < segments; j++)
            {
                var end = U16(start + 14 + 2 * j);
                var first = U16(start + 16 + 2 * segments + 2 * j);
                var delta = I16(start + 16 + 4 * segments + 2 * j);
                var rangeAddress = start + 16 + 6 * segments + 2 * j;
                var range = U16(rangeAddress);
                for (var code = Math.Max(0xAC00, (int)first); code <= Math.Min(0xD7A3, (int)end); code++)
                {
                    var glyph = range == 0 ? (code + delta) & 0xffff : U16(checked(rangeAddress + range + 2 * (code - first)));
                    if (range != 0 && glyph != 0) glyph = (glyph + delta) & 0xffff;
                    if (glyph == 0 || glyph >= GlyphCount) continue;
                    if (!mappings.TryGetValue(glyph, out var chars)) mappings[glyph] = chars = [];
                    chars.Add(code);
                }
            }
        }
        foreach (var pair in mappings.Where(p => p.Value.Count == 1)) hangulByGlyph.Add(pair.Key, pair.Value.Single());
    }

    public bool TryGetHangul(int glyph, out int unicode) => hangulByGlyph.TryGetValue(glyph, out unicode);
    public bool HasGlyph(int glyph) => glyph >= 0 && glyph < GlyphCount && Glyph(glyph).Length > 0;
    public bool SameGlyph(TrueTypeGlyphMap other, int glyph)
    {
        var a = Glyph(glyph); var b = other.Glyph(glyph);
        // Require byte identity, including instructions and stored padding. No fuzzy matching.
        return a.Length > 0 && a.SequenceEqual(b);
    }
    private ReadOnlySpan<byte> Glyph(int glyph)
    {
        if (glyph < 0 || glyph >= GlyphCount) throw new InvalidDataException("Glyph out of bounds.");
        var loca = Table("loca"); var glyf = Table("glyf");
        var format = I16(Table("head").Offset + 50);
        int Offset(int id) => format switch { 0 => U16(loca.Offset + id * 2) * 2, 1 => checked((int)U32(loca.Offset + id * 4)), _ => throw new InvalidDataException("Invalid loca format.") };
        var first = Offset(glyph); var end = Offset(glyph + 1);
        if (first < 0 || end < first || end > glyf.Length) throw new InvalidDataException("Invalid glyph range.");
        return Slice(glyf.Offset + first, end - first);
    }
    private (int Offset, int Length) Table(string tag) => tables.TryGetValue(tag, out var t) ? t : throw new InvalidDataException("Required font table missing.");
    private ReadOnlySpan<byte> Slice(int offset, int length)
    {
        if (offset < 0 || length < 0 || offset > bytes.Length - length) throw new InvalidDataException("Font bounds invalid.");
        return bytes.AsSpan(offset, length);
    }
    private ushort U16(int p) => BinaryPrimitives.ReadUInt16BigEndian(Slice(p, 2));
    private short I16(int p) => BinaryPrimitives.ReadInt16BigEndian(Slice(p, 2));
    private uint U32(int p) => BinaryPrimitives.ReadUInt32BigEndian(Slice(p, 4));
}
