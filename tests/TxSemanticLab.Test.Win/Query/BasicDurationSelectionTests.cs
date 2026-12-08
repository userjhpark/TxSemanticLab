using TxSemanticLab.App.Base.Query;

namespace TxSemanticLab.Test.Win.Query;

[TestClass]
public sealed class BasicDurationSelectionTests
{
    [TestMethod]
    public void ExplicitBasicQuestionNarrowsUniqueCompleteDefault_KeepingItsCondition()
    {
        const string text = "제77조 (합성 휴직)\n① 신청 조건은 별도다.\n② 휴직의 기간은 2년 이내다. 다만, 계약 만료일까지 적용한다.\n③ 추가 사유가 있으면 4년으로 연장한다.";
        var rows = SourcePassageSelector.Select(text, "휴직의 기본 기간은 얼마인가요?");
        Assert.HasCount(1, rows);
        StringAssert.Contains(rows[0].Text, "2년 이내");
        StringAssert.Contains(rows[0].Text, "계약 만료일까지");
        Assert.AreEqual(text.Substring(rows[0].Start, rows[0].Text.Length), rows[0].Text);
    }

    [TestMethod]
    public void MultipleConditionalDefaultsAreNotCollapsedIntoOneAnswer()
    {
        const string text = "제78조 (합성 휴직)\n① 가 유형의 기간은 2년 이내다.\n② 나 유형의 기간은 3년 이내다.\n③ 연장은 별도다.";
        var rows = SourcePassageSelector.Select(text, "휴직의 기본 기간은 얼마인가요?");
        Assert.IsTrue(rows.Any(r => r.Text.Contains("가 유형", StringComparison.Ordinal)));
        Assert.IsTrue(rows.Any(r => r.Text.Contains("나 유형", StringComparison.Ordinal)));
    }

    [TestMethod]
    public void ExtensionQuestionsAndOversizedDefaultClausesKeepOtherContext()
    {
        const string text = "제79조 (합성 휴직)\n① 휴직의 기간은 2년 이내다.\n② 사유가 있으면 4년으로 연장한다.";
        var rows = SourcePassageSelector.Select(text, "기본 기간과 연장 기간은?");
        Assert.IsTrue(rows.Any(r => r.Text.Contains("2년", StringComparison.Ordinal)));
        Assert.IsTrue(rows.Any(r => r.Text.Contains("4년", StringComparison.Ordinal)));
        var longText = "제80조 (합성 휴직)\n① 휴직의 기간은 2년 이내다.\n" + new string('가', 260) + "\n다만, 예외는 별도 확인한다.\n② 사유가 있으면 4년으로 연장한다.";
        rows = SourcePassageSelector.Select(longText, "휴직의 기본 기간은 얼마인가요?");
        Assert.IsTrue(rows.Any(r => r.Text.Contains("4년", StringComparison.Ordinal)), "A truncated default must not become a unique complete rule.");
    }
}
