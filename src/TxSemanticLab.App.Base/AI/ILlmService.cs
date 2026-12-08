using TxSemanticLab.Core.Settings;

namespace TxSemanticLab.App.Base.AI;

public interface ILlmService
{
    Task<string> GenerateAsync(string prompt, AppSettings options, CancellationToken cancellationToken = default);
}
