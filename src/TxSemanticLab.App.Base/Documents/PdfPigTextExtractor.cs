using TxSemanticLab.Core.Models;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace TxSemanticLab.App.Base.Documents;

public sealed class PdfPigTextExtractor : IPdfTextExtractor
{
    private readonly IReadOnlyList<TrueTypeGlyphMap> references;
    public string Version { get; }
    public PdfPigTextExtractor(IEnumerable<string>? referenceFontPaths = null)
    {
        var fonts = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
        var paths = referenceFontPaths ?? (string.IsNullOrEmpty(fonts) ? [] : new[] { Path.Combine(fonts, "malgun.ttf"), Path.Combine(fonts, "malgunbd.ttf") });
        var localPaths = paths.Select(Path.GetFullPath).ToArray();
        if (localPaths.Any(p => p.StartsWith(@"\\", StringComparison.Ordinal))) throw new ArgumentException("Reference fonts must be local.", nameof(referenceFontPaths));
        references = localPaths.Where(File.Exists).Order(StringComparer.Ordinal).Select(p => new TrueTypeGlyphMap(File.ReadAllBytes(p))).ToArray();
        Version = "PdfPig/0.1.16-content-order+glyph-verified-v1:" + string.Join(',', references.Select(f => f.Sha256));
    }

    public IReadOnlyList<PdfPageText> Extract(Stream pdf, CancellationToken cancellationToken = default)
        => ExtractDetailed(pdf, cancellationToken).Pages;

    public PdfExtractionResult ExtractDetailed(Stream pdf, CancellationToken cancellationToken = default)
    {
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var buffer = new MemoryStream(); pdf.CopyTo(buffer);
            var bytes = buffer.ToArray();
            using var document = PdfDocument.Open(bytes);
            IReadOnlyList<FontRecoveryDiagnostic> diagnostics;
            if (references.Count > 0)
            {
                using var original = PdfDocument.Open(bytes);
                var fontList = new List<UglyToad.PdfPig.PdfFonts.IFont>();
                foreach (var page in original.GetPages())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    fontList.AddRange(page.Letters.Select(l => l.GetFont()).OfType<UglyToad.PdfPig.PdfFonts.IFont>());
                }
                var fonts = fontList.Where(f => f.Name is not null).GroupBy(f => f.Name!.Data)
                    .Where(g => g.Distinct().Count() == 1).ToDictionary(g => g.Key, g => g.First());
                diagnostics = VerifiedFontRecovery.Apply(document, references, fonts, cancellationToken);
            }
            else diagnostics = [new("", "", "", 0, 0, "ReferenceFontsUnavailable")];
            var pages = new List<PdfPageText>();
            foreach (var page in document.GetPages())
            {
                cancellationToken.ThrowIfCancellationRequested();
                pages.Add(new PdfPageText(page.Number, ContentOrderTextExtractor.GetText(page)));
            }
            return new(pages.AsReadOnly(), diagnostics);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw new DocumentImportException("PdfExtractionFailed", "PDF 텍스트 추출에 실패했습니다. 암호·파일 손상·지원 형식을 확인하세요.", ex);
        }
    }
}

public sealed record PdfExtractionResult(IReadOnlyList<PdfPageText> Pages, IReadOnlyList<FontRecoveryDiagnostic> FontDiagnostics);
