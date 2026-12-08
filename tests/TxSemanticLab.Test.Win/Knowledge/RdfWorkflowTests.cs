using System.Text.Json;
using System.Text.Json.Nodes;
using TxSemanticLab.App.Base.Composition;
using TxSemanticLab.App.Base.Knowledge;
using TxSemanticLab.Core.Models;

namespace TxSemanticLab.Test.Win.Knowledge;

[TestClass]
public sealed class RdfWorkflowTests
{
    private string directory = null!;
    private string root = null!;
    private string input = null!;
    private RdfFixture.Registry registry = null!;
    private RdfApprovalWorkflow workflow = null!;
    private IRdfQueryService query = null!;
    private DocumentSnapshot document = null!;
    private const string Dataset = "synthetic-workflow";
    private const string Reviewer = "synthetic-test-reviewer";
    private const string Reason = "Synthetic workflow verification only";

    [TestInitialize]
    public void Initialize()
    {
        directory = Path.Combine(Path.GetTempPath(), "TxSemanticLab.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        root = Path.Combine(directory, "Data", "Workflow");
        input = Path.Combine(directory, "candidates.json");
        document = Search.SearchEngineTests.Snapshot();
        registry = new RdfFixture.Registry(); registry.Documents.Add(document.DocumentId, document);
        workflow = new RdfApprovalWorkflow(root, registry); query = new ApprovedRdfQueryService(workflow);
    }
    [TestCleanup]
    public void Cleanup() { if (Directory.Exists(directory)) Directory.Delete(directory, true); }

    internal static RdfRuleDraft Draft(DocumentSnapshot snapshot, string ruleId, int articleNo = 1, string summary = "Synthetic reviewed summary")
    {
        var chunk = snapshot.Chunks.Single(c => c.Kind == DocumentChunkKind.Article && c.ArticleNo == articleNo);
        return new(ruleId, summary, [new RdfRuleSource(snapshot.DocumentId, snapshot.SnapshotId, snapshot.Revision,
            chunk.ProvisionId, snapshot.FileName, chunk.PageStart, chunk.PageEnd, snapshot.FileSha256, chunk.ContentHash)]);
    }
    private async Task<RdfWorkflowSnapshot> Import(params RdfRuleDraft[] rules)
    {
        await File.WriteAllTextAsync(input, JsonSerializer.Serialize(new CandidateJson(1, rules)));
        return await workflow.ImportCandidatesAsync(Dataset, input, Reviewer, Reason);
    }
    private RdfQueryRequest Request(string? ruleId = null, string? documentId = null) => ruleId is null
        ? new("rules-by-document-v1", new Dictionary<string, string> { ["datasetId"] = Dataset, ["documentId"] = documentId ?? document.DocumentId })
        : new("rules-by-id-v1", new Dictionary<string, string> { ["datasetId"] = Dataset, ["ruleId"] = ruleId });
    private async Task<RdfWorkflowSnapshot> Approve(string ruleId)
    {
        var candidate = (await workflow.GetStateAsync(Dataset)).Candidates.Single(c => c.Draft.RuleId == ruleId);
        var review = await workflow.BeginReviewAsync(Dataset, ruleId, candidate.Version, Reviewer, Reason);
        candidate = review.Candidates.Single(c => c.Draft.RuleId == ruleId);
        return await workflow.DecideAsync(Dataset, ruleId, candidate.Version, candidate.ReviewDigest!, RuleReviewDecision.Approve, Reviewer, Reason);
    }
    private static RuleCandidate Candidate(RdfWorkflowSnapshot state, string id) => state.Candidates.Single(c => c.Draft.RuleId == id);

    [TestMethod]
    public async Task RuleLevelApproval_PublishesOnlyApprovedTtl_AndRetainsJsonReviewHistoryAcrossReopen()
    {
        await Import(Draft(document, "a"), Draft(document, "b", 2), Draft(document, "c", 3));
        Assert.IsEmpty(await query.QueryAsync(Request()));
        var reviewing = await workflow.BeginReviewAsync(Dataset, "a", 1, Reviewer, Reason);
        var context = await workflow.GetReviewContextAsync(Dataset, "a");
        Assert.HasCount(1, context.CurrentSourceChunks);
        StringAssert.Contains(context.CurrentSourceChunks[0].Content, "신청한 경우에만 유급");
        Assert.AreEqual(Candidate(reviewing, "a").ReviewDigest, context.DraftDigest);
        await workflow.DecideAsync(Dataset, "a", 2, context.DraftDigest, RuleReviewDecision.Approve, Reviewer, Reason);
        var reviewB = Candidate(await workflow.BeginReviewAsync(Dataset, "b", 1, Reviewer, Reason), "b");
        var state = await workflow.DecideAsync(Dataset, "b", reviewB.Version, reviewB.ReviewDigest!, RuleReviewDecision.Reject, Reviewer, "Synthetic rejection");
        Assert.AreEqual(RuleReviewStatus.Approved, Candidate(state, "a").Status);
        Assert.AreEqual(RuleReviewStatus.Rejected, Candidate(state, "b").Status);
        Assert.AreEqual(RuleReviewStatus.Pending, Candidate(state, "c").Status);
        Assert.AreEqual(DatasetStatus.Partial, state.Status);
        workflow = new RdfApprovalWorkflow(root, registry); query = new ApprovedRdfQueryService(workflow);
        var hits = await query.QueryAsync(Request());
        Assert.HasCount(1, hits);
        Assert.AreEqual("a", hits[0].RdfSource.RuleId);
        Assert.AreEqual("approved.ttl", hits[0].RdfSource.RdfFileName);
        Assert.IsFalse(hits[0].Warnings.Any(w => w.StartsWith("DiagnosticsOnly", StringComparison.Ordinal)));
        Assert.IsTrue(hits[0].Warnings.Any(w => w.StartsWith("VisualReviewRequired", StringComparison.Ordinal)));
        Assert.IsEmpty(await query.QueryAsync(Request("b")));
        Assert.IsEmpty(await query.QueryAsync(Request("c")));
        var history = await workflow.GetHistoryAsync(Dataset);
        Assert.HasCount(7, history);
        Assert.IsTrue(history.All(e => !string.IsNullOrWhiteSpace(e.Actor) && !string.IsNullOrWhiteSpace(e.Reason)));
        var exported = await workflow.ExportApprovedAsync(Dataset, Path.Combine(directory, "export"));
        using var graph = RdfFixture.Read(exported.FactsPath);
        Assert.AreEqual(1, graph.GetTriplesWithPredicateObject(RdfFixture.UriNode(RdfVocabulary.RdfType), RdfFixture.Term("Rule")).Count());
    }

    [TestMethod]
    public async Task ApprovalIsPerRule_EvenWhenCandidatesShareTheSamePdfProvision()
    {
        await Import(Draft(document, "condition-a"), Draft(document, "condition-b"));
        await Approve("condition-a");
        var state = await workflow.GetStateAsync(Dataset);
        Assert.AreEqual(Candidate(state, "condition-a").Draft.Sources[0].ProvisionId,
            Candidate(state, "condition-b").Draft.Sources[0].ProvisionId);
        Assert.AreEqual(RuleReviewStatus.Pending, Candidate(state, "condition-b").Status);
        var rows = await query.QueryAsync(Request());
        Assert.HasCount(1, rows);
        Assert.AreEqual("condition-a", rows[0].RdfSource.RuleId);
        Assert.IsEmpty(await query.QueryAsync(Request("condition-b")));
    }

    [TestMethod]
    public async Task ItemReview_IncludesParentConditions_WithoutChangingTheBoundSource()
    {
        var item = document.Chunks.Single(c => c.Kind == DocumentChunkKind.Item);
        var draft = new RdfRuleDraft("item-rule", "Synthetic item-level candidate", [new RdfRuleSource(document.DocumentId,
            document.SnapshotId, document.Revision, item.ProvisionId, document.FileName, item.PageStart, item.PageEnd,
            document.FileSha256, item.ContentHash)]);
        await Import(draft);
        var context = await workflow.GetReviewContextAsync(Dataset, draft.RuleId);
        Assert.IsTrue(context.CurrentSourceChunks.Any(c => c.Kind == DocumentChunkKind.Article && c.Content.Contains("신청한 경우에만 유급", StringComparison.Ordinal)));
        Assert.IsTrue(context.CurrentSourceChunks.Any(c => c.ChunkId == item.ChunkId));
        Assert.AreEqual(item.ProvisionId, context.Candidate.Draft.Sources[0].ProvisionId);
    }

    [TestMethod]
    [DataRow("Status")]
    [DataRow("ApprovalDigest")]
    [DataRow("Reviewer")]
    public async Task CandidateJson_CannotSelfApproveOrSupplyReviewMetadata(string property)
    {
        var node = JsonSerializer.SerializeToNode(new CandidateJson(1, [Draft(document, "a")]))!;
        node["Rules"]![0]![property] = "Approved";
        await File.WriteAllTextAsync(input, node.ToJsonString());
        var error = await Assert.ThrowsExactlyAsync<RdfDataException>(() => workflow.ImportCandidatesAsync(Dataset, input, Reviewer, Reason));
        Assert.AreEqual("InvalidCandidateJson", error.Code);
        Assert.AreEqual(DatasetStatus.NotBuilt, (await workflow.GetStateAsync(Dataset)).Status);
    }

    [TestMethod]
    public async Task InvalidBatch_IsAtomic_AndDuplicateOrUnknownSourcesCannotBeImported()
    {
        var other = Search.SearchEngineTests.Snapshot("unregistered-document");
        await Assert.ThrowsExactlyAsync<RdfDataException>(() => Import(Draft(document, "a"), Draft(other, "b")));
        Assert.IsEmpty((await workflow.GetStateAsync(Dataset)).Candidates);
        Assert.AreEqual("InvalidCandidateJson", (await Assert.ThrowsExactlyAsync<RdfDataException>(() => Import(Draft(document, "a"), Draft(document, "a")))).Code);
        await Import(Draft(document, "a"));
        Assert.AreEqual("CandidateExists", (await Assert.ThrowsExactlyAsync<RdfDataException>(() => Import(Draft(document, "a")))).Code);
    }

    [TestMethod]
    public async Task ReviewStateVersionAndDigest_AreRequiredBeforeApproval()
    {
        await Import(Draft(document, "a"));
        Assert.AreEqual("InvalidTransition", (await Assert.ThrowsExactlyAsync<RdfDataException>(() => workflow.DecideAsync(Dataset, "a", 1, "fake", RuleReviewDecision.Approve, Reviewer, Reason))).Code);
        var reviewed = Candidate(await workflow.BeginReviewAsync(Dataset, "a", 1, Reviewer, Reason), "a");
        Assert.AreEqual("VersionConflict", (await Assert.ThrowsExactlyAsync<RdfDataException>(() => workflow.DecideAsync(Dataset, "a", 1, reviewed.ReviewDigest!, RuleReviewDecision.Approve, Reviewer, Reason))).Code);
        Assert.AreEqual("ReviewMismatch", (await Assert.ThrowsExactlyAsync<RdfDataException>(() => workflow.DecideAsync(Dataset, "a", 2, "wrong", RuleReviewDecision.Approve, Reviewer, Reason))).Code);
        Assert.AreEqual("ReviewIdentityRequired", (await Assert.ThrowsExactlyAsync<RdfDataException>(() => workflow.DecideAsync(Dataset, "a", 2, reviewed.ReviewDigest!, RuleReviewDecision.Approve, "", Reason))).Code);
        Assert.IsEmpty(await query.QueryAsync(Request()));
    }

    [TestMethod]
    public async Task EditingApprovedRule_WithdrawsOldFact_AndRequiresFreshReviewWithPreservedOldPayload()
    {
        await Import(Draft(document, "a"));
        var approved = Candidate(await Approve("a"), "a");
        var edited = await workflow.EditAsync(Dataset, "a", approved.Version, Draft(document, "a", summary: "Changed synthetic summary"), Reviewer, Reason);
        Assert.AreEqual(RuleReviewStatus.Pending, Candidate(edited, "a").Status);
        Assert.IsEmpty(await query.QueryAsync(Request()));
        var review = Candidate(await workflow.BeginReviewAsync(Dataset, "a", 4, Reviewer, Reason), "a");
        Assert.AreEqual("ReviewMismatch", (await Assert.ThrowsExactlyAsync<RdfDataException>(() => workflow.DecideAsync(Dataset, "a", review.Version, approved.ApprovalDigest!, RuleReviewDecision.Approve, Reviewer, Reason))).Code);
        await workflow.DecideAsync(Dataset, "a", review.Version, review.ReviewDigest!, RuleReviewDecision.Approve, Reviewer, Reason);
        Assert.AreEqual("Changed synthetic summary", (await query.QueryAsync(Request()))[0].Content);
        var history = await workflow.GetHistoryAsync(Dataset, "a");
        Assert.IsTrue(history.Any(e => e.Action == "Edited" && e.Before!.Status == RuleReviewStatus.Approved && e.Before.Draft.Summary == "Synthetic reviewed summary"));
    }

    [TestMethod]
    public async Task RequestChangesRejectionAndApprovalInvalidation_KeepUnapprovedFactsOut()
    {
        await Import(Draft(document, "a"));
        var review = Candidate(await workflow.BeginReviewAsync(Dataset, "a", 1, Reviewer, Reason), "a");
        var changed = await workflow.DecideAsync(Dataset, "a", review.Version, review.ReviewDigest!, RuleReviewDecision.RequestChanges, Reviewer, Reason);
        Assert.AreEqual(RuleReviewStatus.NeedsRevision, Candidate(changed, "a").Status);
        Assert.IsEmpty(await query.QueryAsync(Request()));
        var approved = Candidate(await Approve("a"), "a");
        var invalidated = await workflow.InvalidateAsync(Dataset, "a", approved.Version, Reviewer, "Synthetic approval withdrawal");
        Assert.AreEqual(RuleReviewStatus.NeedsRevision, Candidate(invalidated, "a").Status);
        Assert.IsEmpty(await query.QueryAsync(Request()));
    }

    [TestMethod]
    public async Task ChangedDocument_OnlyInvalidatesLinkedRule_AndRebindingNeedsNewApproval()
    {
        var second = Search.SearchEngineTests.Snapshot("synthetic-b"); registry.Documents.Add(second.DocumentId, second);
        await Import(Draft(document, "a"), Draft(second, "b"));
        await Approve("a"); await Approve("b");
        registry.Documents[document.DocumentId] = Search.SearchEngineTests.Snapshot(revision: "Rev.2");
        Assert.IsEmpty(await query.QueryAsync(Request("a")));
        Assert.HasCount(1, await query.QueryAsync(Request("b")));
        var state = await workflow.GetStateAsync(Dataset);
        Assert.AreEqual(DatasetStatus.Outdated, state.Status);
        Assert.AreEqual(RuleReviewStatus.NeedsRevision, Candidate(state, "a").Status);
        Assert.AreEqual(RuleReviewStatus.Approved, Candidate(state, "b").Status);
        Assert.AreEqual(1, state.History.Count(e => e.Action == "SourceInvalidated"));
        var oldCount = state.History.Count;
        Assert.HasCount(oldCount, (await workflow.GetStateAsync(Dataset)).History);
        await workflow.EditAsync(Dataset, "a", Candidate(state, "a").Version, Draft(registry.Documents[document.DocumentId], "a"), Reviewer, Reason);
        Assert.IsEmpty(await query.QueryAsync(Request("a")));
        await Approve("a");
        Assert.AreEqual("Rev.2", (await query.QueryAsync(Request("a")))[0].Source.Revision);
    }

    [TestMethod]
    public async Task FailedApprovalCommit_PreservesStateHistoryAndTtlTogether()
    {
        await Import(Draft(document, "a"));
        var reviewState = await workflow.BeginReviewAsync(Dataset, "a", 1, Reviewer, Reason);
        var candidate = Candidate(reviewState, "a");
        var pointer = Directory.GetFiles(root, "current.json", SearchOption.AllDirectories).Single();
        using (var locked = new FileStream(pointer, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.AreEqual("WorkflowCommitFailed", (await Assert.ThrowsExactlyAsync<RdfDataException>(() => workflow.DecideAsync(Dataset, "a", 2, candidate.ReviewDigest!, RuleReviewDecision.Approve, Reviewer, Reason))).Code);
        var state = await workflow.GetStateAsync(Dataset);
        Assert.AreEqual(reviewState.GenerationId, state.GenerationId);
        Assert.HasCount(2, state.History);
        Assert.AreEqual(RuleReviewStatus.InReview, Candidate(state, "a").Status);
        Assert.IsEmpty(await query.QueryAsync(Request()));
        await workflow.DecideAsync(Dataset, "a", 2, candidate.ReviewDigest!, RuleReviewDecision.Approve, Reviewer, Reason);
        Assert.HasCount(1, await query.QueryAsync(Request()));
    }

    [TestMethod]
    public async Task FailedStaleSourceCommit_FailsClosed_InsteadOfReturningOldApprovedFacts()
    {
        await Import(Draft(document, "a")); await Approve("a");
        registry.Documents[document.DocumentId] = Search.SearchEngineTests.Snapshot(revision: "Rev.2");
        var pointer = Directory.GetFiles(root, "current.json", SearchOption.AllDirectories).Single();
        using (var locked = new FileStream(pointer, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.AreEqual("WorkflowCommitFailed", (await Assert.ThrowsExactlyAsync<RdfDataException>(() => query.QueryAsync(Request()))).Code);
        Assert.IsEmpty(await query.QueryAsync(Request()));
    }

    [TestMethod]
    [DataRow("state.json")]
    [DataRow("approved.ttl")]
    [DataRow("ontology.ttl")]
    [DataRow("manifest.json")]
    public async Task TamperedStateHistoryOrTtl_IsRejected(string name)
    {
        var state = await Import(Draft(document, "a"));
        var file = Directory.GetFiles(root, name, SearchOption.AllDirectories).Single(path => path.Contains(state.GenerationId, StringComparison.Ordinal));
        await File.AppendAllTextAsync(file, "\n# tampered\n");
        Assert.AreEqual("WorkflowIntegrityFailed", (await Assert.ThrowsExactlyAsync<RdfDataException>(() => query.QueryAsync(Request()))).Code);
    }

    [TestMethod]
    public async Task CancellationAndDefaultDI_DoNotIntroduceLLMOrUnreviewedQueryFallback()
    {
        await Import(Draft(document, "a"));
        using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        await Assert.ThrowsAsync<OperationCanceledException>(() => workflow.BeginReviewAsync(Dataset, "a", 1, Reviewer, Reason, cancellation.Token));
        await Assert.ThrowsAsync<OperationCanceledException>(() => query.QueryAsync(Request(), cancellation.Token));
        Assert.AreEqual(RuleReviewStatus.Pending, Candidate(await workflow.GetStateAsync(Dataset), "a").Status);
        using var duringSourceCheck = new CancellationTokenSource();
        registry.OnLoad = () => duringSourceCheck.Cancel();
        try
        {
            await Assert.ThrowsAsync<OperationCanceledException>(() => workflow.BeginReviewAsync(Dataset, "a", 1, Reviewer, Reason, duringSourceCheck.Token));
        }
        finally { registry.OnLoad = null; }
        Assert.AreEqual(RuleReviewStatus.Pending, Candidate(await workflow.GetStateAsync(Dataset), "a").Status);
        var services = ApplicationServices.CreateDefault(Path.Combine(directory, "Config", "settings.json"),
            Path.Combine(directory, "Data", "Documents"), rdfDataPath: Path.Combine(directory, "Data", "RDF"));
        Assert.IsInstanceOfType<ApprovedRdfQueryService>(services.RdfQuery);
        Assert.IsInstanceOfType<DiagnosticRdfQueryService>(services.RdfDiagnostics);
        Assert.AreEqual("WorkflowNotCreated", (await Assert.ThrowsExactlyAsync<RdfDataException>(() => services.RdfQuery!.QueryAsync(Request()))).Code);
    }
}
