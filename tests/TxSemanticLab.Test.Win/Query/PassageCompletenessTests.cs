using TxSemanticLab.App.Base.Query;

namespace TxSemanticLab.Test.Win.Query;

[TestClass]
public sealed class PassageCompletenessTests
{
    [TestMethod]
    public void WrappedQuantityAndConditionRemainInOneExactPassage()
    {
        const string text = "제71조 (합성 휴가)\n① 일반 안내다.\n② 근속 2년 미만이면 2개\n월 개근 시 3일을 준다.\n③ 별도 기준이다.";
        var passage = SourcePassageSelector.Select(text, "2년 미만 휴가는?")[0];
        StringAssert.Contains(passage.Text, "2개\n월 개근 시 3일");
        Assert.AreEqual(text.Substring(passage.Start, passage.Text.Length), passage.Text);
    }

    [TestMethod]
    public void ListItemRetainsParentLegalEffectAndException()
    {
        const string text = "제72조 (합성 산정)\n① 다음 기간은 출근한 것으로 본다. 다만, 중복 산정하지 않는다.\n1. 사고로 휴업한 기간\n2. 교육 기간\n② 다른 규정이다.";
        var passage = SourcePassageSelector.Select(text, "사고 휴업은 출근으로 인정되나요?")[0];
        StringAssert.Contains(passage.Text, "출근한 것으로 본다");
        StringAssert.Contains(passage.Text, "다만, 중복 산정하지 않는다");
        StringAssert.Contains(passage.Text, "사고로 휴업한 기간");
        Assert.AreEqual(text.Substring(passage.Start, passage.Text.Length), passage.Text);
    }

    [TestMethod]
    public void EligibilityThresholdIsNotReplacedByMatchingExtendedDuration()
    {
        const string text = "제73조 (합성 휴직)\n① 휴직을 허용한다. 다만, 다음은 제외한다.\n1. 계속 근로한 기간이 9개월 미만인 직원\n② 휴직의 기간은 2년 이내로 한다.\n③ 부모가 각각 4개월 사용하는 경우 추가 기간을 허용한다.";
        var eligibility = SourcePassageSelector.Select(text, "입사 4개월 직원도 휴직 신청이 가능한가요?")[0];
        StringAssert.Contains(eligibility.Text, "9개월 미만");
        StringAssert.Contains(eligibility.Text, "제외한다");
        Assert.DoesNotContain("각각 4개월", eligibility.Text);
        var duration = SourcePassageSelector.Select(text, "휴직의 기본 사용 기간은 얼마인가요?")[0];
        StringAssert.Contains(duration.Text, "기간은 2년 이내");
        Assert.DoesNotContain("9개월", duration.Text);
    }

    [TestMethod]
    public void PassageBudgetDoesNotSilentlyCutOffResult_AndSourceIsNeverRepaired()
    {
        const string text = "제74조 (합성 규정)\n① 출근율 81퍼섺트 이상이면 17일이다.\n② 81퍼섺트 미만이면 2일이다.";
        var passages = SourcePassageSelector.Select(text, "81% 이상 휴가는?", 15);
        Assert.IsEmpty(passages);
        passages = SourcePassageSelector.Select(text, "81% 이상 휴가는?");
        Assert.IsTrue(passages.All(p => p.Text.Length <= 240 && text.Substring(p.Start, p.Text.Length) == p.Text));
        Assert.IsFalse(passages.Any(p => p.Text.Contains("퍼센트")));
        StringAssert.Contains(passages[0].Text, "이상이면 17일");
    }
}
