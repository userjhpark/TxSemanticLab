using System.Text.Json;
using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.Core.Models;

namespace TxSemanticLab.Test.Win.Documents;

[TestClass]
[TestCategory("LocalPdf")]
public sealed class LocalPdfIntegrationTests
{
    [TestMethod]
    public async Task PrivatePdf_RegistersLocally_AndMatchesIndependentPageAndArticleReference()
    {
        var pdf = Environment.GetEnvironmentVariable("TXSEMANTICLAB_PDF_PATH");
        var referencePath = Environment.GetEnvironmentVariable("TXSEMANTICLAB_PDF_REFERENCE");
        if (string.IsNullOrWhiteSpace(pdf) || string.IsNullOrWhiteSpace(referencePath))
            Assert.Inconclusive("Opt-in local PDF and independent reference paths are required.");
        var reference = JsonSerializer.Deserialize<Reference>(await File.ReadAllTextAsync(referencePath))!;
        var registryPath = Path.Combine(Path.GetDirectoryName(referencePath)!, "registry");
        var registry = new FileDocumentRegistry(registryPath, new PdfPigTextExtractor(), new ProvisionChunker());
        var result = await registry.RegisterAsync(new("local-validation-document", "Rev.7", pdf, reference.BodyStartPage));
        var snapshot = result.Snapshot;
        // Diagnostics remain beside the private fixture under ignored Data, never in console/TRX.
        await File.WriteAllTextAsync(Path.Combine(Path.GetDirectoryName(referencePath)!, "extraction-diagnostics.json"),
            JsonSerializer.Serialize(new { snapshot.BodyStartPage, Pages = snapshot.Pages.Count, snapshot.Warnings,
                Articles = snapshot.Chunks.Where(c => c.Kind == DocumentChunkKind.Article)
                    .Select(c => new { c.ProvisionId, c.ArticleTitle, c.PageStart, c.PageEnd }) }, new JsonSerializerOptions { WriteIndented = true }));
        Assert.HasCount(reference.Pages, snapshot.Pages);
        Assert.AreEqual(reference.FileSha256, snapshot.FileSha256);
        var articles = snapshot.Chunks.Where(c => c.Kind == DocumentChunkKind.Article).ToArray();
        Assert.HasCount(reference.Articles.Length, articles, "Article counts differ from the independent local reference.");
        foreach (var expected in reference.Articles)
        {
            var id = "local-validation-document/" + expected.Scope + "/article/" + expected.Number;
            var actual = articles.SingleOrDefault(c => c.ProvisionId == id);
            Assert.IsNotNull(actual, "An expected article is missing; inspect local diagnostics.");
            Assert.AreEqual(expected.PageStart, actual.PageStart, "Article start page mismatch; inspect local diagnostics.");
            Assert.AreEqual(expected.PageEnd, actual.PageEnd, "Article end page mismatch; inspect local diagnostics.");
            Assert.IsTrue(string.Equals(DocumentHash.Normalize(expected.Title), DocumentHash.Normalize(actual.ArticleTitle), StringComparison.Ordinal),
                "Article title mismatch; inspect local diagnostics without exporting private text.");
        }
        Assert.IsTrue(snapshot.Chunks.All(c => c.PageStart >= 1 && c.PageEnd <= reference.Pages && c.PageStart <= c.PageEnd));
        Assert.IsTrue(snapshot.Chunks.All(c => c.ContentHash == DocumentHash.Text(c.Content)));
        Assert.IsTrue(snapshot.Chunks.All(c => c.ParentChunkId is null || snapshot.Chunks.Any(p => p.ChunkId == c.ParentChunkId &&
            p.PageStart <= c.PageStart && p.PageEnd >= c.PageEnd)));
        foreach (var number in new[] { 45, 50, 58 })
        {
            var article = articles.Single(c => c.ProvisionId == "local-validation-document/main/article/" + number);
            Assert.IsTrue(snapshot.Chunks.Any(c => c.ParentChunkId == article.ChunkId && c.Kind == DocumentChunkKind.Paragraph));
        }
        var repeat = await registry.RegisterAsync(new("local-validation-document", "Rev.7", pdf, reference.BodyStartPage));
        Assert.IsTrue(repeat.Reused);
        Assert.IsFalse(repeat.Changes.RequiresRebuild);
        Assert.AreEqual(snapshot.SnapshotId, (await registry.LoadCurrentAsync(snapshot.DocumentId))!.SnapshotId);
        var automatic = await registry.RegisterAsync(new("local-auto-detection", "Rev.7", pdf));
        Assert.AreEqual(reference.BodyStartPage, automatic.Snapshot.BodyStartPage);
        Assert.HasCount(reference.Articles.Length, automatic.Snapshot.Chunks.Where(c => c.Kind == DocumentChunkKind.Article).ToArray());

        // Change only trailing PDF comment bytes in a local copy, never the provided source.
        var variantDirectory = Path.Combine(Path.GetDirectoryName(referencePath)!, "metadata-variant-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(variantDirectory);
        var variantPath = Path.Combine(variantDirectory, Path.GetFileName(pdf));
        try
        {
            // Stream copy avoids inheriting the synced source's read-only attribute.
            await using (var input = File.OpenRead(pdf))
            await using (var output = new FileStream(variantPath, FileMode.CreateNew, FileAccess.Write))
                await input.CopyToAsync(output);
            await File.AppendAllTextAsync(variantPath, "\n% local metadata-only registration verification\n");
            var variant = await registry.RegisterAsync(new(snapshot.DocumentId, "Rev.7", variantPath, reference.BodyStartPage));
            Assert.IsTrue(variant.Changes.FileChanged);
            Assert.IsFalse(variant.Changes.RevisionChanged);
            Assert.IsEmpty(variant.Changes.Changed);
            Assert.IsEmpty(variant.Changes.Added);
            Assert.IsEmpty(variant.Changes.Removed);
            Assert.AreEqual(snapshot.SnapshotId, variant.Snapshot.PreviousSnapshotId);
        }
        finally
        {
            await registry.RegisterAsync(new(snapshot.DocumentId, "Rev.7", pdf, reference.BodyStartPage));
            File.Delete(variantPath);
            Directory.Delete(variantDirectory);
        }
        Assert.AreEqual(reference.FileSha256, await DocumentHash.FileAsync(pdf));
    }

    public sealed record Reference(int Pages, int BodyStartPage, string FileSha256, ArticleReference[] Articles);
    public sealed record ArticleReference(string Scope, string Number, string Title, int PageStart, int PageEnd);
}
