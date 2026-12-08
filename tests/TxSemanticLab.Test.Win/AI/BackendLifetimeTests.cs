using TxSemanticLab.App.Base.AI;
using TxSemanticLab.Core.Settings;

namespace TxSemanticLab.Test.Win.AI;

[TestClass]
public sealed class BackendLifetimeTests
{
    [TestMethod, DataRow(LlmExecutionDevice.Cpu), DataRow(LlmExecutionDevice.Cuda)]
    public void DisposedBackend_RejectsNewWork_WithoutNativeInitialization(LlmExecutionDevice device)
    {
        var backend = new GenAiLlmBackend(retainGpuModel: true, retainCpuModel: true);
        backend.Dispose(); backend.Dispose();
        var model = new LocalModelDescriptor(LlmModel.Qwen3,"synthetic","synthetic","synthetic","qwen3",4096,"synthetic",1);
        Assert.ThrowsExactly<ObjectDisposedException>(() => backend.Generate(model,"synthetic",device,new(),default));
    }
}
