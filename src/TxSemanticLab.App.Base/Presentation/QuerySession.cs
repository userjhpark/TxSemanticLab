using System.Diagnostics;
using TxSemanticLab.App.Base.Query;
using TxSemanticLab.Core.Models;
using TxSemanticLab.Core.Settings;

namespace TxSemanticLab.App.Base.Presentation;

public enum TurnState { Completed, Canceled, Failed }
public sealed record QueryTurn(Guid Id, QueryRequest Request, QueryScope Scope, DateTimeOffset SubmittedAt,
    TimeSpan Elapsed, TurnState State, QueryExecution? Execution, string? ErrorCode);

// UI-independent session state. Each question owns its submitted options, scope and measured duration.
public sealed class QuerySession
{
    private readonly Func<QueryRequest, QueryScope, CancellationToken, Task<QueryExecution>> execute;
    private readonly List<QueryTurn> history = [];
    private int busy;
    public QuerySession(Func<QueryRequest, QueryScope, CancellationToken, Task<QueryExecution>> execute) =>
        this.execute = execute ?? throw new ArgumentNullException(nameof(execute));
    public bool IsBusy => Volatile.Read(ref busy) != 0;
    public IReadOnlyList<QueryTurn> History { get { lock (history) return history.ToList().AsReadOnly(); } }

    private IReadOnlyList<ConversationTurn> ConversationContext(QueryScope scope, AppSettings options)
    {
        var turns = new List<ConversationTurn>();
        foreach (var turn in History.Reverse())
        {
            if (turns.Count == 2) break;
            var conversation = turn.Execution?.Conversation;
            // Only consecutive successful general conversations in this scope/model are carried.
            // A grounded answer, failure, refusal, cancellation or scope/model change is a barrier.
            if (turn.State != TurnState.Completed || conversation is not { ModelGenerated: true, CompanySourceRequired: false } ||
                turn.Execution!.Integrated.Status != EvidenceStatus.Partial || turn.Scope.DocumentId != scope.DocumentId ||
                turn.Scope.DatasetId != scope.DatasetId || turn.Request.Options.Model != options.Model) break;
            string Bound(string value, int length)
            {
                var end = Math.Min(length, value.Length);
                if (end > 0 && char.IsHighSurrogate(value[end - 1])) end--;
                return value[..end];
            }
            turns.Add(new(Bound(turn.Request.Question, 400), Bound(conversation.Text, 600)));
        }
        turns.Reverse();
        return turns.AsReadOnly();
    }

    public async Task<QueryTurn> SubmitAsync(string question, AppSettings nextOptions, QueryScope scope, CancellationToken token = default, QueryMode mode = QueryMode.Documents, AnnualLeaveInput? annualLeave = null)
    {
        ArgumentNullException.ThrowIfNull(nextOptions); ArgumentNullException.ThrowIfNull(scope);
        var request = new QueryRequest(question, new AppSettings(nextOptions.Model, nextOptions.Device, nextOptions.Search), mode, ConversationContext(scope, nextOptions), annualLeave: annualLeave);
        if (Interlocked.CompareExchange(ref busy, 1, 0) != 0) throw new InvalidOperationException("이미 처리 중인 질문이 있습니다.");
        var watch = Stopwatch.StartNew();
        var at = DateTimeOffset.UtcNow;
        QueryTurn turn;
        try
        {
            token.ThrowIfCancellationRequested();
            var result = await execute(request, scope, token).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            if (!ReferenceEquals(result.Request, request) || result.Scope.DatasetId != scope.DatasetId || result.Scope.DocumentId != scope.DocumentId)
                throw new QueryValidationException("TurnIdentityMismatch");
            turn = new(Guid.NewGuid(), request, scope, at, watch.Elapsed, TurnState.Completed, result, null);
        }
        catch (OperationCanceledException) { turn = new(Guid.NewGuid(), request, scope, at, watch.Elapsed, TurnState.Canceled, null, "Canceled"); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        { turn = new(Guid.NewGuid(), request, scope, at, watch.Elapsed, TurnState.Failed, null, ex is QueryValidationException q ? q.Code : "QueryFailed"); }
        finally { Volatile.Write(ref busy, 0); }
        lock (history) history.Add(turn);
        return turn;
    }
}
