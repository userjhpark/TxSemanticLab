using TxSemanticLab.App.Base.Composition;
using TxSemanticLab.App.Base.Evaluation;
using TxSemanticLab.Core.Models;
using TxSemanticLab.Core.Settings;

namespace TxSemanticLab.App.Win;

internal static class EvaluationCommand
{
    // Uses only an explicitly selected prepared local workspace; never registers or approves private facts.
    internal static int Run(string[] args)
    {
        try { return RunAsync(args).GetAwaiter().GetResult(); }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        { Console.Error.WriteLine("Evaluation failed: " + ex.GetType().Name + ". Check the local workspace and checkpoint."); return 1; }
    }
    private static async Task<int> RunAsync(string[] args)
    {
        string Required(string name)
        {
            var index = Array.IndexOf(args, name);
            if (index < 0 || index + 1 == args.Length || args[index + 1].StartsWith("--", StringComparison.Ordinal))
                throw new ArgumentException("Missing evaluation argument: " + name);
            return args[index + 1];
        }
        var workspace = Path.GetFullPath(Required("--workspace"));
        if (workspace.StartsWith(@"\\", StringComparison.Ordinal)) throw new ArgumentException("Use a local workspace.");
        var modelRoot = args.Contains("--model-root", StringComparer.Ordinal) ? Required("--model-root") : Path.Combine(workspace, "Models");
        var indexRoot = args.Contains("--index-root", StringComparer.Ordinal) ? Required("--index-root") : Path.Combine(workspace, "Data", "Index", "PdfSearch");
        var services = ApplicationServices.CreateDefault(Path.Combine(workspace, "Config", "settings.json"), Path.Combine(workspace, "Data", "Documents"),
            indexRoot, Path.Combine(workspace, "Data", "RDF"), modelRoot);
        var configs = new List<EvaluationConfiguration>();
        foreach (var model in Enum.GetValues<LlmModel>())
        foreach (var engine in Enum.GetValues<SearchEngine>())
            configs.Add(new($"{model}-Cpu-{engine}", new(model, DevicePolicy.Cpu, engine)));
        if (args.Contains("--include-gpu", StringComparer.Ordinal))
            configs.Add(new("Qwen3-GpuPreferred-SQLite", new(LlmModel.Qwen3, DevicePolicy.GpuPreferred, SearchEngine.SQLite)));
        var repeat = args.Contains("--repetitions", StringComparer.Ordinal) ? int.Parse(Required("--repetitions"), System.Globalization.CultureInfo.InvariantCulture) : 1;
        var runner = new LocalEvaluationRunner(services.Queries!, services.DocumentSearch!, services.Explorer!, services.Documents!, services.SearchIndexes!, services.RdfWorkflow!);
        await runner.RunAsync(Required("--suite"), Required("--output"), new QueryScope(Required("--dataset-id"), Required("--document-id")), configs.ToArray(), repeat);
        return 0;
    }
}
