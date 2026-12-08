using System.Text.Json;
using TxSemanticLab.App.Base.Query;
using TxSemanticLab.Core.Models;
using TxSemanticLab.Core.Settings;
using TxSemanticLab.Test.Win.Search;

namespace TxSemanticLab.Test.Win.Query;

[TestClass]
public sealed class GroundedRetrievalTests
{
    private static DocumentSnapshot Corpus() => SearchEngineTests.Snapshot(text:
        "제1장 합성\n제91조 (연차유급휴가)\n연차 일반 기준이다.\n제23조 (연차유급휴가의 사용촉진)\n연차 사용촉진 기준이다.\n" +
        "제7조 (경조휴가)\n본인과 자녀의 결혼은 별도 확인한다.\n제101조 (육아휴직)\n합성 육아휴직 기준이다.");

    [TestMethod]
    [DataRow("연차휴가는 최대 며칠인가요?", 91)]
    [DataRow("연차유급휴가의 사용촉진 기준은 무엇인가요?", 23)]
    [DataRow("연차 사용촉진 대상은 무엇인가요?", 23)]
    [DataRow("자녀가 결혼하면 휴가는 어떻게 되나요?", 7)]
    [DataRow("육아\u200B휴직 대상은 무엇인가요?", 101)]
    [DataRow("제23조 내용은 무엇인가요?", 23)]
    public void PlansUseActualDocumentHeadingsAndAnchors_NotEvaluationArticleNumbers(string question, int number)
    {
        var doc = Corpus(); var plan = DocumentQuestionAnalysis.Create(question, doc);
        Assert.IsNotNull(plan);
        Assert.IsTrue(plan.Provisions.All(p => p.Contains("/article/" + number, StringComparison.Ordinal)));
        Assert.IsNotEmpty(plan.Terms);
    }
    [TestMethod]
    public void ExplicitMissingArticleDoesNotSelectOtherRules_AndAmbiguousAnchorsAreNotUnique()
    {
        Assert.IsEmpty(DocumentQuestionAnalysis.Create("제999조를 알려줘", Corpus())!.Provisions);
        var doc = SearchEngineTests.Snapshot(text: "제1장 합성\n제71조 (첫 규칙)\n결혼 규정이다.\n제72조 (둘째 규칙)\n결혼 규정이다.");
        Assert.IsNull(DocumentQuestionAnalysis.Create("결혼하면 휴가는?", doc));
    }
    [TestMethod]
    public void QuestionNormalizationDoesNotRewriteDocumentTextOrHashes()
    {
        var doc = Corpus(); var before = JsonSerializer.Serialize(doc);
        CollectionAssert.Contains(DocumentQuestionAnalysis.Terms("부모님이 돌아가시면 어떻게 하나요?"), "사망");
        DocumentQuestionAnalysis.Create("연차 휴가는?", doc);
        Assert.AreEqual(before, JsonSerializer.Serialize(doc));
    }
    [TestMethod]
    public async Task PassageIdsCopyExactSource_AndRejectInventedIdsTamperedOffsetsOrJoinedGaps()
    {
        using var f = new QueryFixture(); var validator = new EvidenceValidator(f.Registry, f.Workflow);
        var source = (await validator.ValidateAsync(f.Search.Rows, AnswerKind.Pdf, f.Scope)).Single();
        var text = "시작 조건\n" + new string('x', 1500) + "\n퇴직급여 지급을 확인한다.";
        var updated = source with { Evidence = new("P01", text, source.Evidence.Source) };
        var context = new RagContextBuilder().Build(AnswerKind.Pdf, [updated], "퇴직급여 지급 기준은?");
        var p = context.Items[0].Passages.Single(p => p.Text.Contains("퇴직급여", StringComparison.Ordinal));
        var json = JsonSerializer.Serialize(new { claims = new[] { new { evidenceId = "P01", passageId = p.Id } } });
        Assert.AreEqual(p.Text, validator.ValidateClaims(json, context).Single().Quote);
        Assert.AreEqual(text.Substring(p.Start, p.Text.Length), p.Text);
        Assert.ThrowsExactly<QueryValidationException>(() => validator.ValidateClaims("{\"claims\":[{\"evidenceId\":\"P01\",\"passageId\":\"S99\"}]}", context));
        var poisoned = context with { Items = [context.Items[0] with { Passages = [p with { Start = 0 }] }] };
        Assert.ThrowsExactly<QueryValidationException>(() => validator.ValidateClaims(json, poisoned));
        var joined = new RagContext(AnswerKind.Pdf, [new(updated, "시작 조건\n퇴직급여 지급을 확인한다.")], true);
        Assert.ThrowsExactly<QueryValidationException>(() => validator.ValidateClaims(QueryFixture.Claims("P01", "시작 조건\n퇴직급여"), joined));
    }
    [TestMethod]
    public async Task PlannedSourceMustStillComeFromSelectedSearchEngine()
    {
        using var f = new QueryFixture(); f.Search.Rows = [];
        var result = await f.Orchestrator().ExecuteAsync(f.Request, f.Scope);
        Assert.IsEmpty(result.Pdf.Claims); Assert.IsEmpty(result.PdfRetrievedSources);
        CollectionAssert.Contains(result.PdfRetrievalDiagnostics.ToArray(), "PlannedArticleNotReturned: no registry-only evidence fallback.");
    }
    [TestMethod]
    public async Task RelevantBodyPrecedesHeading_AndHeadingOnlyIsAllowedOnlyForTitleQuestions()
    {
        using var f = new QueryFixture(); var validator = new EvidenceValidator(f.Registry, f.Workflow);
        var source = (await validator.ValidateAsync(f.Search.Rows, AnswerKind.Pdf, f.Scope)).Single();
        const string heading = "제71조 (합성 규정)";
        var text = heading + "\n일반 조건이다.\n" + new string('x', 1300) + "\n퇴직급여 지급은 별도 확인한다.";
        var updated = source with { Evidence = new("P01", text, source.Evidence.Source) };
        var context = new RagContextBuilder().Build(AnswerKind.Pdf, [updated], "퇴직급여 지급 기준은?");
        StringAssert.Contains(context.Items[0].Passages[0].Text, "퇴직급여");
        Assert.IsTrue(context.Items[0].Passages.All(p => !SourcePassageSelector.IsHeadingOnly(p.Text)));
        var poisoned = context with { Items = [new(updated, text) { Passages = [new("S01", 0, heading)] }] };
        const string selected = "{\"claims\":[{\"evidenceId\":\"P01\",\"passageId\":\"S01\"}]}";
        Assert.AreEqual("HeadingOnlyCitation", Assert.ThrowsExactly<QueryValidationException>(() => validator.ValidateClaims(selected, poisoned)).Code);
        var titleContext = new RagContextBuilder().Build(AnswerKind.Pdf, [updated], "제71조 제목은?");
        Assert.AreEqual(heading, validator.ValidateClaims(selected, titleContext).Single().Quote);
        StringAssert.Contains(new RagContextBuilder().CreatePrompt(new("제71조 제목은?", new()), titleContext), "explicitly asks a heading");
    }
    [TestMethod]
    public async Task InvalidModelKeywordsAreNotExecuted_QuestionLexicalFallbackRemainsAvailable()
    {
        using var f = new QueryFixture("제1장 합성\n제1조 (첫 규칙)\n청록 사건이다.\n제4조 (둘째 규칙)\n청록 사건은 별도다.");
        var normal = new QueryFixture.ModelStub();
        f.Model.Respond = (p,t) => p.StartsWith("Extract", StringComparison.Ordinal) ? Task.FromResult("{\"keywords\":[\"invented\"]}") : normal.GenerateAsync(p,new AppSettings(),t);
        var result = await f.Orchestrator().ExecuteAsync(new("청록", new()), f.Scope);
        Assert.IsFalse(result.PdfSearchTerms.Contains("invented"));
        Assert.IsTrue(result.PdfRetrievalDiagnostics.Any(d => d.StartsWith("InvalidModelSearchTermsIgnored", StringComparison.Ordinal)));
        Assert.IsNotEmpty(result.Pdf.Claims);
    }
    [TestMethod]
    public void QuantityUnitsKeepDifferentThresholdsWithoutRewritingSourceNumbers()
    {
        var text = "제8조 (합성 휴직)\n휴직 일반 안내다.\n" + string.Join("\n", Enumerable.Repeat("휴직 일반 정보만 있다.", 20)) + "\n6개월 미만의 합성 예외를 확인한다.";
        var passages = SourcePassageSelector.Select(text, "3개월 근무하면 휴직이 가능한가요?");
        Assert.IsTrue(passages.Any(p => p.Text.Contains("6개월", StringComparison.Ordinal)));
        Assert.IsTrue(passages.All(p => !p.Text.Contains("3개월", StringComparison.Ordinal)));
        Assert.IsTrue(passages.All(p => text.Substring(p.Start, p.Text.Length) == p.Text));
    }
}
