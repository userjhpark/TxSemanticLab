using System.Diagnostics;

namespace TxSemanticLab.App.Base.Query;

// Opt-in local timing only. No prompts, document contents or source identifiers are emitted.
internal static class QueryPerformanceTrace
{
    private static readonly ActivitySource Source = new("TxSemanticLab.QueryPerformance");
    internal static Activity? Start(string stage) => Source.StartActivity(stage, ActivityKind.Internal);
}
