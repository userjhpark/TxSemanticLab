using System.Text.Json.Nodes;
using TxSemanticLab.App.Base.Composition;
using TxSemanticLab.App.Base.Knowledge;
using TxSemanticLab.Core.Models;
using VDS.RDF;

namespace TxSemanticLab.Test.Win.Knowledge;

[TestClass]
public sealed class RdfDatasetTests
{
    private string directory = null!;
    private string root = null!;
    private string schema = null!;
    private string facts = null!;
    private RdfFixture.Registry registry = null!;
    private LocalRdfDatasetStore datasets = null!;
    private IRdfQueryService query = null!;
    private DocumentSnapshot document = null!;
    private DocumentChunk article = null!;

    [TestInitialize]
    public async Task Initialize()
    {
        directory = Path.Combine(Path.GetTempPath(), "TxSemanticLab.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        root = Path.Combine(directory, "Data", "RDF");
        schema = Path.Combine(directory, "research-ontology.ttl");
        facts = Path.Combine(directory, "synthetic-facts.ttl");
        await RdfVocabulary.WriteOntologyAsync(schema);
        document = Search.SearchEngineTests.Snapshot();
        article = document.Chunks.Single(c => c.Kind == DocumentChunkKind.Article && c.ArticleNo == 1);
        registry = new RdfFixture.Registry();
        registry.Documents.Add(document.DocumentId, document);
        datasets = new LocalRdfDatasetStore(root, registry);
        query = new DiagnosticRdfQueryService(datasets);
        using var graph = new Graph();
        RdfFixture.AddRule(graph, "synthetic-rule", "Synthetic summary only", (document, article));
        RdfFixture.Save(graph, facts);
    }
    [TestCleanup]
    public void Cleanup() { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    private Task<RdfDatasetManifest> Import(string id = "synthetic-dataset") => datasets.ImportAsync(new(id, schema, facts));
    private RdfQueryRequest ByDocument(string id = "synthetic-dataset") => new("rules-by-document-v1", new Dictionary<string, string>
    {
        ["datasetId"] = id, ["documentId"] = document.DocumentId
    });

    [TestMethod]
    public async Task Turtle_LoadsNamedGraphs_PersistsAndQueries_WithCompleteRdfAndPdfProvenance()
    {
        var imported = await Import();
        Assert.AreEqual(RdfVocabulary.DiagnosticsOnly, imported.Purpose);
        Assert.AreEqual(1, imported.RuleCount);
        Assert.AreEqual(1, imported.SourceCount);
        datasets = new LocalRdfDatasetStore(root, registry);
        query = new DiagnosticRdfQueryService(datasets);
        var rows = await query.QueryAsync(ByDocument());
        Assert.HasCount(1, rows);
        var row = rows[0];
        Assert.AreEqual("R01", row.Id);
        Assert.AreEqual("Synthetic summary only", row.Content);
        Assert.AreEqual(document.DocumentId, row.Source.DocumentId);
        Assert.AreEqual(document.Revision, row.Source.Revision);
        Assert.AreEqual(article.ProvisionId, row.Source.ProvisionId);
        Assert.AreEqual(article.PageStart, row.Source.PageStart);
        Assert.AreEqual(article.PageEnd, row.Source.PageEnd);
        Assert.AreEqual(document.FileName, row.Source.FileName);
        Assert.IsNotNull(row.RdfSource);
        Assert.AreEqual(imported.VersionId, row.RdfSource.DatasetVersionId);
        Assert.AreEqual("synthetic-dataset", row.RdfSource.DatasetId);
        Assert.AreEqual("synthetic-rule", row.RdfSource.RuleId);
        Assert.AreEqual(Path.GetFileName(facts), row.RdfSource.RdfFileName);
        Assert.AreEqual(Path.GetFileName(schema), row.RdfSource.OntologyFileName);
        Assert.IsTrue(row.Warnings.Any(w => w.StartsWith("DiagnosticsOnly", StringComparison.Ordinal)));
        Assert.IsTrue(row.Warnings.Any(w => w.StartsWith("VisualReviewRequired", StringComparison.Ordinal)));
        var byProvision = new RdfQueryRequest("rules-by-provision-v1", new Dictionary<string, string>
        {
            ["datasetId"] = "synthetic-dataset", ["documentId"] = document.DocumentId, ["provisionId"] = article.ProvisionId
        });
        Assert.HasCount(1, await query.QueryAsync(byProvision));
        Assert.HasCount(1, await query.QueryAsync(new("rules-by-id-v1", new Dictionary<string, string>
        {
            ["datasetId"] = "synthetic-dataset", ["ruleId"] = "synthetic-rule"
        })));
    }

    [TestMethod]
    [DataRow("ontology")]
    [DataRow("facts")]
    public async Task InvalidTurtle_ReportsRoleAndLocation_AndPreservesLastGoodDataset(string role)
    {
        var imported = await Import();
        var path = role == "ontology" ? schema : facts;
        await File.WriteAllTextAsync(path, "@prefix x: <urn:synthetic:> .\nx:subject x:predicate .");
        var error = await Assert.ThrowsExactlyAsync<RdfDataException>(() => Import());
        Assert.AreEqual("InvalidTurtle", error.Code);
        Assert.AreEqual(role, error.FileRole);
        Assert.IsNotNull(error.Line);
        Assert.IsGreaterThanOrEqualTo(1, error.Line.Value);
        Assert.AreEqual(imported.VersionId, (await datasets.GetInfoAsync("synthetic-dataset")).VersionId);
        Assert.HasCount(1, await query.QueryAsync(ByDocument()));
    }

    [TestMethod]
    [DataRow("documentId", "unknown", "UnknownDocument")]
    [DataRow("revision", "other-revision", "StaleSource")]
    [DataRow("snapshotId", "other-snapshot", "StaleSource")]
    [DataRow("provisionId", "unknown-provision", "UnknownProvision")]
    [DataRow("contentHash", "incorrect-hash", "SourceMismatch")]
    [DataRow("pdfFileName", "different.pdf", "SourceMismatch")]
    [DataRow("pageStart", "invalid-integer", "InvalidLiteral")]
    public async Task InvalidSourceMetadata_IsRejected_WithoutMatchingOnFileNameAlone(string property, string value, string code)
    {
        using var graph = RdfFixture.Read(facts);
        var source = graph.GetTriplesWithPredicateObject(RdfFixture.UriNode(RdfVocabulary.RdfType), RdfFixture.Term("SourceReference")).Single().Subject;
        RdfFixture.Set(graph, source, property, value);
        RdfFixture.Save(graph, facts);
        var error = await Assert.ThrowsExactlyAsync<RdfDataException>(() => Import());
        Assert.AreEqual(code, error.Code);
    }

    [TestMethod]
    public async Task WrongPageAndMissingOrDuplicateFields_AreDifferentFromTurtleSyntaxErrors()
    {
        using var graph = RdfFixture.Read(facts);
        var source = graph.GetTriplesWithPredicateObject(RdfFixture.UriNode(RdfVocabulary.RdfType), RdfFixture.Term("SourceReference")).Single().Subject;
        RdfFixture.SetInteger(graph, source, "pageEnd", article.PageEnd + 1);
        RdfFixture.Save(graph, facts);
        Assert.AreEqual("SourceMismatch", (await Assert.ThrowsExactlyAsync<RdfDataException>(() => Import())).Code);
        RdfFixture.SetInteger(graph, source, "pageEnd", article.PageEnd);
        var rule = graph.GetTriplesWithPredicateObject(RdfFixture.UriNode(RdfVocabulary.RdfType), RdfFixture.Term("Rule")).Single().Subject;
        graph.Assert(rule, RdfFixture.Term("summary"), graph.CreateLiteralNode("second summary"));
        RdfFixture.Save(graph, facts);
        Assert.AreEqual("InvalidShape", (await Assert.ThrowsExactlyAsync<RdfDataException>(() => Import())).Code);
        graph.Retract(graph.GetTriplesWithSubjectPredicate(rule, RdfFixture.Term("source")).ToArray());
        RdfFixture.Set(graph, rule, "summary", "one summary");
        RdfFixture.Save(graph, facts);
        Assert.AreEqual("MissingSource", (await Assert.ThrowsExactlyAsync<RdfDataException>(() => Import())).Code);
    }

    [TestMethod]
    public async Task ExportWithDotNetRdfWriter_RoundTripsWithoutChangingStoredInput()
    {
        var imported = await Import();
        var exported = await datasets.ExportAsync("synthetic-dataset", Path.Combine(directory, "export"));
        var roundTrip = await datasets.ImportAsync(new("round-trip", exported.OntologyPath, exported.FactsPath));
        Assert.AreEqual(imported.OntologyTriples, roundTrip.OntologyTriples);
        Assert.AreEqual(imported.FactsTriples, roundTrip.FactsTriples);
        Assert.AreEqual(imported.VersionId, (await datasets.GetInfoAsync("synthetic-dataset")).VersionId);
        Assert.HasCount(1, await query.QueryAsync(ByDocument("round-trip")));
    }

    [TestMethod]
    public async Task OneRule_CanCiteMultipleDocumentsAndProvisions_WithoutLosingEitherSource()
    {
        var second = Search.SearchEngineTests.Snapshot("synthetic-b");
        registry.Documents.Add(second.DocumentId, second);
        var secondArticle = second.Chunks.Single(c => c.Kind == DocumentChunkKind.Article && c.ArticleNo == 2);
        using var graph = new Graph();
        RdfFixture.AddRule(graph, "shared-rule", "Synthetic combined source reference", (document, article), (second, secondArticle));
        RdfFixture.Save(graph, facts);
        var imported = await Import();
        Assert.AreEqual(2, imported.SourceCount);
        var rows = await query.QueryAsync(new("rules-by-id-v1", new Dictionary<string, string>
        {
            ["datasetId"] = "synthetic-dataset", ["ruleId"] = "shared-rule"
        }));
        Assert.HasCount(2, rows);
        CollectionAssert.AreEquivalent(new[] { document.DocumentId, second.DocumentId }, rows.Select(r => r.Source.DocumentId).ToArray());
        Assert.HasCount(1, await query.QueryAsync(ByDocument()));
    }

    [TestMethod]
    public async Task ParameterizedSlots_TreatQuotesAsData_AndRejectUnknownTemplatesAndSlots()
    {
        const string unusualId = "quoted \" rule\n한글";
        using var graph = new Graph();
        RdfFixture.AddRule(graph, unusualId, "Synthetic literal test", (document, article));
        RdfFixture.Save(graph, facts);
        await Import();
        Assert.HasCount(1, await query.QueryAsync(new("rules-by-id-v1", new Dictionary<string, string>
        {
            ["datasetId"] = "synthetic-dataset", ["ruleId"] = unusualId
        })));
        Assert.IsEmpty(await query.QueryAsync(new("rules-by-id-v1", new Dictionary<string, string>
        {
            ["datasetId"] = "synthetic-dataset", ["ruleId"] = "\" } SERVICE <http://127.0.0.1:9/> { ?s ?p ?o } #"
        })));
        Assert.AreEqual("UnknownTemplate", (await Assert.ThrowsExactlyAsync<RdfDataException>(() => query.QueryAsync(new("SELECT * WHERE {?s ?p ?o}", new Dictionary<string, string>())))).Code);
        Assert.AreEqual("InvalidSlots", (await Assert.ThrowsExactlyAsync<RdfDataException>(() => query.QueryAsync(new("rules-by-id-v1", new Dictionary<string, string> { ["datasetId"] = "synthetic-dataset" })))).Code);
    }

    [TestMethod]
    public async Task NoAutomaticImportsOrRdfsInference_AndInputApprovalLabelsDoNotAttestApproval()
    {
        using (var ontology = RdfFixture.Read(schema))
        {
            RdfFixture.AddRule(ontology, "schema-only-rule", "Schema graph must not supply query facts", (document, article));
            ontology.Assert(RdfFixture.UriNode("urn:synthetic:schema"), RdfFixture.UriNode("http://www.w3.org/2002/07/owl#imports"), RdfFixture.UriNode("http://127.0.0.1:9/never-fetch.ttl"));
            ontology.Assert(RdfFixture.Term("SpecialRule"), RdfFixture.UriNode("http://www.w3.org/2000/01/rdf-schema#subClassOf"), RdfFixture.Term("Rule"));
            RdfFixture.Save(ontology, schema);
        }
        using (var graph = RdfFixture.Read(facts))
        {
            var explicitRule = graph.GetTriplesWithPredicateObject(RdfFixture.UriNode(RdfVocabulary.RdfType), RdfFixture.Term("Rule")).Single().Subject;
            graph.Assert(explicitRule, RdfFixture.Term("reviewStatus"), graph.CreateLiteralNode("Approved"));
            graph.Assert(RdfFixture.UriNode("urn:synthetic:special"), RdfFixture.UriNode(RdfVocabulary.RdfType), RdfFixture.Term("SpecialRule"));
            graph.Assert(RdfFixture.UriNode("urn:synthetic:special"), RdfFixture.Term("reviewStatus"), graph.CreateLiteralNode("Approved"));
            RdfFixture.Save(graph, facts);
        }
        var manifest = await Import();
        Assert.AreEqual(RdfVocabulary.DiagnosticsOnly, manifest.Purpose);
        Assert.HasCount(1, await query.QueryAsync(ByDocument()));
    }

    [TestMethod]
    public async Task FailedCommitAndCancellation_PreservePreviousDataset_AndStaleSourcesAreRejected()
    {
        var imported = await Import();
        var pointer = Directory.GetFiles(root, "current.json", SearchOption.AllDirectories).Single();
        using (var locked = new FileStream(pointer, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.AreEqual("DatasetImportFailed", (await Assert.ThrowsExactlyAsync<RdfDataException>(() => Import())).Code);
        Assert.AreEqual(imported.VersionId, (await datasets.GetInfoAsync("synthetic-dataset")).VersionId);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() => datasets.ImportAsync(new("synthetic-dataset", schema, facts), cancellation.Token));
        await Assert.ThrowsAsync<OperationCanceledException>(() => query.QueryAsync(ByDocument(), cancellation.Token));
        registry.Documents[document.DocumentId] = Search.SearchEngineTests.Snapshot();
        Assert.AreEqual("StaleSource", (await Assert.ThrowsExactlyAsync<RdfDataException>(() => query.QueryAsync(ByDocument()))).Code);
        Assert.IsEmpty(Directory.GetFiles(root, "*.tmp", SearchOption.AllDirectories));
    }

    [TestMethod]
    public async Task StoredTtlTampering_AndMissingDataset_AreExplicitErrors()
    {
        Assert.AreEqual("DatasetNotLoaded", (await Assert.ThrowsExactlyAsync<RdfDataException>(() => query.QueryAsync(ByDocument()))).Code);
        await Import();
        var stored = Directory.GetFiles(root, "facts.ttl", SearchOption.AllDirectories).Single();
        await File.AppendAllTextAsync(stored, "\n# changed bytes\n");
        Assert.AreEqual("DatasetIntegrityFailed", (await Assert.ThrowsExactlyAsync<RdfDataException>(() => query.QueryAsync(ByDocument()))).Code);
    }

    [TestMethod]
    public async Task ResultLimitAndDuplicateRuleIds_AreExplicitErrors()
    {
        using var graph = new Graph();
        for (var i = 0; i < 101; i++) RdfFixture.AddRule(graph, "synthetic-" + i, "Synthetic result limit", (document, article));
        RdfFixture.Save(graph, facts);
        await Import();
        Assert.AreEqual("TooManyResults", (await Assert.ThrowsExactlyAsync<RdfDataException>(() => query.QueryAsync(ByDocument()))).Code);
        var duplicate = RdfFixture.UriNode("urn:synthetic:duplicate-rule");
        graph.Assert(duplicate, RdfFixture.UriNode(RdfVocabulary.RdfType), RdfFixture.Term("Rule"));
        RdfFixture.Set(graph, duplicate, "ruleId", "synthetic-0");
        RdfFixture.Set(graph, duplicate, "summary", "Synthetic duplicate identifier");
        graph.Assert(duplicate, RdfFixture.Term("source"), graph.GetTriplesWithPredicate(RdfFixture.Term("source")).First().Object);
        RdfFixture.Save(graph, facts);
        Assert.AreEqual("DuplicateRuleId", (await Assert.ThrowsExactlyAsync<RdfDataException>(() => Import())).Code);
    }

    [TestMethod]
    public async Task InvalidOntologyAndRemoteFilePaths_AreRejected_AndDIRegistersDiagnosticsOnly()
    {
        await File.WriteAllTextAsync(schema, "<urn:synthetic:s> <urn:synthetic:p> <urn:synthetic:o> .");
        Assert.AreEqual("InvalidOntology", (await Assert.ThrowsExactlyAsync<RdfDataException>(() => Import())).Code);
        Assert.AreEqual("LocalFilesOnly", (await Assert.ThrowsExactlyAsync<RdfDataException>(() => datasets.ImportAsync(new("test", "https://example.invalid/schema.ttl", facts)))).Code);
        Assert.AreEqual("LocalFilesOnly", Assert.ThrowsExactly<RdfDataException>(() => new LocalRdfDatasetStore(@"\\example.invalid\share", registry)).Code);
        var services = ApplicationServices.CreateDefault(Path.Combine(directory, "Config", "settings.json"),
            Path.Combine(directory, "Data", "Documents"), rdfDataPath: root);
        Assert.IsNotNull(services.RdfDatasets);
        Assert.IsInstanceOfType<DiagnosticRdfQueryService>(services.RdfDiagnostics);
    }
}
