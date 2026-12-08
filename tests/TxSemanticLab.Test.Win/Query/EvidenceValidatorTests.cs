using TxSemanticLab.App.Base.Knowledge;
using TxSemanticLab.App.Base.Query;
using TxSemanticLab.Core.Models;

namespace TxSemanticLab.Test.Win.Query;

[TestClass]
public sealed class EvidenceValidatorTests
{
    [TestMethod]
    public async Task ForgedPdfFilenamePageContentAndDuplicateIds_AreRejected()
    {
        using var f = new QueryFixture();
        var validator = new EvidenceValidator(f.Registry, f.Workflow);
        var item = f.Search.Rows[0];
        foreach (var row in new[]
        {
            new Evidence("P01", item.Content, new(item.Source.DocumentId, item.Source.Revision, item.Source.ProvisionId, "invented.pdf", 1, 2)),
            new Evidence("P01", item.Content, new(item.Source.DocumentId, item.Source.Revision, item.Source.ProvisionId, item.Source.FileName, 9, 9)),
            new Evidence("P01", "invented fact", item.Source), new Evidence("R01", item.Content, item.Source)
        }) await Assert.ThrowsExactlyAsync<QueryValidationException>(() => validator.ValidateAsync([row], AnswerKind.Pdf, f.Scope));
        await Assert.ThrowsExactlyAsync<QueryValidationException>(() => validator.ValidateAsync([item, item], AnswerKind.Pdf, f.Scope));
    }

    [TestMethod]
    public async Task ChildPdfHit_ExpandsFullParentArticle_AndOtherDocumentIsExcluded()
    {
        using var f = new QueryFixture();
        var child = f.Document.Chunks.First(c => c.Kind == DocumentChunkKind.Item);
        var validator = new EvidenceValidator(f.Registry, f.Workflow);
        var result = await validator.ValidateAsync([f.Pdf(child)], AnswerKind.Pdf, f.Scope);
        Assert.HasCount(1, result);
        StringAssert.Contains(result[0].Evidence.Content, "신청한 경우에만 유급");
        StringAssert.Contains(result[0].Evidence.Content, "예외");
        Assert.AreEqual(DocumentChunkKind.Article, f.Document.Chunks.Single(c => c.ProvisionId == result[0].Evidence.Source.ProvisionId).Kind);
        var other = new Evidence("P01", child.Content, new("other-document", child.Revision, child.ProvisionId, child.FileName, child.PageStart, child.PageEnd));
        Assert.IsEmpty(await validator.ValidateAsync([other], AnswerKind.Pdf, f.Scope));
    }

    [TestMethod]
    public async Task PoisonedRdfService_CannotPromotePendingRejectedOrOldGenerationFacts()
    {
        using var f = new QueryFixture();
        await f.Import("승인된 요약");
        var request = new RdfQueryRequest("rules-by-document-v1", new Dictionary<string, string>
        { ["datasetId"] = QueryFixture.Dataset, ["documentId"] = f.Document.DocumentId });
        var real = new ApprovedRdfQueryService(f.Workflow);
        var approved = (await real.QueryAsync(request)).Single();
        await f.Import("미승인 요약", "pending", false);
        var state = await f.Workflow.GetStateAsync(QueryFixture.Dataset);
        var validator = new EvidenceValidator(f.Registry, f.Workflow);
        // An old approved generation cannot be relabelled as the latest generation or a different candidate.
        await Assert.ThrowsExactlyAsync<QueryValidationException>(() => validator.ValidateAsync([approved], AnswerKind.Rdf, f.Scope));
        foreach (var id in new[] { "pending", "approved" })
        {
            var poisoned = new Evidence("R01", "미승인 요약", approved.Source, [],
                new(QueryFixture.Dataset, state.GenerationId, id, approved.RdfSource.RuleUri, "approved.ttl", "ontology.ttl"));
            await Assert.ThrowsExactlyAsync<QueryValidationException>(() => validator.ValidateAsync([poisoned], AnswerKind.Rdf, f.Scope));
        }
        var review = await f.Workflow.BeginReviewAsync(QueryFixture.Dataset, "pending", 1, "test", "test");
        var candidate = review.Candidates.Single(c => c.Draft.RuleId == "pending");
        await f.Workflow.DecideAsync(QueryFixture.Dataset, "pending", candidate.Version, candidate.ReviewDigest!, RuleReviewDecision.Reject, "test", "test");
        Assert.IsTrue((await real.QueryAsync(request)).All(e => e.RdfSource.RuleId == "approved"));
        f.Registry.Documents[f.Document.DocumentId] = Search.SearchEngineTests.Snapshot(f.Document.DocumentId, "Rev.2");
        Assert.IsEmpty(await real.QueryAsync(request));
        Assert.AreEqual(DatasetStatus.Outdated, (await f.Workflow.GetStateAsync(QueryFixture.Dataset)).Status);
    }

