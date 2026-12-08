using System.Security.Cryptography;
using TxSemanticLab.App.Base.Documents;

namespace TxSemanticLab.Test.Win;

internal static class VerificationBinaryCheck
{
    internal static void AssertCurrentBackend(string executable)
    {
        var actual = Path.Combine(Path.GetDirectoryName(executable)!, "TxSemanticLab.App.Base.dll");
        var expected = typeof(PdfPigTextExtractor).Assembly.Location;
        Assert.IsTrue(File.Exists(actual), "Build the entire solution before UI verification.");
        Assert.AreEqual(Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(expected))),
            Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(actual))),
            "UI verification would use a stale backend. Build the entire solution in the same configuration.");
    }
}
