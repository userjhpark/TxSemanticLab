using System.Text.Json;
using TxSemanticLab.App.Base.Evaluation;
using TxSemanticLab.App.Base.Knowledge;
using TxSemanticLab.App.Base.Presentation;
using TxSemanticLab.App.Base.Query;
using TxSemanticLab.Core.Models;
using TxSemanticLab.Test.Win.Knowledge;

namespace TxSemanticLab.Test.Win.Query;

[TestClass]
public sealed class RdfFactSummaryTests
{
    private static (QueryFixture Fixture, RdfWorkflowSnapshot State, VerifiedEvidence Evidence, AnswerClaim Claim) Create(
        string summary = "합성 대상은 7일을 사용할 수 있다. 사전 신청을 해야 한다. 예외는 별도 확인한다.",
        string original = "합성 원문: 신청한 직원은 7일을 사용한다.", bool blocked = false)
    {
        var f = new QueryFixture("제1조 (합성 규칙)\n" + original, singlePage: true);
        var chunk = f.Document.Chunks.Single(c => c.Kind == DocumentChunkKind.Article);
        var draft = RdfWorkflowTests.Draft(f.Document, "synthetic-rule", 1, summary);
        var body = JsonSerializer.Serialize(new { RuleId = draft.RuleId, Summary = summary,
            SourceBindings = new[] { new { BindingId = "source", ProvisionId = chunk.ProvisionId, Quote = original } },
            Conditions = new[] { new { Label = "사전 신청" } },
            ReviewAnnotations = new { ApplicabilityUnconfirmed = blocked, UnconfirmedItems = new[] { new { Label = "합성 기준일 미확정" } } } });
        var attachment = new StructuredReviewBinding(2, "synthetic", 3, "unused", [], "digest", f.Document.DocumentId,
            "digest", "urn:synthetic", body, "", "", []);
        var state = new RdfWorkflowSnapshot(1, "synthetic", "generation", null,
            [new(draft, 1, RuleReviewStatus.Approved, "review", "approval", false, attachment)], []);
        var e = new Evidence("R01", summary, new(f.Document.DocumentId, f.Document.Revision, chunk.ProvisionId,
            f.Document.FileName, chunk.PageStart, chunk.PageEnd), [], new("synthetic", "generation", draft.RuleId,
                "urn:synthetic", "approved.ttl", "ontology.ttl"));
        return (f, state, new(e, f.Document.SnapshotId, f.Document.FileSha256, "generation"), new("R01", summary));
    }
    [TestMethod]
    public void LeadQualificationsConditionsAndUnknownsKeepEveryReviewedSentence_SeparateFromLiteralPdf()
    {
        var(f,s,e,c) = Create(); using var owned = f;
        var facts = RdfFactSummaryBuilder.Build([c], [e], s, f.Document); var fact = facts.Single();
        Assert.AreEqual("제1조 (합성 규칙): 합성 대상은 7일을 사용할 수 있다.", fact.Text);
        Assert.AreEqual(3, fact.ProjectionVersion);
        Assert.IsNotNull(fact.SubjectContext);
        Assert.AreEqual(c.Quote, string.Join(" ", new[] { fact.Text[(fact.SubjectContext.Text.Length + 2)..] }.Concat(fact.Qualifications)));
        CollectionAssert.AreEqual(new[] { "사전 신청" }, fact.Conditions.ToArray());
        CollectionAssert.AreEqual(new[] { "합성 기준일 미확정" }, fact.UnconfirmedItems.ToArray());
        foreach (var q in fact.OriginalQuotes)
        {
            var source = f.Document.Chunks.Single(x => x.ProvisionId == q.Source.ProvisionId);
            Assert.AreEqual(q.Text, source.Content.Substring(q.Start, q.Text.Length));
            Assert.AreEqual(f.Document.SnapshotId, q.SnapshotId); Assert.AreEqual(f.Document.FileSha256, q.FileSha256);
            Assert.AreNotEqual(c.Quote, q.Text);
        }
        var answer = new QueryAnswer(AnswerKind.Rdf, EvidenceStatus.Partial, "", [c], [e.Evidence], [], facts);
        var text = QueryPresenter.AnswerText(answer);
        StringAssert.Contains(text, "사실 요약"); StringAssert.Contains(text, "PDF 원문 인용");
        StringAssert.Contains(text, "미확정 · 적용 판단 보류"); StringAssert.Contains(text, "사전 신청을 해야 한다.");
        StringAssert.Contains(text, "승인된 텍스트에서 구성");
    }
    [TestMethod]
    public void LongLiteralBindingHasExactContinuations_WithoutSplittingSurrogatePairOrDroppingExceptions()
    {
        var original = new string('가', 239) + "😀" + new string('나', 240) + " 예외를 유지한다.";
        var(f,s,e,c) = Create(original: original); using var owned = f;
        var quotes = RdfFactSummaryBuilder.Build([c], [e], s, f.Document).Single().OriginalQuotes;
        Assert.IsGreaterThan(1, quotes.Count); Assert.AreEqual(original, string.Concat(quotes.Select(q => q.Text)));
        Assert.IsTrue(quotes.All(q => q.Text.Length <= 240 && !char.IsHighSurrogate(q.Text[^1]) && !char.IsLowSurrogate(q.Text[0])));
    }
    [TestMethod]
    [DataRow(RuleReviewStatus.Pending, false)]
    [DataRow(RuleReviewStatus.Rejected, false)]
    [DataRow(RuleReviewStatus.NeedsRevision, true)]
    public void UnapprovedOrStaleRuleCannotProduceFact(RuleReviewStatus status, bool refresh)
    {
        var(f,s,e,c) = Create(); using var owned = f;
        s = s with { Candidates = [s.Candidates[0] with { Status = status, NeedsSourceRefresh = refresh }] };
        Assert.ThrowsExactly<QueryValidationException>(() => RdfFactSummaryBuilder.Build([c], [e], s, f.Document));
    }
    [TestMethod]
    public void ScopeUnconfirmedRuleIsNeverProjectedEvenWithApprovedStatus()
    {
        var(f,s,e,c) = Create(blocked: true); using var owned = f;
        var error = Assert.ThrowsExactly<QueryValidationException>(() => RdfFactSummaryBuilder.Build([c], [e], s, f.Document));
        Assert.AreEqual("FactAutomaticApplicabilityBlocked", error.Code);
    }
    [TestMethod]
    [DataRow("generation")]
    [DataRow("snapshot")]
    [DataRow("file")]
    [DataRow("partial")]
    [DataRow("unknown-id")]
    public void ChangedIdentityOrPartialOrInventedClaimCannotAcquireFullFact(string fault)
    {
        var(f,s,e,c) = Create(); using var owned = f;
        if (fault == "generation") e = e with { ApprovalGeneration = "old" };
        if (fault == "snapshot") e = e with { SnapshotId = "old" };
        if (fault == "file") e = e with { FileSha256 = "changed" };
        if (fault == "partial") c = new("R01", "7일");
        if (fault == "unknown-id") c = new("R99", c.Quote);
        Assert.ThrowsExactly<QueryValidationException>(() => RdfFactSummaryBuilder.Build([c], [e], s, f.Document));
    }
    [TestMethod]
    public void InventedPdfQuoteFailsRatherThanUsingApprovedSummaryAsPdfOriginal()
    {
        var(f,s,e,c) = Create(); using var owned = f;
        var candidate = s.Candidates[0]; var bound = candidate.Structured!;
        var altered = System.Text.Json.Nodes.JsonNode.Parse(bound.RuleJson)!;
        altered["SourceBindings"]![0]!["Quote"] = "가짜 원문입니다.";
        bound = bound with { RuleJson = altered.ToJsonString() };
        s = s with { Candidates = [candidate with { Structured = bound }] };
        var error = Assert.ThrowsExactly<QueryValidationException>(() => RdfFactSummaryBuilder.Build([c], [e], s, f.Document));
        Assert.AreEqual("FactOriginalQuoteMismatch", error.Code);
    }
    [TestMethod]
    public void NewFactTextIsNeverCountedByUnchangedOfficialQuoteScorer()
    {
        var(f,s,e,c) = Create(); using var owned = f;
        var fact = new RdfFactSummary("R01", "synthetic-rule", "generation", "골드 전용 표식 9123", [], [], [], []);
        var answer = new QueryAnswer(AnswerKind.Rdf, EvidenceStatus.Partial, "골드 전용 표식 9123", [c], [e.Evidence], [], [fact]);
        var expected = new EvaluationCase("Q01", "합성 질문", "합성", [1], true, ExpectedReviewStatus.Confirmed,
            "synthetic-reviewer", "synthetic", [new(["9123"])], "독립 합성 원문", [1]);
        var measured = EvaluationScoring.Measure(expected, answer, new HashSet<string> { "R01" });
        Assert.AreEqual(1d, measured.CitationIntegrity.Value); Assert.IsFalse(measured.ExpectedFactMatch);
    }
    [TestMethod]
    public void ConflictingAnswerNeverDisplaysFactConclusionOrPdfQuotesAsUnifiedFact()
    {
        var(f,s,e,c) = Create(); using var owned = f;
        var facts = RdfFactSummaryBuilder.Build([c], [e], s, f.Document);
        var answer = new QueryAnswer(AnswerKind.Integrated, EvidenceStatus.Conflict, "충돌로 결론 보류", [c], [e.Evidence], [], facts);
        Assert.AreEqual(answer.Message, QueryPresenter.IntegratedText(answer));
    }
    [TestMethod]
    [DataRow("합성 신청을 허용한다. 다른 가지와는 또는 관계이고 기준일은 미확정이다. 별도 예외를 확인한다.", "또는 관계", "별도 예외를 확인한다.")]
    [DataRow("합성 허용 의무의 예외이다. 경계값은 미만이 아니며 자동 금지로 바꾸지 않는다.", "자동 금지로 바꾸지 않는다", "")]
    [DataRow("합성 조건을 적용한다. 두 조건은 그리고 관계이다. 날짜는 미확정이다.", "그리고 관계", "날짜는 미확정이다.")]
    public void ReviewedLogicalOrExceptionQualifierIsVisibleInSingleLeadSentence(string summary,string critical,string remaining)
    {
        var projected=RdfFactSummaryBuilder.ProjectReviewedSummary(summary);
        Assert.AreEqual(2,projected.Version);StringAssert.Contains(projected.Lead,critical);
        Assert.HasCount(1,System.Text.RegularExpressions.Regex.Split(projected.Lead,@"(?<=\.)\s+"));
        Assert.AreEqual(remaining,string.Join(" ",projected.Qualifications));
        static string Words(string text)=>System.Text.RegularExpressions.Regex.Replace(text,@"[\s().;]","");
        Assert.AreEqual(Words(summary),Words(string.Join(" ",new[]{projected.Lead}.Concat(projected.Qualifications))));
    }
    [TestMethod]
    public void RelationAndPolarityAreNeverRewrittenToMatchAnExpectedAnswer()
    {
        var p=RdfFactSummaryBuilder.ProjectReviewedSummary("합성 규칙이다. 두 조건은 그리고 관계이며 자동 금지이다.");
        StringAssert.Contains(p.Lead,"그리고 관계");StringAssert.Contains(p.Lead,"자동 금지이다");
        Assert.IsFalse(p.Lead.Contains("또는",StringComparison.Ordinal));Assert.IsFalse(p.Lead.Contains("아님",StringComparison.Ordinal));
    }
    [TestMethod]
    public void PromotionPreservesInterveningClausesAndFirstSentenceOnlyMarkerNeedsNoPromotion()
    {
        var p=RdfFactSummaryBuilder.ProjectReviewedSummary("합성 원칙이다. 중간 신청 조건이다. 다른 가지와 또는 관계이다. 추후 날짜 확인이 필요하다.");
        StringAssert.Contains(p.Lead,"중간 신청 조건이다");Assert.HasCount(1,p.Qualifications);
        var unchanged=RdfFactSummaryBuilder.ProjectReviewedSummary("다른 가지와 또는 관계이다. 미확정 날짜를 확인한다.");
        Assert.AreEqual(1,unchanged.Version);Assert.AreEqual("다른 가지와 또는 관계이다.",unchanged.Lead);
    }
    [TestMethod]
    public void OldSerializedFactsDefaultToProjectionVersionOne()
    {
        var original=new RdfFactSummary("R01","synthetic","generation","합성 사실이다.",[],[],[],[]);
        var node=System.Text.Json.Nodes.JsonNode.Parse(JsonSerializer.Serialize(original))!;
        node.AsObject().Remove("ProjectionVersion");
        var restored=JsonSerializer.Deserialize<RdfFactSummary>(node.ToJsonString())!;
        Assert.AreEqual(1,restored.ProjectionVersion);
    }