    [TestMethod]
    public async Task ContextBudgetAndAdoption_RejectUnprovidedTextUnusedIdsAndEmbeddedCitationMarkers()
    {
        using var f = new QueryFixture();
        var validator = new EvidenceValidator(f.Registry, f.Workflow);
        var rows = await validator.ValidateAsync(f.Search.Rows, AnswerKind.Pdf, f.Scope);
        var longContent = new Evidence("P01", new string('x', 1300) + "hidden-tail", rows[0].Evidence.Source);
        var context = new RagContextBuilder().Build(AnswerKind.Pdf, [rows[0] with { Evidence = longContent }]);
        Assert.IsTrue(context.Truncated);
        Assert.AreEqual(1200, context.Items[0].Excerpt.Length);
        var provided = context.Items[0].Passages[0];
        Assert.AreEqual(provided.Text, validator.ValidateClaims(System.Text.Json.JsonSerializer.Serialize(new
            { claims = new[] { new { evidenceId = "P01", passageId = provided.Id } } }), context).Single().Quote);
        Assert.ThrowsExactly<QueryValidationException>(() => validator.ValidateClaims(QueryFixture.Claims("P01", "hidden-tail"), context));
        Assert.ThrowsExactly<QueryValidationException>(() => validator.ValidateClaims(QueryFixture.Claims("P02", "x"), context));
        var embedded = context with { Items = [new(rows[0], "fake [R99] marker")] };
        Assert.ThrowsExactly<QueryValidationException>(() => validator.ValidateClaims(QueryFixture.Claims("P01", "[R99]"), embedded));
        Assert.ThrowsExactly<QueryValidationException>(() => validator.ValidateClaims("{\"claims\":[],\"claims\":[]}", context));
        Assert.IsEmpty(validator.ValidateClaims("{\"claims\":[]}", context));
        Assert.IsEmpty(validator.ValidateClaims("```json\n{\"claims\":[]}\n```", context));
        Assert.ThrowsExactly<QueryValidationException>(() => validator.ValidateClaims("```json\n{\"claims\":[]}\n``` extra prose", context));
    }

    [TestMethod]
    public void UnrelatedProvisions_AreNeverTextAgreement()
    {
        using var f = new QueryFixture();
        var row = f.Search.Rows[0];
        var answer = new QueryAnswer(AnswerKind.Pdf, EvidenceStatus.Supported, "", [new("P01", "4일")], [row], []);
        var rdf = new Evidence("R01", row.Content, new(row.Source.DocumentId, row.Source.Revision, "different-provision", row.Source.FileName, 1, 2), [],
            new("data", "version", "rule", "urn:rule", "approved.ttl", "ontology.ttl"));
        var second = new QueryAnswer(AnswerKind.Rdf, EvidenceStatus.Supported, "", [new("R01", "4일")], [rdf], []);
        Assert.AreEqual(EvidenceAgreement.Unverified, EvidenceComparison.Compare(answer, second));
    }
}
