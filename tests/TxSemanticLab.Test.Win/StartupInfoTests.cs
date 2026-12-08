using TxSemanticLab.App.Base;
using TxSemanticLab.Core;

namespace TxSemanticLab.Test.Win;

[TestClass]
public sealed class StartupInfoTests
{
    [TestMethod]
    public void StartupScreen_UsesCoreIdentity_AndDisclosesUnimplementedFeatures()
    {
        Assert.AreEqual("TxSemanticLab", ApplicationIdentity.Name);
        Assert.AreEqual(ApplicationIdentity.Name, StartupInfo.Title);
        StringAssert.Contains(StartupInfo.Message, "12단계");
        StringAssert.Contains(StartupInfo.Message, "사내 RDF 승인은 미완료입니다.");
    }
}
