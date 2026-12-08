using TxSemanticLab.App.Base.Composition;
using TxSemanticLab.App.Base.Storage;
using TxSemanticLab.App.Base.Presentation;

namespace TxSemanticLab.App.Win;

static class Program
{
    /// <summary>
    ///  The main entry point for the application.
    /// </summary>
    [STAThread]
    static void Main(string[] args)
    {
        var cudaSearch = CudaLibrarySearch.Register();
        if (args is ["--check-cuda-libraries"])
        {
            cudaSearch.WriteDiagnostic();
            return;
        }
        if (args.Length == 3 && args[0] == GpuInferenceWorker.Command)
        {
            Environment.ExitCode = GpuInferenceWorker.Run(args[1], args[2]);
            return;
        }
        if (args.Length > 0 && args[0] == "--verify-gpu-switch")
        {
            Environment.ExitCode = GpuSwitchVerification.Run(args);
            return;
        }
        if (args.Length == 3 && args[0] == "--summarize-evaluation")
        {
            try { App.Base.Evaluation.EvaluationReportStore.RefreshSummaryAsync(args[1], args[2]).GetAwaiter().GetResult(); }
            catch (Exception ex) when (ex is not OutOfMemoryException) { Environment.ExitCode = 1; }
            return;
        }
        if (args.Length > 0 && args[0] == "--evaluate")
        { Environment.ExitCode = EvaluationCommand.Run(args); return; }
        // To customize application configuration such as set high DPI settings or default font,
        // see https://aka.ms/applicationconfiguration.
        ApplicationConfiguration.Initialize();
        if (args.Length > 0 && args[0] == "--verify-explorer")
        { Environment.ExitCode = ExplorerVerification.Run(args); return; }
        if (args.Length > 0 && args[0] == "--verify-ui")
        {
            Environment.ExitCode = UiVerification.Run(args);
            return;
        }
        try
        {
            string? Option(string name)
            {
                var index = Array.IndexOf(args, name);
                if (index < 0) return null;
                if (index + 1 == args.Length || args[index + 1].StartsWith("--", StringComparison.Ordinal))
                    throw new InvalidOperationException(name + " 값을 입력하세요.");
                return args[index + 1];
            }
            var workspace = Option("--workspace");
            if (workspace is not null)
            {
                workspace = Path.GetFullPath(workspace);
                if (workspace.StartsWith(@"\\", StringComparison.Ordinal)) throw new InvalidOperationException("로컬 자료 폴더를 선택하세요.");
            }
            using var inferenceBackend = new ProcessLlmBackend();
            using var services = workspace is null ? ApplicationServices.CreateDefault(approvedReadGroupPath:Option("--approved-read-group"), inferenceBackend: inferenceBackend, retainVerifiedModels: true) : ApplicationServices.CreateDefault(
                Path.Combine(workspace, "Config", "settings.json"), Path.Combine(workspace, "Data", "Documents"),
                Path.Combine(workspace, "Data", "Index", "PdfSearch"), Path.Combine(workspace, "Data", "RDF"), Path.Combine(workspace, "Models"), Option("--approved-read-group"), inferenceBackend, retainVerifiedModels: true);
            // Read only at startup; a missing file uses defaults without creating any file.
            var initial = services.Startup.LoadOptionsAsync().GetAwaiter().GetResult();
            var session = new QuerySession(services.Queries!.ExecuteAsync);
            Application.Run(new Forms.MainForm(session, services.SettingsStore, initial, Option("--document-id") ?? "",
                Option("--dataset-id") ?? "", Option("--approved-read-group") is not null ? "승인 RDF 함께 조회" : workspace is null ? "기본 로컬 자료" : new DirectoryInfo(workspace).Name, services.Explorer));
        }
        catch (Exception ex) when (ex is SettingsStorageException or InvalidOperationException)
        {
            MessageBox.Show(ex.Message, "TxSemanticLab 설정 오류", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }
    }    
}
