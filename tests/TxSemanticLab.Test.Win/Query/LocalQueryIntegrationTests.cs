using System.Text.Json;
using TxSemanticLab.App.Base.AI;
using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.App.Base.Knowledge;
using TxSemanticLab.App.Base.Query;
using TxSemanticLab.App.Base.Search;
using TxSemanticLab.Core.Models;
using TxSemanticLab.Core.Settings;
using TxSemanticLab.Test.Win.Knowledge;

namespace TxSemanticLab.Test.Win.Query;

[TestClass]
[TestCategory("LocalLlm")]
[TestCategory("LocalQuery")]
[DoNotParallelize]
public sealed class LocalQueryModelIntegrationTests
{
    [TestMethod]
    [DataRow(LlmModel.Qwen3)]
    [DataRow(LlmModel.Phi4Mini)]
    public async Task RealLocalModel_SyntheticSources_ProducesValidatedSeparatedAnswers(LlmModel model)
    {
        var root = Environment.GetEnvironmentVariable("TXSEMANTICLAB_MODEL_ROOT");
        if (string.IsNullOrWhiteSpace(root)) Assert.Inconclusive("Opt-in local models are required.");
        using var f = new QueryFixture("제1장 Synthetic rules\n제1조 (Synthetic leave)\nEligible staff receive 5 days of synthetic leave.");
        await f.Import("Eligible staff receive 5 days of synthetic leave.");
        var index = new DocumentSearchIndex(Path.Combine(f.Root, "Data", "Index"));
        await index.RebuildAsync([f.Document]);
        var backend = new CapturingBackend();
        var llm = new LocalLlmService(new LocalModelCatalog(root), backend, new LlmGenerationOptions(384, 4096));
        var orchestrator = f.Orchestrator(model: llm, search: new SqliteDocumentSearchService(index, f.Registry));
        var result = await orchestrator.ExecuteAsync(new QueryRequest("According to Article 1, how many days of synthetic leave do eligible staff receive?",
            new AppSettings(model)), f.Scope);
        var output = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(root))!, "Data", "verification", "query-stage08");
        Directory.CreateDirectory(output);
        await File.WriteAllTextAsync(Path.Combine(output, "model-" + model + ".json"), JsonSerializer.Serialize(result, new JsonSerializerOptions { WriteIndented = true }));
        await File.WriteAllTextAsync(Path.Combine(output, "synthetic-raw-" + model + ".json"), JsonSerializer.Serialize(backend.Outputs));
        Assert.IsNotEmpty(result.Pdf.Claims, string.Join(",", result.Pdf.Warnings));
        Assert.IsNotEmpty(result.Rdf.Claims, string.Join(",", result.Rdf.Warnings));
        Assert.IsTrue(result.Pdf.Evidence.All(e => e.RdfSource is null));
        Assert.IsTrue(result.Rdf.Evidence.All(e => e.RdfSource?.RuleId == "approved"));
        Assert.HasCount(2, result.GenerationSteps); // Explicit article and PDF plan are validated C#; only answer selections use LLM.
        Assert.IsTrue(result.GenerationSteps.All(s => s.Execution?.Model == model && s.Execution.Device == LlmExecutionDevice.Cpu));
        foreach (var answer in new[] { result.Pdf, result.Rdf, result.Integrated })
        foreach (var claim in answer.Claims)
            Assert.IsTrue(answer.Evidence.Single(e => e.Id == claim.EvidenceId).Content.Contains(claim.Quote, StringComparison.Ordinal));
    }

    private sealed class CapturingBackend : ILlmBackend
    {
        internal List<string> Outputs { get; } = [];
        public LlmBackendOutput Generate(LocalModelDescriptor model, string prompt, LlmExecutionDevice device,
            LlmGenerationOptions options, CancellationToken token)
        {
            var result = new GenAiLlmBackend().Generate(model, prompt, device, options, token);
            Outputs.Add(result.Text); return result;
        }
    }
}

