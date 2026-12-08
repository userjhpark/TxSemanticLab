using System.Text.Json;
using TxSemanticLab.App.Base.AI;
using TxSemanticLab.Core.Settings;

namespace TxSemanticLab.Test.Win.Evaluation;

[TestClass,TestCategory("LocalLlm"),TestCategory("LocalFrozenBaseline"),DoNotParallelize]
public sealed class FrozenBaselineModelTests
{
    [TestMethod]
    public async Task FrozenModelCopies_ValidateAllAssetsAndMatchExistingEvaluationIdentity_WithoutInference()
    {
        var root=Environment.GetEnvironmentVariable("TXSEMANTICLAB_FROZEN_BASELINE");
        if(string.IsNullOrWhiteSpace(root))Assert.Inconclusive("Opt-in independent frozen model verification, no inference.");
        var catalog=new LocalModelCatalog(Path.Combine(root,"Models"));
        using var report=JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(root,"EvaluationRun","Data","Results","results.json")));
        foreach(var model in Enum.GetValues<LlmModel>())
        {
            var descriptor=await catalog.ResolveAsync(model);
            var identities=report.RootElement.GetProperty("Observations").EnumerateArray().SelectMany(o=>o.GetProperty("Execution").GetProperty("GenerationSteps").EnumerateArray()).Select(s=>s.GetProperty("Execution")).Where(e=>e.ValueKind!=JsonValueKind.Null&&e.GetProperty("Model").GetString()==model.ToString()).ToArray();
            Assert.IsNotEmpty(identities);
            Assert.IsTrue(identities.All(e=>e.GetProperty("Repository").GetString()==descriptor.Repository&&e.GetProperty("Revision").GetString()==descriptor.Revision&&e.GetProperty("ConfigurationHash").GetString()==descriptor.ConfigurationHash));
        }
    }
}
