using System.Text.Json;
using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.App.Base.Knowledge;
using TxSemanticLab.Core.Models;

namespace TxSemanticLab.Test.Win.Knowledge;

[TestClass]
[TestCategory("LocalPdf")]
public sealed class LocalApprovalIntegrationTests
{
    [TestMethod]
    public async Task LocalPdf_ReferenceOnlyCandidates_VerifyRuleApprovalRejectionHistoryAndOldVersionExclusion()
    {
        var pdf = Environment.GetEnvironmentVariable("TXSEMANTICLAB_PDF_PATH");
        var referencePath = Environment.GetEnvironmentVariable("TXSEMANTICLAB_PDF_REFERENCE");
        if (string.IsNullOrWhiteSpace(pdf) || string.IsNullOrWhiteSpace(referencePath))
            Assert.Inconclusive("Opt-in local PDF and independent reference paths are required.");
        var reference = JsonSerializer.Deserialize<Documents.LocalPdfIntegrationTests.Reference>(await File.ReadAllTextAsync(referencePath))!;
        var output = Path.Combine(Path.GetDirectoryName(referencePath)!, "approval-stage06");
        var run = Path.Combine(output, "run-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(run);
        const string datasetId = "workflow-reference-only-test";
        const string actor = "integration-test-simulated-reviewer (not company approval)";
        const string reason = "Integration test of reference metadata only; no employment entitlements approved";
        var registry = new FileDocumentRegistry(Path.Combine(run, "Data", "Documents"), new PdfPigTextExtractor(), new ProvisionChunker());
        var original = (await registry.RegisterAsync(new("local-stage06-pdf", "Rev.7", pdf, reference.BodyStartPage))).Snapshot;
        var drafts = new[] { 50, 45, 58 }.Select(number => RdfWorkflowTests.Draft(original, "reference-" + number, number,
            "Reference metadata only; simulated test review: " + original.Chunks.Single(c => c.Kind == DocumentChunkKind.Article && c.ArticleNo == number).ArticleTitle)).ToArray();
        var jsonPath = Path.Combine(run, "reference-candidates.json");
        await File.WriteAllTextAsync(jsonPath, JsonSerializer.Serialize(new CandidateJson(1, drafts), new JsonSerializerOptions { WriteIndented = true }));
        var workflowRoot = Path.Combine(run, "Data", "Workflow");
        var workflow = new RdfApprovalWorkflow(workflowRoot, registry);
        IRdfQueryService query = new ApprovedRdfQueryService(workflow);
        await workflow.ImportCandidatesAsync(datasetId, jsonPath, actor, reason);
        var request = new RdfQueryRequest("rules-by-document-v1", new Dictionary<string, string>
        {
            ["datasetId"] = datasetId, ["documentId"] = original.DocumentId
        });
        Assert.IsEmpty(await query.QueryAsync(request));
        var reviewing = await workflow.BeginReviewAsync(datasetId, "reference-50", 1, actor, reason);
        var review = await workflow.GetReviewContextAsync(datasetId, "reference-50");
        Assert.HasCount(1, review.CurrentSourceChunks);
        var expected = reference.Articles.Single(a => a.Scope == "main" && a.Number == "50");
        Assert.AreEqual(expected.PageStart, review.CurrentSourceChunks[0].PageStart);
        Assert.AreEqual(expected.PageEnd, review.CurrentSourceChunks[0].PageEnd);
        await workflow.DecideAsync(datasetId, "reference-50", reviewing.Candidates.Single(c => c.Draft.RuleId == "reference-50").Version,
            review.DraftDigest, RuleReviewDecision.Approve, actor, reason);
        var reviewing45 = await workflow.BeginReviewAsync(datasetId, "reference-45", 1, actor, reason);
        var candidate45 = reviewing45.Candidates.Single(c => c.Draft.RuleId == "reference-45");
        var decided = await workflow.DecideAsync(datasetId, "reference-45", candidate45.Version, candidate45.ReviewDigest!, RuleReviewDecision.Reject, actor, reason);
        var active = await query.QueryAsync(request);
        Assert.HasCount(1, active);
        Assert.AreEqual("reference-50", active[0].RdfSource.RuleId);
        Assert.AreEqual(expected.PageStart, active[0].Source.PageStart);
        Assert.AreEqual(expected.PageEnd, active[0].Source.PageEnd);
        var exported = await workflow.ExportApprovedAsync(datasetId, Path.Combine(run, "export-before-version-change"));
        using (var graph = RdfFixture.Read(exported.FactsPath))
            Assert.AreEqual(1, graph.GetTriplesWithPredicateObject(RdfFixture.UriNode(RdfVocabulary.RdfType), RdfFixture.Term("Rule")).Count());
        Assert.HasCount(7, await workflow.GetHistoryAsync(datasetId));

        // Explicitly simulated registration metadata change: no genuine revised company PDF was supplied.
        await registry.RegisterAsync(new(original.DocumentId, "verification-only-simulated-revision", pdf, reference.BodyStartPage));
        Assert.IsEmpty(await query.QueryAsync(request));
        var outdated = await workflow.GetStateAsync(datasetId);
        Assert.AreEqual(DatasetStatus.Outdated, outdated.Status);
        Assert.IsTrue(outdated.Candidates.All(c => c.Status == RuleReviewStatus.NeedsRevision && c.NeedsSourceRefresh));
        Assert.AreEqual(3, outdated.History.Count(e => e.Action == "SourceInvalidated"));
        workflow = new RdfApprovalWorkflow(workflowRoot, registry);
        query = new ApprovedRdfQueryService(workflow);
        Assert.IsEmpty(await query.QueryAsync(request));
        // The old exported TTL is immutable evidence of the previous test approval, not a query fallback.
        using (var archived = RdfFixture.Read(exported.FactsPath))
            Assert.AreEqual(1, archived.GetTriplesWithPredicateObject(RdfFixture.UriNode(RdfVocabulary.RdfType), RdfFixture.Term("Rule")).Count());
        Assert.AreEqual(reference.FileSha256, await DocumentHash.FileAsync(pdf));
        await File.WriteAllTextAsync(Path.Combine(output, "validation.json"), JsonSerializer.Serialize(new
        {
            RunDirectory = run, DatasetId = datasetId, Purpose = reason,
            ImportedRules = 3, QueryHitsBeforeReview = 0, QueryHitsAfterOneApproval = active.Count,
            QueryHitsAfterSourceVersionChange = 0, SimulatedRevisionChange = true,
            StatusAfterVersionChange = outdated.Status.ToString(),
            StatusesBeforeVersionChange = decided.Candidates.Select(c => new { c.Draft.RuleId, Status = c.Status.ToString() }),
            ActiveTestReference = active.Select(e => new { e.Source, e.RdfSource, e.Warnings }),
            HistoryCount = outdated.History.Count,
            History = outdated.History.Select(e => new { e.Action, e.Actor, e.Reason, RuleId = e.After.Draft.RuleId,
                Before = e.Before?.Status.ToString(), After = e.After.Status.ToString(), e.At }),
            OriginalPdfUnchanged = true
        }, new JsonSerializerOptions { WriteIndented = true }));
    }
}
