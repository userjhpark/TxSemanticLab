using System.Buffers.Binary;
using System.Text;
using TxSemanticLab.App.Base.Documents;

namespace TxSemanticLab.Test.Win.Documents;

[TestClass]
public sealed class FontRecoveryContractTests
{
    [TestMethod]
    public void GlyphIdentityIsExact_NotACharacterSubstitutionOrFontNameGuess()
    {
        var reference = new TrueTypeGlyphMap(Font());
        var embedded = new TrueTypeGlyphMap(Font(cmap: false));
        Assert.IsTrue(reference.TryGetHangul(1, out var unicode)); Assert.AreEqual(0xAC00, unicode);
        Assert.IsTrue(embedded.SameGlyph(reference, 1)); Assert.IsFalse(embedded.HasGlyph(0));
        Assert.IsFalse(embedded.TryGetHangul(1, out _));
        Assert.IsFalse(new TrueTypeGlyphMap(Font(cmap: false, changedGlyph: true)).SameGlyph(reference, 1));
        Assert.AreNotEqual(reference.Sha256, embedded.Sha256);
    }

    [TestMethod]
    public void AmbiguousGlyphUnicodeAndMalformedFontAreNotGuessed()
    {
        Assert.IsFalse(new TrueTypeGlyphMap(Font(ambiguous: true)).TryGetHangul(1, out _));
        Assert.ThrowsExactly<InvalidDataException>(() => new TrueTypeGlyphMap([0, 1]));
        Assert.ThrowsExactly<InvalidDataException>(() => new TrueTypeGlyphMap(Font()).SameGlyph(new TrueTypeGlyphMap(Font()), 9));
        Assert.ThrowsExactly<ArgumentException>(() => new PdfPigTextExtractor([@"\\untrusted-host\fonts\font.ttf"]));
    }

    [TestMethod]
    public void UnsupportedAndConflictingCMapsAreRejectedByStrictParser()
    {
        Assert.IsTrue(VerifiedFontRecovery.TryParseSimpleRanges("1 beginbfrange <0001><0002><AC00> endbfrange", out var map));
        Assert.AreEqual("가", map[1]); Assert.AreEqual("각", map[2]);
        foreach (var invalid in new[] { "1 beginbfchar <0001><AC00> endbfchar", "1 beginbfrange <0001><0001>[<AC00>] endbfrange", "2 beginbfrange <0001><0001><AC00> endbfrange", "2 beginbfrange <0001><0001><AC00> <0001><0001><AC01> endbfrange", "1 beginbfrange <0001><0001><D800> endbfrange" })
            Assert.IsFalse(VerifiedFontRecovery.TryParseSimpleRanges(invalid, out _));
    }

    private static byte[] Font(bool cmap = true, bool changedGlyph = false, bool ambiguous = false)
    {
        static void W16(byte[] b, int p, int v) => BinaryPrimitives.WriteUInt16BigEndian(b.AsSpan(p, 2), unchecked((ushort)v));
        static void W32(byte[] b, int p, int v) => BinaryPrimitives.WriteUInt32BigEndian(b.AsSpan(p, 4), (uint)v);
        var head = new byte[54]; W16(head, 50, 1);
        var maxp = new byte[6]; W32(maxp, 0, 0x10000); W16(maxp, 4, 2);
        var loca = new byte[12]; W32(loca, 8, 4);
        var tables = new Dictionary<string, byte[]> { ["head"] = head, ["maxp"] = maxp, ["loca"] = loca, ["glyf"] = [0, 1, 2, changedGlyph ? (byte)4 : (byte)3] };
        if (cmap)
        {
            var codes = ambiguous ? new[] { 0xAC00, 0xAC01, 0xFFFF } : new[] { 0xAC00, 0xFFFF };
            var n = codes.Length; var sub = new byte[16 + n * 8]; W16(sub, 0, 4); W16(sub, 2, sub.Length); W16(sub, 6, n * 2);
            for (var i = 0; i < n; i++)
            {
                W16(sub, 14 + 2 * i, codes[i]); W16(sub, 16 + 2 * n + 2 * i, codes[i]);
                W16(sub, 16 + 4 * n + 2 * i, codes[i] == 0xFFFF ? 1 : 1 - codes[i]);
            }
            var table = new byte[12 + sub.Length]; W16(table, 2, 1); W16(table, 4, 3); W16(table, 6, 1); W32(table, 8, 12); sub.CopyTo(table, 12); tables["cmap"] = table;
        }
        var offset = 12 + tables.Count * 16; var data = new byte[offset + tables.Values.Sum(t => t.Length)]; W32(data, 0, 0x10000); W16(data, 4, tables.Count);
        var index = 0;
        foreach (var table in tables)
        {
            var p = 12 + index++ * 16; Encoding.ASCII.GetBytes(table.Key).CopyTo(data, p); W32(data, p + 8, offset); W32(data, p + 12, table.Value.Length);
            table.Value.CopyTo(data, offset); offset += table.Value.Length;
        }
        return data;
    }
}
