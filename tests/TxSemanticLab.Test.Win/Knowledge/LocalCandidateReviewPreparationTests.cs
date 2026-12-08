using System.Text.Json;
using System.Text.Json.Serialization;
using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.App.Base.Knowledge;
using TxSemanticLab.Core.Models;
using VDS.RDF;
using VDS.RDF.Parsing;

namespace TxSemanticLab.Test.Win.Knowledge;

[TestClass, TestCategory("LocalPdf"), TestCategory("LocalRdfReview"), DoNotParallelize]
public sealed class LocalCandidateReviewPreparationTests
{
    [TestMethod]
    public async Task LocalCandidates_ImportPending_KeepChunksAndIndex_AndNeverBecomeAnswerEvidence()
    {
        var workspace = Environment.GetEnvironmentVariable("TXSEMANTICLAB_REVIEW_WORKSPACE");
        var package = Environment.GetEnvironmentVariable("TXSEMANTICLAB_REVIEW_PACKAGE");
        if (string.IsNullOrWhiteSpace(workspace) || string.IsNullOrWhiteSpace(package))
            Assert.Inconclusive("Opt-in private local review package required.");
        var json = new JsonSerializerOptions { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
        using var bundle = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(package, "review-package.json")));
        var documentId = bundle.RootElement.GetProperty("DocumentId").GetString()!;
        var datasetId = bundle.RootElement.GetProperty("DatasetId").GetString()!;
        var registry = new FileDocumentRegistry(Path.Combine(workspace, "Data", "Documents"), new PdfPigTextExtractor(), new ProvisionChunker());
        var before = await registry.LoadCurrentAsync(documentId);
        Assert.IsNotNull(before);
        var drafts = JsonSerializer.Deserialize<CandidateJson>(await File.ReadAllTextAsync(Path.Combine(package, "candidates.json")), json)!;
        var indexFiles = Directory.GetFiles(Path.Combine(workspace, "Data", "Index"), "corpus.json", SearchOption.AllDirectories);
        Assert.IsGreaterThan(0, indexFiles.Length);
        var indexHashes = new Dictionary<string, string>();
        foreach (var file in indexFiles) indexHashes[file] = await DocumentHash.FileAsync(file);
        var workflow = new RdfApprovalWorkflow(Path.Combine(workspace, "Data", "RDF", "Workflow"), registry);
        var state = await workflow.GetStateAsync(datasetId);
        if (state.Candidates.Count == 0)
            state = File.Exists(Path.Combine(package, "structured-candidates.json"))
                ? await workflow.ImportStructuredCandidatesAsync(datasetId, package, "assistant:local-review-preparation", "Prepare full unapproved package; no approval.")
                : await workflow.ImportCandidatesAsync(datasetId, Path.Combine(package, "candidates.json"),
                    "assistant:local-review-preparation", "Prepare unapproved source-linked drafts for human comparison; no approval.");
        Assert.HasCount(drafts.Rules.Count, state.Candidates);
        Assert.IsTrue(state.Candidates.All(c => c.Status == RuleReviewStatus.Pending && c.ApprovalDigest is null));
        foreach (var draft in drafts.Rules)
        {
            var candidate = state.Candidates.Single(c => c.Draft.RuleId == draft.RuleId);
            Assert.AreEqual(JsonSerializer.Serialize(draft), JsonSerializer.Serialize(candidate.Draft));
            var context = await workflow.GetReviewContextAsync(datasetId, draft.RuleId);
            Assert.IsGreaterThan(0, context.CurrentSourceChunks.Count);
            Assert.IsFalse(candidate.NeedsSourceRefresh);
        }
        var request = new RdfQueryRequest("rules-by-document-v1",
            new Dictionary<string,string> { ["datasetId"] = datasetId, ["documentId"] = documentId });
        Assert.IsEmpty(await new ApprovedRdfQueryService(workflow).QueryAsync(request));
        var reopened = new RdfApprovalWorkflow(Path.Combine(workspace, "Data", "RDF", "Workflow"), registry);
        Assert.IsEmpty(await new ApprovedRdfQueryService(reopened).QueryAsync(request));
        var stateFile = Directory.GetFiles(Path.Combine(workspace,"Data","RDF","Workflow"), "approved.ttl", SearchOption.AllDirectories).Single();
        using var graph = new Graph();
        new TurtleParser().Load(graph, stateFile);
        Assert.AreEqual(0, graph.Triples.Count);
        var after = await registry.LoadCurrentAsync(documentId);
        Assert.AreEqual(JsonSerializer.Serialize(before), JsonSerializer.Serialize(after));
        foreach (var item in indexHashes) Assert.AreEqual(item.Value, await DocumentHash.FileAsync(item.Key));
        Assert.IsFalse(state.History.Any(e => e.Action == "Approve" || e.Action == "ReviewStarted"));
        await File.WriteAllTextAsync(Path.Combine(package, "verification.json"), JsonSerializer.Serialize(new
        {
            PendingRules = state.Candidates.Count, ApprovedRules = 0, AnswerEvidenceBeforeApproval = 0,
            AnswerEvidenceAfterRestart = 0, ApprovedTurtleTriples = graph.Triples.Count,
            ChunkCount = after!.Chunks.Count, SnapshotId = after.SnapshotId, FileSha256 = after.FileSha256,
            ChunkStructureAndContentsUnchanged = true, IndexUnchanged = true,
            DatasetId = datasetId, Generation = state.GenerationId, HistoryActions = state.History.Select(e => e.Action),
            HumanApprovalPerformed = false
        }, json));
    }
}
