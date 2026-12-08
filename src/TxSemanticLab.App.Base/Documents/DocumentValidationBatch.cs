using System.Text.Json;
using TxSemanticLab.Core.Models;

namespace TxSemanticLab.App.Base.Documents;

// One approval or evidence validation operation only. Never shared across operations or requests.
// All Rule checks still run; the original registry performs full integrity checks at both boundaries.
internal sealed class DocumentValidationBatch(IDocumentRegistry source) : IDocumentRegistry
{
    private readonly Dictionary<string, Task<DocumentSnapshot?>> loaded = new(StringComparer.Ordinal);

    public Task<DocumentSnapshot?> LoadCurrentAsync(string documentId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!loaded.TryGetValue(documentId, out var task))
            loaded.Add(documentId, task = source.LoadCurrentAsync(documentId, cancellationToken));
        return task;
    }

    internal void VerifyUnchanged(CancellationToken token) => VerifyUnchangedAsync(token).GetAwaiter().GetResult();

    internal async Task VerifyUnchangedAsync(CancellationToken token)
    {
        using var performance = Query.QueryPerformanceTrace.Start("Document.ValidationBoundary");
        foreach (var pair in loaded)
        {
            token.ThrowIfCancellationRequested();
            // Failed reads were already handled by per-Rule source invalidation. Do not mask that path.
            if (!pair.Value.IsCompletedSuccessfully) continue;
            var original = await pair.Value.ConfigureAwait(false);
            var current = await source.LoadCurrentAsync(pair.Key, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (Digest(original) != Digest(current))
                throw new DocumentImportException("SourceChangedDuringValidation", "원문이 검증 중 변경되어 승인 상태 사용을 중단했습니다.");
        }
    }

    private static string Digest(DocumentSnapshot? snapshot) => DocumentHash.Bytes(JsonSerializer.SerializeToUtf8Bytes(snapshot));
    public Task<DocumentRegistrationResult> RegisterAsync(DocumentRegistrationRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException("Read-only validation batch.");
    public Task<IReadOnlyList<DocumentSnapshot>> ListVersionsAsync(string documentId, CancellationToken cancellationToken = default) => throw new NotSupportedException("Read-only validation batch.");
}