[TestClass]
[TestCategory("LocalPdf")]
[TestCategory("LocalQuery")]
public sealed class LocalQueryPdfIntegrationTests
{
    [TestMethod]
    public async Task LocalPdf_RealIndexesAndApprovalStore_ExcludePendingRejectedAndStaleRdf()
    {
        var pdf = Environment.GetEnvironmentVariable("TXSEMANTICLAB_PDF_PATH");
        var referencePath = Environment.GetEnvironmentVariable("TXSEMANTICLAB_PDF_REFERENCE");
        if (string.IsNullOrWhiteSpace(pdf) || string.IsNullOrWhiteSpace(referencePath))
            Assert.Inconclusive("Opt-in local PDF and reference metadata are required.");
        var reference = JsonSerializer.Deserialize<Documents.LocalPdfIntegrationTests.Reference>(await File.ReadAllTextAsync(referencePath))!;
        var output = Path.Combine(Path.GetDirectoryName(referencePath)!, "query-stage08");
        var run = Path.Combine(output, "pdf-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(run);
        var documents = new FileDocumentRegistry(Path.Combine(run, "Data", "Documents"), new PdfPigTextExtractor(), new ProvisionChunker());
        var original = (await documents.RegisterAsync(new("local-stage08", "Rev.7", pdf, reference.BodyStartPage))).Snapshot;
        var indexes = new DocumentSearchIndex(Path.Combine(run, "Data", "Index"));
        await indexes.RebuildAsync([original]);
        var workflow = new RdfApprovalWorkflow(Path.Combine(run, "Data", "Workflow"), documents);
        const string dataset = "stage08-reference-only-test";
        const string actor = "integration-test-simulated-reviewer (not company approval)";
        const string reason = "Reference metadata test only, no real employment entitlement approved";
        var drafts = new[] { 50, 45, 58 }.Select(n => RdfWorkflowTests.Draft(original, "reference-" + n, n,
            "Reference metadata test only: Article " + n)).ToArray();
        var path = Path.Combine(run, "candidate-reference-only.json");
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(new CandidateJson(1, drafts)));
        await workflow.ImportCandidatesAsync(dataset, path, actor, reason);
        foreach (var n in new[] { 50, 45 })
        {
            var state = await workflow.BeginReviewAsync(dataset, "reference-" + n, 1, actor, reason);
            var candidate = state.Candidates.Single(c => c.Draft.RuleId == "reference-" + n);
            await workflow.DecideAsync(dataset, candidate.Draft.RuleId, candidate.Version, candidate.ReviewDigest!,
                n == 50 ? RuleReviewDecision.Approve : RuleReviewDecision.Reject, actor, reason);
        }
        var model = new QueryFixture.ModelStub();
        var normal = new QueryFixture.ModelStub();
        model.Respond = (p, t) => p.StartsWith("Choose", StringComparison.Ordinal)
            ? Task.FromResult("{\"articleNumber\":50}") : normal.GenerateAsync(p, new AppSettings(), t);
        var search = new ConfiguredDocumentSearchService(new SqliteDocumentSearchService(indexes, documents), new LuceneDocumentSearchService(indexes, documents));
        var query = new QueryOrchestrator(search, new ApprovedRdfQueryService(workflow), model, documents, workflow);
        var scope = new QueryScope(dataset, original.DocumentId);
        var records = new List<object>();
        foreach (var engine in new[] { SearchEngine.SQLite, SearchEngine.Lucene })
        {
            var result = await query.ExecuteAsync(new("경조휴가", new AppSettings(search: engine)), scope);
            Assert.IsNotEmpty(result.Pdf.Claims);
            Assert.IsNotEmpty(result.Rdf.Claims);
            Assert.IsTrue(result.Rdf.Evidence.All(e => e.RdfSource.RuleId == "reference-50"));
            var expected = reference.Articles.Single(a => a.Scope == "main" && a.Number == "50");
            Assert.IsTrue(result.Rdf.Evidence.All(e => e.Source.PageStart == expected.PageStart && e.Source.PageEnd == expected.PageEnd));
            records.Add(new { Engine = engine.ToString(), PdfClaims = result.Pdf.Claims.Count, RdfClaims = result.Rdf.Claims.Count,
                result.Agreement, result.RdfDatasetStatus, Sources = result.Integrated.Evidence.Select(e => new { e.Id, e.Source, e.RdfSource }) });
        }
        await documents.RegisterAsync(new(original.DocumentId, "simulated-stage08-revision", pdf, reference.BodyStartPage));
        await indexes.RebuildAsync([(await documents.LoadCurrentAsync(original.DocumentId))!]);
        var stale = await query.ExecuteAsync(new("경조휴가", new AppSettings()), scope);
        Assert.AreEqual(DatasetStatus.Outdated, stale.RdfDatasetStatus);
        Assert.AreEqual(EvidenceStatus.NotFound, stale.Rdf.Status);
        Assert.IsNotEmpty(stale.Pdf.Claims);
        Assert.IsTrue(stale.Integrated.Evidence.All(e => e.RdfSource is null));
        StringAssert.Contains(stale.Integrated.Message, "PDF만 사용됨");
        Assert.AreEqual(reference.FileSha256, await DocumentHash.FileAsync(pdf));
        await File.WriteAllTextAsync(Path.Combine(output, "pdf-validation.json"), JsonSerializer.Serialize(new
        { RunDirectory = run, Purpose = reason, LlmIsTestDouble = true, Results = records,
            AfterSimulatedRevision = new { stale.RdfDatasetStatus, stale.Rdf.Status, stale.Integrated.Message }, OriginalPdfUnchanged = true },
            new JsonSerializerOptions { WriteIndented = true }));
    }
}
