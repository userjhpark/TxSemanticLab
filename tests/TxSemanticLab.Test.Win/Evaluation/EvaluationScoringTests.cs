using TxSemanticLab.App.Base.Evaluation;
using TxSemanticLab.Core.Models;

namespace TxSemanticLab.Test.Win.Evaluation;

[TestClass]
public sealed class EvaluationScoringTests
{
    private static EvaluationCase Case(ExpectedReviewStatus status = ExpectedReviewStatus.PendingHumanReview, bool answerable = true) =>
        new("Q01", "Synthetic question", "leave", [1], answerable, status, status == ExpectedReviewStatus.Confirmed ? "human-test-reviewer" : "",
            "Synthetic reviewed reference", [new(["5 days", "five days"])], "Eligible staff receive 5 days.", [1]);
    private static QueryAnswer Answer(EvidenceStatus status = EvidenceStatus.Partial, string id = "P01", string quote = "5 days") =>
        new(AnswerKind.Pdf, status, "", [new(id, quote)], [new("P01", "Eligible staff receive 5 days.", new("doc", "rev", "main/article/1", "synthetic.pdf", 1, 1))], []);
    private static HashSet<string> Valid => ["P01"];

    [TestMethod]
    public void PendingReferenceNeverBecomesConfirmedAccuracy_OrPerfectEmptyMetric()
    {
        var result = EvaluationScoring.Measure(Case(), Answer(), Valid);
        Assert.IsNull(result.ExpectedFactMatch); Assert.IsNull(result.ExpectedAnswerabilityMatch);
        Assert.AreEqual(1d, result.CitationIntegrity.Value); Assert.IsNull(new Fraction(0, 0).Value);
        Assert.IsNull(EvaluationScoring.Measure(Case(ExpectedReviewStatus.Confirmed) with { AccuracyEligible = false }, Answer(), Valid).ExpectedFactMatch);
    }
    [TestMethod]
    public void ConfirmedFactAlternativesAreMatchedOnlyInValidatedQuotes()
    {
        Assert.IsTrue(EvaluationScoring.Measure(Case(ExpectedReviewStatus.Confirmed), Answer(), Valid).ExpectedFactMatch);
        Assert.IsFalse(EvaluationScoring.Measure(Case(ExpectedReviewStatus.Confirmed), Answer(), new HashSet<string>()).ExpectedFactMatch);
        Assert.IsFalse(EvaluationScoring.Measure(Case(ExpectedReviewStatus.Confirmed) with { PhysicalPages = [2] }, Answer(), Valid).ExpectedFactMatch);
        Assert.IsFalse(EvaluationScoring.Measure(Case(ExpectedReviewStatus.Confirmed) with { RelevantArticles = [2] }, Answer(), Valid).ExpectedFactMatch);
    }
    [TestMethod]
    public void NumericSubstringCannotMakeFifteenDaysPassFiveDayExpectation()
    {
        var e = new Evidence("P01", "15 days", new("doc", "rev", "main/article/1", "synthetic.pdf", 1, 1));
        var answer = new QueryAnswer(AnswerKind.Pdf, EvidenceStatus.Partial, "", [new("P01", "15 days")], [e], []);
        Assert.AreEqual(1d, EvaluationScoring.Measure(Case(), answer, Valid).CitationIntegrity.Value);
        Assert.IsFalse(EvaluationScoring.Measure(Case(ExpectedReviewStatus.Confirmed), answer, Valid).ExpectedFactMatch);
    }
    [TestMethod]
    [DataRow("P99", "5 days")]
    [DataRow("P01", "99 days")]
    public void InventedCitationOrQuoteIsNotFaithfulOrCorrect(string id, string quote)
    {
        var score = EvaluationScoring.Measure(Case(ExpectedReviewStatus.Confirmed), Answer(id: id, quote: quote), Valid);
        Assert.AreEqual(0d, score.CitationIntegrity.Value); Assert.AreEqual(0d, score.QuoteIntegrity.Value); Assert.IsFalse(score.ExpectedFactMatch);
    }
    [TestMethod]
    [DataRow(EvidenceStatus.Error)]
    [DataRow(EvidenceStatus.Conflict)]
    public void ErrorOrConflictIsNotCorrectAbstention(EvidenceStatus status)
    {
        var empty = new QueryAnswer(AnswerKind.Pdf, status, "", [], [], []);
        Assert.IsFalse(EvaluationScoring.Measure(Case(ExpectedReviewStatus.Confirmed, false), empty, Valid).ExpectedFactMatch);
        Assert.IsNull(EvaluationScoring.Measure(Case(), empty, Valid).CitationIntegrity.Value);
    }
    [TestMethod]
    public void ConfirmedAbsenceRequiresExplicitNotFoundAndNoClaim()
    {
        var empty = new QueryAnswer(AnswerKind.Pdf, EvidenceStatus.NotFound, "", [], [], []);
        Assert.IsTrue(EvaluationScoring.Measure(Case(ExpectedReviewStatus.Confirmed, false), empty, Valid).ExpectedFactMatch);
        Assert.IsFalse(EvaluationScoring.Measure(Case(ExpectedReviewStatus.Confirmed, false), Answer(), Valid).ExpectedFactMatch);
    }
    [TestMethod]
    public void DuplicateEvidenceIdAndCrossPathEvidenceFailCitationIntegrity()
    {
        var a = Answer();
        var duplicate = new QueryAnswer(a.Kind, a.Status, "", a.Claims, [a.Evidence[0], a.Evidence[0]], []);
        Assert.AreEqual(0d, EvaluationScoring.Measure(Case(), duplicate, Valid).CitationIntegrity.Value);
        var rdf = new QueryAnswer(AnswerKind.Rdf, a.Status, "", a.Claims, a.Evidence, []);
        Assert.AreEqual(0d, EvaluationScoring.Measure(Case(), rdf, Valid).CitationIntegrity.Value);
    }
    [TestMethod]
    public void SupplementWithSameArticleNumberIsNotRelevantMainArticle()
    {
        var a = Answer(); var e = new Evidence("P01", a.Evidence[0].Content, new("doc", "rev", "doc/supplement/1/article/1", "synthetic.pdf", 1, 1));
        Assert.IsFalse(EvaluationScoring.Measure(Case(), new(a.Kind, a.Status, "", a.Claims, [e], []), Valid).RelevantArticleCited);
    }
    [TestMethod]
    public void AnswerErrorIsIncludedInErrorCountsAndNotFoundDoesNotGivePerfectCitations()
    {
        var empty = new QueryAnswer(AnswerKind.Pdf, EvidenceStatus.Error, "", [], [], []);
        var row = new EvaluationObservation("Q01", "test", 1, DateTimeOffset.UtcNow, 10, 0, null, [],
            [EvaluationScoring.Measure(Case(ExpectedReviewStatus.Confirmed), empty, Valid)], null, null);
        var result = EvaluationScoring.Summarize([row]).Single(s => s.Kind == AnswerKind.Pdf);
        Assert.AreEqual(1, result.Errors); Assert.AreEqual(0d, result.ConfirmedFactAccuracy.Value); Assert.IsNull(result.CitationIntegrity.Value);
    }
    [TestMethod]
    public void SuiteRejectsDuplicateQuestions_OrUnreviewedConfirmedFacts()
    {
        var cases = Enumerable.Range(1, 15).Select(i => Case() with { Id = $"Q{i:00}" }).ToArray();
        var suite = new EvaluationSuite(1, new string('a', 64), "Synthetic", "Independent fixture", cases);
        EvaluationScoring.Validate(suite);
        cases[14] = cases[0]; Assert.ThrowsExactly<ArgumentException>(() => EvaluationScoring.Validate(suite));
        cases[14] = Case(ExpectedReviewStatus.Confirmed) with { Id = "Q15", Reviewer = "" };
        Assert.ThrowsExactly<ArgumentException>(() => EvaluationScoring.Validate(suite));
    }
    [TestMethod]
    public void SummaryKeepsPendingOutOfDenominatorAndReportsCountsAndNearestRankLatency()
    {
        var observations = new[] { 10d, 20d, 30d, 40d }.Select((time, i) =>
            new EvaluationObservation($"Q{i+1:00}", "synthetic", 1, DateTimeOffset.UtcNow, time, 1, 1, [],
                [EvaluationScoring.Measure(Case(i == 0 ? ExpectedReviewStatus.Confirmed : ExpectedReviewStatus.PendingHumanReview), Answer(), Valid)], null, null));
        var result = EvaluationScoring.Summarize(observations).Single(s => s.Kind == AnswerKind.Pdf);
        Assert.AreEqual(1, result.ConfirmedFactAccuracy.Denominator); Assert.AreEqual(1d, result.ConfirmedFactAccuracy.Value);
        Assert.AreEqual(4, result.CitationIntegrity.Denominator); Assert.AreEqual(25d, result.MedianMilliseconds); Assert.AreEqual(40d, result.P95Milliseconds);
    }
}
