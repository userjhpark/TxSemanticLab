using System.Text;
using System.Text.RegularExpressions;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Tokens;
using UglyToad.PdfPig.PdfFonts;

namespace TxSemanticLab.App.Base.Documents;

public sealed record FontRecoveryDiagnostic(string Font, string EmbeddedSha256, string ReferenceSha256, int VerifiedGlyphs, int ReplacedMappings, string Status);

public static class VerifiedFontRecovery
{
    public static IReadOnlyList<FontRecoveryDiagnostic> Apply(PdfDocument document, IReadOnlyList<TrueTypeGlyphMap> references, IReadOnlyDictionary<string, IFont> nativeFonts, CancellationToken cancellationToken)
    {
        var diagnostics = new List<FontRecoveryDiagnostic>();
        IToken Resolve(IToken token) => token is IndirectReferenceToken r ? document.Structure.GetObject(r.Data).Data : token;
        IToken? Value(DictionaryToken d, string name) => d.TryGet(NameToken.Create(name), out var t) ? Resolve(t) : null;
        foreach (var reference in document.Structure.CrossReferenceTable.ObjectOffsets.Keys.ToArray())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (document.Structure.GetObject(reference).Data is not DictionaryToken font || Value(font, "Subtype") is not NameToken { Data: "Type0" } ||
                Value(font, "Encoding") is not NameToken { Data: "Identity-H" } || Value(font, "DescendantFonts") is not ArrayToken descendants || descendants.Data.Count != 1 ||
                Resolve(descendants.Data[0]) is not DictionaryToken cid || Value(cid, "CIDToGIDMap") is not NameToken { Data: "Identity" } ||
                Value(cid, "FontDescriptor") is not DictionaryToken descriptor || Value(descriptor, "FontFile2") is not StreamToken fontStream ||
                !font.TryGet(NameToken.Create("ToUnicode"), out var unicodeReference) || unicodeReference is not IndirectReferenceToken unicode || Resolve(unicode) is not StreamToken unicodeStream) continue;
            var name = Value(font, "BaseFont") is NameToken baseFont ? baseFont.Data : "unnamed";
            try
            {
                var embedded = new TrueTypeGlyphMap(fontStream.Decode(document.Structure.FilterProvider, document.Structure.TokenScanner).ToArray());
                var cmapBytes = unicodeStream.Decode(document.Structure.FilterProvider, document.Structure.TokenScanner).ToArray();
                if (!ParseRanges(Encoding.ASCII.GetString(cmapBytes), out var original, true))
                {
                    diagnostics.Add(new(name, embedded.Sha256, "", 0, 0, "UnsupportedCMapUnchanged")); continue;
                }
                // The PDF can contain conflicting overlapping ranges. Keep the reader's exact
                // original interpretation for every unverified CID, rather than guessing precedence.
                if (!nativeFonts.TryGetValue(name, out var native) || original.Keys.Any(code => !native.TryGetUnicode(code, out var value) || string.IsNullOrEmpty(value)))
                { diagnostics.Add(new(name, embedded.Sha256, "", 0, 0, "NoUniqueNativeFontUnchanged")); continue; }
                foreach (var code in original.Keys.ToArray()) { native.TryGetUnicode(code, out var value); original[code] = value!; }
                var candidates = new List<(TrueTypeGlyphMap Font, Dictionary<int, string> Map, int Verified)>();
                foreach (var candidate in references.Where(r => r.GlyphCount == embedded.GlyphCount))
                {
                    var repaired = new Dictionary<int, string>(original); var verified = 0; var mismatch = false;
                    foreach (var pair in original)
                    {
                        if (!embedded.HasGlyph(pair.Key)) continue;
                        if (!candidate.TryGetHangul(pair.Key, out var code)) continue;
                        if (!embedded.SameGlyph(candidate, pair.Key)) { mismatch = true; break; }
                        verified++;
                        // Do not flatten ligatures/multi-codepoint Unicode destinations.
                        if (pair.Value.Length == 1) repaired[pair.Key] = char.ConvertFromUtf32(code);
                    }
                    if (!mismatch && verified > 0) candidates.Add((candidate, repaired, verified));
                }
                if (candidates.Count != 1)
                {
                    diagnostics.Add(new(name, embedded.Sha256, "", 0, 0, "NoUniqueExactFontUnchanged")); continue;
                }
                var chosen = candidates[0]; var changed = original.Count(p => chosen.Map[p.Key] != p.Value);
                if (changed > 0)
                {
                    var data = WriteCMap(chosen.Map);
                    // Parsing cache only. Original PDF bytes and its page artwork are never rewritten.
                    document.Advanced.ReplaceIndirectObject(unicode.Data, new StreamToken(new DictionaryToken(new Dictionary<NameToken, IToken>
                        { [NameToken.Create("Length")] = new NumericToken(data.Length) }), data));
                }
                diagnostics.Add(new(name, embedded.Sha256, chosen.Font.Sha256, chosen.Verified, changed, changed == 0 ? "ExactFontAlreadyConsistent" : "GlyphVerifiedRecovery"));
            }
            catch (Exception ex) when (ex is InvalidDataException or ArgumentException or OverflowException or IndexOutOfRangeException)
            { diagnostics.Add(new(name, "", "", 0, 0, "UnsupportedFontUnchanged")); }
        }
        return diagnostics.AsReadOnly();
    }

    // Conservative subset: reject arrays, bfchar, inherited CMaps and malformed/duplicate ranges.
    public static bool TryParseSimpleRanges(string text, out Dictionary<int, string> result)
        => ParseRanges(text, out result, false);
    private static bool ParseRanges(string text, out Dictionary<int, string> result, bool allowOverlaps)
    {
        result = [];
        if (text.Contains("beginbfchar", StringComparison.Ordinal) || text.Contains("usecmap", StringComparison.Ordinal) || text.Contains('[')) return false;
        var blocks = Regex.Matches(text, @"(?s)\b(\d+)\s+beginbfrange\s*(.*?)\s*endbfrange");
        foreach (Match block in blocks)
        {
            var matches = Regex.Matches(block.Groups[2].Value, @"<([0-9A-Fa-f]{4})>\s*<([0-9A-Fa-f]{4})>\s*<([0-9A-Fa-f]{4})>");
            if (!int.TryParse(block.Groups[1].Value, out var expected) || matches.Count != expected ||
                Regex.Replace(block.Groups[2].Value, @"<([0-9A-Fa-f]{4})>\s*<([0-9A-Fa-f]{4})>\s*<([0-9A-Fa-f]{4})>", "").Trim().Length != 0) return false;
            foreach (Match m in matches)
            {
                var first = Convert.ToInt32(m.Groups[1].Value, 16); var last = Convert.ToInt32(m.Groups[2].Value, 16); var start = Convert.ToInt32(m.Groups[3].Value, 16);
                if (last < first || start + last - first > 0xffff) return false;
                for (var code = first; code <= last; code++)
                {
                    var unicode = start + code - first;
                    if (unicode is >= 0xd800 and <= 0xdfff || !allowOverlaps && result.ContainsKey(code)) return false;
                    result[code] = ((char)unicode).ToString();
                }
            }
        }
        return blocks.Count > 0 && result.Count > 0;
    }
    private static byte[] WriteCMap(Dictionary<int, string> mappings)
    {
        var text = new StringBuilder("/CIDInit /ProcSet findresource begin\n12 dict begin\nbegincmap\n/CMapType 2 def\n/CMapName /VerifiedGlyphMap def\n1 begincodespacerange\n<0000><ffff>\nendcodespacerange\n");
        foreach (var batch in mappings.OrderBy(p => p.Key).Chunk(100))
        {
            text.Append(batch.Length).Append(" beginbfchar\n");
            foreach (var pair in batch) text.Append('<').Append(pair.Key.ToString("X4")).Append("><").Append(Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(pair.Value))).Append(">\n");
            text.Append("endbfchar\n");
        }
        return Encoding.ASCII.GetBytes(text.Append("endcmap\nCMapName currentdict /CMap defineresource pop\nend\nend\n").ToString());
    }
}
