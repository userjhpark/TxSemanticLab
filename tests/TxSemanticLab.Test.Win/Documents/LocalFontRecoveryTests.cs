using System.Text.Json;
using TxSemanticLab.App.Base.Documents;

namespace TxSemanticLab.Test.Win.Documents;

[TestClass]
[TestCategory("LocalPdf")]
[TestCategory("LocalFontRecovery")]
public sealed class LocalFontRecoveryTests
{
    [TestMethod]
    public async Task SamePdf_ExactGlyphFontRecovery_RecordsRawAndRecoveredTextAndNewParserVersion()
    {
        var pdf = Environment.GetEnvironmentVariable("TXSEMANTICLAB_PDF_PATH");
        var output = Environment.GetEnvironmentVariable("TXSEMANTICLAB_FONT_AUDIT_ROOT");
        if (string.IsNullOrWhiteSpace(pdf) || string.IsNullOrWhiteSpace(output)) Assert.Inconclusive("Opt-in private PDF font audit required.");
        var beforeHash = await DocumentHash.FileAsync(pdf);
        var raw = new PdfPigTextExtractor([]); var recovered = new PdfPigTextExtractor();
        PdfExtractionResult before, after;
        using (var input = File.OpenRead(pdf)) before = raw.ExtractDetailed(input);
        using (var input = File.OpenRead(pdf)) after = recovered.ExtractDetailed(input);
        Assert.HasCount(44, after.Pages); Assert.AreNotEqual(raw.Version, recovered.Version);
        Directory.CreateDirectory(output);
        await File.WriteAllTextAsync(Path.Combine(output, "extraction-audit.json"), JsonSerializer.Serialize(new
        { FileSha256 = beforeHash, BeforeParser = raw.Version, AfterParser = recovered.Version, Before = before, After = after,
            OriginalPdfUnchanged = beforeHash == await DocumentHash.FileAsync(pdf) }, new JsonSerializerOptions { WriteIndented = true }));
        Assert.IsTrue(after.FontDiagnostics.Any(d => d.Status == "GlyphVerifiedRecovery" && d.ReplacedMappings > 0));
        var registry = new FileDocumentRegistry(Path.Combine(output, "registry"), raw, new ProvisionChunker());
        var initial = await registry.RegisterAsync(new("font-audit-document", "Rev.7", pdf, 10));
        registry = new FileDocumentRegistry(Path.Combine(output, "registry"), recovered, new ProvisionChunker());
        var changed = await registry.RegisterAsync(new("font-audit-document", "Rev.7", pdf, 10));
        Assert.IsTrue(changed.Changes.ParserChanged); Assert.IsFalse(changed.Changes.FileChanged); Assert.IsFalse(changed.Changes.RevisionChanged);
        Assert.IsNotEmpty(changed.Changes.Changed); Assert.AreEqual(initial.Snapshot.SnapshotId, changed.Snapshot.PreviousSnapshotId);
        Assert.AreEqual(beforeHash, changed.Snapshot.FileSha256);
        Assert.IsTrue((await registry.RegisterAsync(new("font-audit-document", "Rev.7", pdf, 10))).Reused);
        await File.WriteAllTextAsync(Path.Combine(output, "snapshot-transition.json"), JsonSerializer.Serialize(new
        { Before = initial.Snapshot, After = changed.Snapshot, changed.Changes }, new JsonSerializerOptions { WriteIndented = true }));
        Assert.AreEqual(beforeHash, await DocumentHash.FileAsync(pdf));
    }
}
