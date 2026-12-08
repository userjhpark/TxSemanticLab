using System.Text.Json;
using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.App.Base.Knowledge;
using TxSemanticLab.Core.Models;
using VDS.RDF;

namespace TxSemanticLab.Test.Win.Knowledge;

[TestClass]
[TestCategory("LocalPdf")]
public sealed class LocalRdfIntegrationTests
{
    [TestMethod]
    public async Task LocalPdf_ReferenceOnlyTurtle_QueriesAndRoundTrips_WithoutAssertingEmploymentEntitlements()
    {
        var pdf = Environment.GetEnvironmentVariable("TXSEMANTICLAB_PDF_PATH");
        var referencePath = Environment.GetEnvironmentVariable("TXSEMANTICLAB_PDF_REFERENCE");
        if (string.IsNullOrWhiteSpace(pdf) || string.IsNullOrWhiteSpace(referencePath))
            Assert.Inconclusive("Opt-in local PDF and independent page reference are required.");
        var reference = JsonSerializer.Deserialize<Documents.LocalPdfIntegrationTests.Reference>(await File.ReadAllTextAsync(referencePath))!;
        var output = Path.Combine(Path.GetDirectoryName(referencePath)!, "rdf-stage05");
        Directory.CreateDirectory(output);
        var registry = new FileDocumentRegistry(Path.Combine(output, "registry"), new PdfPigTextExtractor(), new ProvisionChunker());
        var registered = await registry.RegisterAsync(new("local-stage05-pdf", "Rev.7", pdf, reference.BodyStartPage));
        var snapshot = registered.Snapshot;
        Assert.AreEqual(reference.FileSha256, snapshot.FileSha256);
        var schema = Path.Combine(output, "reference-ontology.ttl");
        var facts = Path.Combine(output, "article-reference-facts.ttl");
        await File.WriteAllTextAsync(schema, RdfVocabulary.OntologyTurtle);
        using (var graph = new Graph())
        {
            foreach (var articleNo in new[] { 50, 45, 58 })
            {
                var article = snapshot.Chunks.Single(c => c.ProvisionId == snapshot.DocumentId + "/main/article/" + articleNo);
                // Private local metadata only; do not encode benefits, durations or reviewed facts.
                RdfFixture.AddRule(graph, "reference-" + articleNo, "Reference metadata only: " + article.ArticleTitle, (snapshot, article));
            }
            RdfFixture.Save(graph, facts);
        }
        var store = new LocalRdfDatasetStore(Path.Combine(output, "Data", "RDF"), registry);
        var imported = await store.ImportAsync(new("local-stage05-references", schema, facts));
        Assert.AreEqual(RdfVocabulary.DiagnosticsOnly, imported.Purpose);
        Assert.AreEqual(3, imported.RuleCount);
        Assert.AreEqual(3, imported.SourceCount);
        IRdfQueryService queries = new DiagnosticRdfQueryService(new LocalRdfDatasetStore(Path.Combine(output, "Data", "RDF"), registry));
        var allRows = await queries.QueryAsync(new("rules-by-document-v1", new Dictionary<string, string>
        {
            ["datasetId"] = imported.DatasetId, ["documentId"] = snapshot.DocumentId
        }));
        Assert.HasCount(3, allRows);
        foreach (var articleNo in new[] { 45, 50, 58 })
        {
            var expected = reference.Articles.Single(a => a.Scope == "main" && a.Number == articleNo.ToString());
            var results = await queries.QueryAsync(new("rules-by-provision-v1", new Dictionary<string, string>
            {
                ["datasetId"] = imported.DatasetId, ["documentId"] = snapshot.DocumentId,
                ["provisionId"] = snapshot.DocumentId + "/main/article/" + articleNo
            }));
            Assert.HasCount(1, results);
            var row = results[0];
            Assert.AreEqual(expected.PageStart, row.Source.PageStart);
            Assert.AreEqual(expected.PageEnd, row.Source.PageEnd);
            Assert.AreEqual(snapshot.FileName, row.Source.FileName);
            Assert.AreEqual(snapshot.Revision, row.Source.Revision);
            Assert.IsNotNull(row.RdfSource);
            Assert.AreEqual("reference-" + articleNo, row.RdfSource.RuleId);
            Assert.AreEqual(Path.GetFileName(facts), row.RdfSource.RdfFileName);
            Assert.AreEqual(Path.GetFileName(schema), row.RdfSource.OntologyFileName);
            Assert.IsTrue(row.Warnings.Any(w => w.StartsWith("DiagnosticsOnly", StringComparison.Ordinal)));
            Assert.IsTrue(row.Warnings.Any(w => w.StartsWith("VisualReviewRequired", StringComparison.Ordinal)));
        }
        var exported = await store.ExportAsync(imported.DatasetId, Path.Combine(output, "export-" + Guid.NewGuid().ToString("N")));
        var roundTrip = await store.ImportAsync(new("local-stage05-roundtrip", exported.OntologyPath, exported.FactsPath));
        Assert.AreEqual(imported.FactsTriples, roundTrip.FactsTriples);
        var broken = Path.Combine(output, "invalid-facts.ttl");
        await File.WriteAllTextAsync(broken, "@prefix bad: <urn:synthetic:> .\nbad:subject bad:predicate .");
        var error = await Assert.ThrowsExactlyAsync<RdfDataException>(() => store.ImportAsync(new(imported.DatasetId, schema, broken)));
        Assert.AreEqual("InvalidTurtle", error.Code);
        Assert.AreEqual(imported.VersionId, (await store.GetInfoAsync(imported.DatasetId)).VersionId);
        Assert.AreEqual(reference.FileSha256, await DocumentHash.FileAsync(pdf));
        await File.WriteAllTextAsync(Path.Combine(output, "validation.json"), JsonSerializer.Serialize(new
        {
            imported, RoundTripVersionId = roundTrip.VersionId, RuleQueriesMatched = 3,
            SourcePdfUnchanged = true, Purpose = "Reference metadata only; no employment entitlements or approval workflow implemented.",
            InvalidTurtle = new { error.Code, error.FileRole, error.Line, error.Position },
            Sources = allRows.Select(row => new { row.Id, row.Source, row.RdfSource, row.Warnings })
        }, new JsonSerializerOptions { WriteIndented = true }));
    }
}
