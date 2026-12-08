using TxSemanticLab.Core.Models;

namespace TxSemanticLab.App.Base.Knowledge;

public interface IRdfQueryService
{
    Task<IReadOnlyList<Evidence>> QueryAsync(RdfQueryRequest request, CancellationToken cancellationToken = default);
}
