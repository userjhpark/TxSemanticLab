using System.Text.Json;
using System.Text.Json.Serialization;
using TxSemanticLab.App.Base.AI;
using TxSemanticLab.App.Base.Knowledge;
using TxSemanticLab.App.Base.Query;
using TxSemanticLab.Core.Models;
using TxSemanticLab.Core.Settings;

namespace TxSemanticLab.Test.Win.Query;

[TestClass, TestCategory("LocalLlm"), TestCategory("LocalGeneralKnowledge"), DoNotParallelize]
public sealed class LocalGeneralKnowledgeTests
{
    [TestMethod]
    public async Task LocalModels_AnswerBasicKnowledge_WithoutReadingPrivateSourcesOrAddingCitations()
    {
        var models=Environment.GetEnvironmentVariable("TXSEMANTICLAB_MODEL_ROOT");
        var output=Environment.GetEnvironmentVariable("TXSEMANTICLAB_GENERAL_OUTPUT");
        if(string.IsNullOrWhiteSpace(models)||string.IsNullOrWhiteSpace(output)) Assert.Inconclusive("Opt-in local general-knowledge inference.");
        var source=new GeneralKnowledgeTests.NoSources();
        using var backend=new GenAiLlmBackend(retainGpuModel:true);
        var llm=new LocalLlmService(new LocalModelCatalog(models),backend,new(160,1024));
        var workflow=new RdfApprovalWorkflow(Path.Combine(output,"unused-workflow"),source);
        var query=new QueryOrchestrator(source,source,llm,source,workflow);
        var results=new List<QueryExecution>();
        foreach(var model in Enum.GetValues<LlmModel>())
        {
            var device=model==LlmModel.Qwen3?DevicePolicy.GpuPreferred:DevicePolicy.Cpu;
            var result=await query.ExecuteAsync(new("RDF가 무엇인지 핵심을 한 문장으로 알려주세요.",new AppSettings(model,device),QueryMode.GeneralKnowledge),new("general","general"));
            results.Add(result);
            Directory.CreateDirectory(output);
            await File.WriteAllTextAsync(Path.Combine(output,"native-general.json"),JsonSerializer.Serialize(results,new JsonSerializerOptions{WriteIndented=true,Converters={new JsonStringEnumConverter()}}));
            Assert.AreEqual(EvidenceStatus.Partial,result.Integrated.Status);
            Assert.IsEmpty(result.Integrated.Claims);Assert.IsEmpty(result.Integrated.Evidence);
            Assert.AreEqual(model,result.GenerationSteps.Single().Execution!.Model);
            if(model==LlmModel.Qwen3) Assert.AreEqual(LlmExecutionDevice.Cuda,result.GenerationSteps.Single().Execution!.Device);
            Assert.IsFalse(result.GenerationSteps.Single().Execution!.CpuFallback);
        }
        Assert.AreEqual(0,source.Calls);
        Assert.IsFalse(Directory.Exists(Path.Combine(output,"unused-workflow")));
    }
}
