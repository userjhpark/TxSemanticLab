using System.Text.Json;
using System.Text.Json.Serialization;
using TxSemanticLab.App.Base.AI;
using TxSemanticLab.App.Base.Presentation;
using TxSemanticLab.App.Base.Query;
using TxSemanticLab.Core.Models;
using TxSemanticLab.Core.Settings;

namespace TxSemanticLab.Test.Win.Query;

[TestClass, TestCategory("LocalLlm"), TestCategory("LocalConversationFallback"), DoNotParallelize]
public sealed class LocalConversationFallbackTests
{
    [TestMethod]
    public async Task RealModels_CleanMissThenFollowup_KeepNoEvidenceAndRecordConversationOrigin()
    {
        var models=Environment.GetEnvironmentVariable("TXSEMANTICLAB_MODEL_ROOT");
        var output=Environment.GetEnvironmentVariable("TXSEMANTICLAB_CONVERSATION_OUTPUT");
        if(string.IsNullOrWhiteSpace(models)||string.IsNullOrWhiteSpace(output)) Assert.Inconclusive("Opt-in local conversation verification.");
        var records=new List<QueryExecution>();
        foreach(var model in Enum.GetValues<LlmModel>())
        {
            using var f=new QueryFixture("제1조 (태양계)\n① SYNTHETIC_DOCUMENT_CONTENT_NOT_FOR_GENERAL_PROMPT");
            f.Search.Rows=[];
            await f.Import("SYNTHETIC_PENDING_RULE_NOT_FOR_CHAT",approve:false);
            using var backend=new GenAiLlmBackend(retainGpuModel:true);
            var llm=new LocalLlmService(new LocalModelCatalog(models),backend,new(160,1024));
            var session=new QuerySession(f.Orchestrator(model:llm).ExecuteAsync);
            var device=model==LlmModel.Qwen3?DevicePolicy.GpuPreferred:DevicePolicy.Cpu;
            foreach(var question in new[]{"태양계가 무엇인지 한 문장으로 알려주세요.","그 태양계에 지구도 속하나요?"})
            {
                var turn=await session.SubmitAsync(question,new(model,device),f.Scope);
                Assert.AreEqual(TurnState.Completed,turn.State);
                var result=turn.Execution!;records.Add(result);
                Directory.CreateDirectory(output);
                await File.WriteAllTextAsync(Path.Combine(output,"native-fallback.json"),JsonSerializer.Serialize(records,new JsonSerializerOptions{WriteIndented=true,Converters={new JsonStringEnumConverter()}}));
                Assert.IsTrue(result.Conversation?.ModelGenerated);
                Assert.AreEqual("NoDocumentEvidence",result.Conversation!.Trigger);
                Assert.AreEqual(session.History.Count-1,result.Conversation.ContextTurns);
                Assert.AreEqual(EvidenceStatus.NotFound,result.DocumentIntegrated!.Status);
                Assert.IsEmpty(result.Integrated.Claims);Assert.IsEmpty(result.Integrated.Evidence);Assert.IsEmpty(result.EvidenceBindings);
                StringAssert.Contains(QueryPresenter.IntegratedText(result.Integrated),"LLM/SLM");
                var execution=result.GenerationSteps.Single(s=>s.Purpose=="GeneralConversationFallback").Execution!;
                Assert.AreEqual(model,execution.Model);
                Assert.IsFalse(execution.CpuFallback,execution.FallbackReason);
                Assert.AreEqual(model==LlmModel.Qwen3?LlmExecutionDevice.Cuda:LlmExecutionDevice.Cpu,execution.Device);
                Assert.IsTrue((await f.Workflow.GetStateAsync(QueryFixture.Dataset)).Candidates.All(c=>c.Status==RuleReviewStatus.Pending));
            }
        }
    }
}
