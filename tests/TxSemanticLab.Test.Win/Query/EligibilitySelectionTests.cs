using TxSemanticLab.App.Base.Query;

namespace TxSemanticLab.Test.Win.Query;

[TestClass]
public sealed class EligibilitySelectionTests
{
    private const string Permission = "① 휴직 신청을 허용한다. 다만 계속 근로한 기간이 9개월 미만인 직원은 제외한다.";
    private const string Extension = "② 부모 각각 4개월 이상 사용하면 추가 기간을 연장할 수 있다.";

    [TestMethod]
    public void UniqueCompleteTenureExclusion_PreservesExactCondition_WithoutQuantityMatching()
    {
        var source = "제1조 (합성 휴직)\n" + Permission + "\n" + Extension;
        var rows = SourcePassageSelector.Select(source, "입사 4개월인 직원도 휴직 신청할 수 있나요?");
        Assert.HasCount(1, rows);
        Assert.AreEqual(Permission, rows[0].Text);
        Assert.AreEqual(Permission, source.Substring(rows[0].Start, rows[0].Text.Length));
    }

    [TestMethod]
    public void CompetingOrSplitRules_AndCombinedDurationQuestion_KeepWiderContext()
    {
        var source = "제1조 (합성 휴직)\n" + Permission + "\n" + Extension;
        Assert.IsGreaterThan(1, SourcePassageSelector.Select(source, "입사 4개월 직원의 휴직 신청과 연장 기간은?").Count);
        var competing = source + "\n③ 근무 7개월 이하이면 신청을 허용하지 아니한다.";
        Assert.IsGreaterThan(1, SourcePassageSelector.Select(competing, "입사 4개월 직원도 휴직 신청 가능한가요?").Count);
        var split = "제1조 (합성 휴직)\n① 휴직 신청을 허용한다. 다만 " + new string('가', 270) + " 근로 9개월 미만은 제외한다.\n" + Extension;
        Assert.IsGreaterThan(1, SourcePassageSelector.Select(split, "입사 4개월 직원도 휴직 신청 가능한가요?").Count);
    }
}
