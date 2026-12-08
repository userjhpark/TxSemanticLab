using System.Text.Json;
using TxSemanticLab.App.Base.Query;
using TxSemanticLab.Core.Models;

namespace TxSemanticLab.Test.Win.Query;

[TestClass]
public sealed class PassageSelectionContractTests
{
    [TestMethod]
    [DataRow("근속 4개월 직원이 휴직을 신청할 수 있나요?", PassageSelectionFocus.Eligibility)]
    [DataRow("입사 9개월이면 휴직이 가능한가요?", PassageSelectionFocus.Eligibility)]
    [DataRow("대상 자녀의 나이와 학년은?", PassageSelectionFocus.AgeOrSchoolEligibility)]
    [DataRow("휴직의 기본 기간은 얼마인가요?", PassageSelectionFocus.BasicDuration)]
    [DataRow("휴직 중 해고가 가능한가요?", PassageSelectionFocus.General)]
    [DataRow("최대 휴직 기간은?", PassageSelectionFocus.General)]
    public void FocusUsesQuestionIntentWithoutAnswerNumbers(string question, PassageSelectionFocus expected) =>
        Assert.AreEqual(expected, SourcePassageSelector.Focus(question));

    [TestMethod]
    public async Task PromptPairsExactIdsWithEachSourcePassage_AndValidatorStillRejectsRoleSwap()
    {
        using var f = new QueryFixture();
        var validator = new EvidenceValidator(f.Registry, f.Workflow);
        var verified = (await validator.ValidateAsync(f.Search.Rows, AnswerKind.Pdf, f.Scope)).Single();
        const string text = "제71조 (합성 휴직)\n① 신청을 허용한다. 다만, 다음은 제외한다.\n1. 계속 근로 기간이 9개월 미만인 직원\n② 기간은 2년 이내다.\n③ 휴직 중 해고하지 않는다.";
        verified = verified with { Evidence = new("P01", text, verified.Evidence.Source) };
        var request = new QueryRequest("근속 4개월 직원이 휴직을 신청할 수 있나요?", new());
        var builder = new RagContextBuilder();
        var context = builder.Build(AnswerKind.Pdf, [verified], request.Question);
        var prompt = builder.CreatePrompt(request, context);
        using var data = JsonDocument.Parse(prompt[(prompt.IndexOf('\n') + 1)..]);
        Assert.AreEqual("Eligibility", data.RootElement.GetProperty("questionFocus").GetString());
        StringAssert.Contains(prompt, "not protection against dismissal");
        foreach (var p in data.RootElement.GetProperty("evidence")[0].GetProperty("passages").EnumerateArray())
        {
            var pair = data.RootElement.GetProperty("allowedClaims").EnumerateArray().Single(a => a.GetProperty("passageId").GetString() == p.GetProperty("passageId").GetString());
            Assert.AreEqual("P01", pair.GetProperty("evidenceId").GetString());
            Assert.HasCount(2, pair.EnumerateObject().ToArray());
            var original = context.Items[0].Passages.Single(s => s.Id == p.GetProperty("passageId").GetString());
            Assert.AreEqual(text.Substring(original.Start, original.Text.Length), p.GetProperty("text").GetString());
        }
        const string valid = "{\"claims\":[{\"evidenceId\":\"P01\",\"passageId\":\"S01\"}]}";
        Assert.HasCount(1, validator.ValidateClaims(valid, context));
        foreach (var invalid in new[] { valid.Replace("P01", "S01"), valid.Replace("S01", "S99"), valid.Replace("P01", "R01") })
            Assert.ThrowsExactly<QueryValidationException>(() => validator.ValidateClaims(invalid, context));
    }
}
