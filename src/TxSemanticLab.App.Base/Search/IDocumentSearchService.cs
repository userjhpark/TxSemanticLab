using TxSemanticLab.Core.Models;

namespace TxSemanticLab.App.Base.Search;

// Empty results mean no lexical match; unavailable or stale indexes raise an explicit error.
public interface IDocumentSearchService
{
    Task<IReadOnlyList<Evidence>> SearchAsync(QueryRequest request, CancellationToken cancellationToken = default);
}
