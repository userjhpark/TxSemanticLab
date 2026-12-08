using System.Text.Json;
using System.Text.Json.Serialization;
using TxSemanticLab.App.Base.AI;
using TxSemanticLab.App.Base.Query;
using TxSemanticLab.Core.Models;
using TxSemanticLab.Core.Settings;

namespace TxSemanticLab.Test.Win.Query;

[TestClass, TestCategory("LocalLlm"), TestCategory("LocalSystemClock"), DoNotParallelize]
public sealed class LocalSystemClockTests
{
    [TestMethod]
    public async Task RealModels_UseReceiptClockAndPreserveExplicitReferenceDate()
    {
        var models=Environment.GetEnvironmentVariable("TXSEMANTICLAB_MODEL_ROOT");
        var output=Environment.GetEnvironmentVariable("TXSEMANTICLAB_CLOCK_OUTPUT");
        if(string.IsNullOrWhiteSpace(models)||string.IsNullOrWhiteSpace(output)) Assert.Inconclusive("Opt-in local clock verification.");
        Directory.CreateDirectory(output);
        var rows=new List<object>();
        var failures=new List<string>();
        foreach(var model in Enum.GetValues<LlmModel>())
        {
            using var f=new QueryFixture();
            using var backend=new GenAiLlmBackend(retainGpuModel:true);
            var llm=new LocalLlmService(new LocalModelCatalog(models),backend,new(160,1024));
            var orchestrator=f.Orchestrator(model:llm);
            var options=new AppSettings(model,model==LlmModel.Qwen3?DevicePolicy.GpuPreferred:DevicePolicy.Cpu);
            var direct=await orchestrator.ExecuteAsync(new("현재 시간은?",options),f.Scope);
            Assert.IsEmpty(direct.GenerationSteps);
            Assert.AreEqual(EvidenceStatus.NotFound,direct.DocumentIntegrated!.Status);
            foreach(var explicitDate in new[]{false,true})
            {
                var question=explicitDate
                    ? "2001-02-03을 기준일로 지정합니다. 기준일과 질문 접수 시각의 날짜를 각각 yyyy-MM-dd 형식으로 구분해서 알려주세요. 계산은 하지 마세요."
                    : "질문 접수 시각의 날짜와 시간을 yyyy-MM-dd HH:mm:ss 형식으로 그대로 알려주세요. 시스템에서 제공한 시각만 사용하세요.";
                var request=new QueryRequest(question,options,QueryMode.GeneralKnowledge);
                var result=await orchestrator.ExecuteAsync(request,f.Scope);
                var expected=request.CapturedAt.ToString(explicitDate?"yyyy-MM-dd":"yyyy-MM-dd HH:mm:ss");
                var valid=result.StructuredDate?.Validated==true && result.Integrated.Message.Contains(expected) &&
                    (!explicitDate || result.Integrated.Message.Contains("2001-02-03"));
                rows.Add(new {Model=model,ExplicitDate=explicitDate,ExpectedClock=expected,Passed=valid,Execution=result});
                await File.WriteAllTextAsync(Path.Combine(output,"native-clock.json"),JsonSerializer.Serialize(rows,new JsonSerializerOptions{WriteIndented=true,Converters={new JsonStringEnumConverter()}}));
                if(!valid) failures.Add($"{model}: explicitDate={explicitDate}");
                Assert.IsNull(result.Conversation);
                Assert.AreEqual(EvidenceStatus.NotFound,result.DocumentIntegrated!.Status);
                Assert.HasCount(1,result.GenerationSteps);
                Assert.IsEmpty(result.Integrated.Evidence);
                Assert.IsEmpty(result.Integrated.Claims);
            }
        }
        Assert.IsEmpty(failures,string.Join("; ",failures));
    }
}