    [TestMethod]
    public void SubjectUsesLiteralSourceHeadingWithoutReadingQuestionGoldOrChangingApprovedClaim()
    {
        var (f, state, evidence, claim) = Create(summary: "총 휴가일수는 25일을 한도로 한다."); using var owned = f;
        var fact = RdfFactSummaryBuilder.Build([claim], [evidence], state, f.Document).Single();
        Assert.AreEqual("제1조 (합성 규칙): 총 휴가일수는 25일을 한도로 한다.", fact.Text);
        var context = fact.SubjectContext!;
        var chunk = f.Document.Chunks.Single(c => c.ProvisionId == context.Source.ProvisionId);
        Assert.AreEqual(context.Text, chunk.Content.Substring(context.Start, context.Text.Length));
        Assert.AreEqual(f.Document.SnapshotId, context.SnapshotId); Assert.AreEqual(f.Document.FileSha256, context.FileSha256);
        Assert.AreEqual(state.Candidates[0].Draft.Summary, claim.Quote);
        Assert.HasCount(1, fact.OriginalQuotes); Assert.AreEqual("source", fact.OriginalQuotes[0].BindingId);
    }
    [TestMethod]
    public void ExplicitSubjectIsNotDuplicated_AndContextCannotBeUsedWithoutItsProjectionVersion()
    {
        var (f,s,e,c) = Create(summary: "합성 규칙의 휴가는 사전 신청이 필요하다."); using var owned = f;
        var fact = RdfFactSummaryBuilder.Build([c], [e], s, f.Document).Single();
        Assert.AreEqual(1, fact.ProjectionVersion); Assert.IsNull(fact.SubjectContext); Assert.AreEqual(c.Quote, fact.Text);
        Assert.ThrowsExactly<ArgumentException>(() => new RdfFactSummary("R01","rule","gen","text",[],[],[],[],3));
    }
    [TestMethod]
    public void SubjectHeadingWithForgedContentHashFailsClosed()
    {
        var (f,s,e,c) = Create(); using var owned = f;
        var article = f.Document.Chunks.Single(x => x.Kind == DocumentChunkKind.Article);
        var bad = new DocumentChunk(article.DocumentId, article.Revision, article.FileName, article.ChunkId,
            article.ProvisionId,article.ParentChunkId,article.Kind,article.ArticleNo,article.ArticleTitle,
            article.PageStart,article.PageEnd,article.Content,"forged");
        // Bind an item source so the altered ancestor is distinct from the original quote source.
        var paragraph = new DocumentChunk(article.DocumentId,article.Revision,article.FileName,"child",article.ProvisionId+"/paragraph/1",
            article.ChunkId,DocumentChunkKind.Paragraph,article.ArticleNo,article.ArticleTitle,1,1,article.Content,article.ContentHash);
        var doc = new DocumentSnapshot(f.Document.DocumentId,f.Document.Revision,f.Document.FileName,f.Document.SnapshotId,
            f.Document.PreviousSnapshotId,f.Document.ImportedAt,f.Document.FileSha256,f.Document.ParserVersion,f.Document.BodyStartPage,
            f.Document.Pages,[bad,paragraph],f.Document.Warnings);
        var candidate = s.Candidates[0]; var draft = candidate.Draft;
        var old = draft.Sources[0];
        var src = new RdfRuleSource(old.DocumentId,old.SnapshotId,old.Revision,paragraph.ProvisionId,old.FileName,old.PageStart,old.PageEnd,old.FileSha256,old.ContentHash);
        var body = System.Text.Json.Nodes.JsonNode.Parse(candidate.Structured!.RuleJson)!;
        body["SourceBindings"]![0]!["ProvisionId"] = paragraph.ProvisionId;
        s = s with { Candidates = [candidate with { Draft = new RdfRuleDraft(draft.RuleId,draft.Summary,[src]), Structured = candidate.Structured with { RuleJson = body.ToJsonString() } }] };
        var ev = new Evidence(e.Evidence.Id,e.Evidence.Content,new SourceReference(old.DocumentId,old.Revision,paragraph.ProvisionId,old.FileName,old.PageStart,old.PageEnd),e.Evidence.Warnings,e.Evidence.RdfSource);
        Assert.AreEqual("FactSubjectSourceMismatch", Assert.ThrowsExactly<QueryValidationException>(() =>
            RdfFactSummaryBuilder.Build([c],[e with { Evidence = ev }],s,doc)).Code);
    }

}
