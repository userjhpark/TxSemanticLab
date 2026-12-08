using System.Diagnostics;
using System.Drawing.Imaging;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using TxSemanticLab.App.Base.AI;
using TxSemanticLab.App.Base.Composition;
using TxSemanticLab.App.Base.Evaluation;
using TxSemanticLab.App.Base.Presentation;
using TxSemanticLab.App.Win.Forms;
using TxSemanticLab.Core.Models;
using TxSemanticLab.Core.Settings;

namespace TxSemanticLab.App.Win;

internal static class GpuSwitchWindowVerification
{
    internal static void Run(ApplicationServices app, QueryScope scope, EvaluationSuite suite, string output,
        List<GpuWorkerEvent> workers, bool fallbackOnly, bool phiFirst, bool phiAfterQwen, bool q14Details)
    {
        ApplicationConfiguration.Initialize();
        var queries = app.Queries!;
        var session = new QuerySession(queries.ExecuteAsync);
        string? copied = null;
        AppSettings Options(LlmModel model) => new(model, DevicePolicy.GpuPreferred, SearchEngine.SQLite);
        using var form = new MainForm(session, app.SettingsStore, new AppSettings(), scope.DocumentId, scope.DatasetId,
            "GPU 전환 검증 · 로컬 자료", app.Explorer, copyText: value => copied = value);
        var cases = q14Details ? new[]
        {
            (LlmModel.Qwen3, "Q14", false), (LlmModel.Phi4Mini, "Q14", false), (LlmModel.Phi4Mini, "Q01", false)
        } : phiFirst ? new[] { (LlmModel.Phi4Mini, "Q01", false) } : phiAfterQwen
            ? new[] { (LlmModel.Qwen3, "Q01", false), (LlmModel.Phi4Mini, "Q01", false) }
            : fallbackOnly ? new[]
        {
            (LlmModel.Qwen3, "Q01", false), (LlmModel.Phi4Mini, "Q09", true),
            (LlmModel.Phi4Mini, "Q09", false)
        } : new[]
        {
            (LlmModel.Qwen3, "Q01", false), (LlmModel.Phi4Mini, "Q09", false),
            (LlmModel.Qwen3, "Q01", false), (LlmModel.Phi4Mini, "Q09", false),
            (LlmModel.Qwen3, "Q01", false), (LlmModel.Phi4Mini, "Q09", true),
            (LlmModel.Qwen3, "Q01", false)
        };
        var json = new JsonSerializerOptions { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };
        var rows = new List<object>();
        var reviewAudits = new List<object>();
        var previousTurns = new List<(QueryTurn Turn, string[] Cards, string[] Details, string Summary)>();
        var cudaVisibility = Environment.GetEnvironmentVariable("CUDA_VISIBLE_DEVICES");
        string? failure = null;
        var passed = false;
        var window = 0L;
        using var host = Process.GetCurrentProcess();
        var launch = new DateTimeOffset(host.StartTime).ToUniversalTime();
        var shown = DateTimeOffset.MinValue;
        form.Shown += async (_, _) =>
        {
            try
            {
                shown = DateTimeOffset.UtcNow;
                window = form.Handle.ToInt64();
                var approval = await queries.ApprovedReadScope.FingerprintAsync(scope);
                foreach (var (model, id, injectFailure) in cases)
                {
                    var priorWorkers = workers.Count;
                    var question = suite.Cases.Single(c => c.Id == id).Question;
                    var selectedAt = DateTimeOffset.UtcNow;
                    form.SelectOptionsForVerification(Options(model));
                    await form.WaitForSettingsAsync();
                    var saved = await app.SettingsStore.LoadAsync();
                    Require(saved.Model == model && saved.Device == DevicePolicy.GpuPreferred, "GPU policy/model selector");
                    // Only this diagnostic's child processes inherit the injected CUDA visibility failure.
                    Environment.SetEnvironmentVariable("CUDA_VISIBLE_DEVICES", injectFailure ? "-1" : cudaVisibility);
                    var submittedAt = DateTimeOffset.UtcNow;
                    form.SendForVerification(question);
                    var turn = await (form.CurrentRun ?? throw new InvalidOperationException("TinyChat submit"));
                    var renderedAt = DateTimeOffset.UtcNow;
                    var run = turn.Execution ?? throw new InvalidOperationException(turn.ErrorCode ?? "Missing query execution");
                    var calls = run.GenerationSteps.Select(s => s.Execution).ToArray();
                    var transitions = workers.Skip(priorWorkers).ToArray();
                    var device = injectFailure ? LlmExecutionDevice.Cpu : LlmExecutionDevice.Cuda;
                    var provider = injectFailure ? "CPUExecutionProvider" : "CUDAExecutionProvider";
                    var position = previousTurns.Count;
                    rows.Add(new
                    {
                        Turn = position + 1, Case = id, Model = model, FaultInjected = injectFailure, SelectedAt = selectedAt,
                        SubmittedAt = submittedAt, RenderedAt = renderedAt, Seconds = turn.Elapsed.TotalSeconds,
                        SubmitThroughRenderSeconds = (renderedAt - submittedAt).TotalSeconds,
                        Devices = calls.Select(c => c?.Device), Providers = calls.Select(c => c?.ExecutionProvider),
                        FallbackReasons = calls.Select(c => c?.FallbackReason), Workers = transitions,
                        CpuModelReused = calls.Select(c => c?.Device == LlmExecutionDevice.Cpu ? c.BackendTiming?.ModelReused : null),
                        CatalogSeconds = calls.Select(c => c?.CatalogTime.TotalSeconds),
                        PrefillSeconds = calls.Select(c => c?.BackendTiming?.PrefillTime.TotalSeconds),
                        TokenGenerationSeconds = calls.Select(c => c?.BackendTiming?.TokenGenerationTime.TotalSeconds),
                        FromLaunchSeconds = (renderedAt - launch).TotalSeconds,
                        FromShownSeconds = (renderedAt - shown).TotalSeconds,
                        FromSelectionSeconds = (renderedAt - selectedAt).TotalSeconds,
                        ModelLoadSeconds = calls.Select(c => c?.ModelLoadTime.TotalSeconds),
                        BackendSeconds = calls.Select(c => c?.BackendWallTime.TotalSeconds),
                        CitationHashes = new[] { run.Pdf, run.Rdf, run.Integrated }.Select(answer => answer.Claims
                            .Select(claim => Hash(JsonSerializer.Serialize(claim))).Order(StringComparer.Ordinal)),
                        CardHashes = form.CardText.Select(Hash),
                        run.AnswerTimings, CardDetails = form.CardDetails, IntegratedSummaryLength = form.CardText[2].Length,
                        IntegratedDetailsLength = QueryPresenter.IntegratedText(run.Integrated).Length,
                        Window = form.Handle.ToInt64(), HistoryCount = form.HistoryLabels.Length
                    });
                    Save();
                    Require(calls.Length == 2 && calls.All(c => c is not null && c.Device == device && c.ExecutionProvider == provider &&
                        c.Model == model && c.CpuFallback == injectFailure && (!injectFailure || c.FallbackReason == "GpuAttemptFailed:InitializationFailed")),
                        "Native device/fallback");
                    Require(form.Visible && form.Handle.ToInt64() == window && turn.Request.Question == question &&
                        turn.Request.Options.Model == model && turn.State == TurnState.Completed &&
                        form.DisplayedTurn?.Id == turn.Id && form.SummaryText.Contains(injectFailure ? "CPU 대체" : "GPU", StringComparison.Ordinal),
                        "Rendered answer and actual device");
                    Require(turn.Execution.Conversation is null && run.Integrated.Claims.Count > 0 &&
                        run.Integrated.Status is not (EvidenceStatus.Error or EvidenceStatus.Conflict), "Document-grounded answer");
                    if (q14Details)
                    {
                        if (id == "Q14") CheckReviewDetails(form, run);
                        else Require(!form.IntegratedReviewToggleVisible, "Ordinary answer has no review disclosure");
                    }
                    foreach (var evidenceId in run.Integrated.Claims.Select(c => c.EvidenceId).Distinct())
                        await app.Explorer!.InspectAsync(run, evidenceId);
                    var timing = run.AnswerTimings ?? throw new InvalidOperationException("Missing answer timings");
                    Require(new[] { timing.Pdf, timing.Rdf, timing.Integrated }.All(t => t > TimeSpan.Zero) &&
                        form.CardDetails.Zip(new[] { timing.Pdf, timing.Rdf, timing.Integrated })
                            .All(pair => pair.First.StartsWith(QueryPresenter.CardTiming(pair.Second), StringComparison.Ordinal)),
                        "Measured PDF, RDF and integrated card timings");
                    previousTurns.Add((turn, form.CardText, form.CardDetails, form.SummaryText));
                    Require(session.History.Select(t => t.Id).SequenceEqual(previousTurns.Select(t => t.Turn.Id)) &&
                        form.HistoryLabels.Length == previousTurns.Count && form.GroupHistoryLabels.Length == previousTurns.Count, "History length/order");
                    for (var i = 0; i < previousTurns.Count; i++)
                    {
                        var original = previousTurns[i];
                        if (i % 2 == 0) form.SelectHistoryForVerification(i);
                        else form.SelectQuestionListForVerification(i);
                        Require(form.DisplayedTurn?.Id == original.Turn.Id && form.HistoryIndex == i && form.QuestionListIndex == i &&
                            form.GroupHistoryLabels[i].Contains(original.Turn.Request.Question, StringComparison.Ordinal) &&
                            form.CardText.SequenceEqual(original.Cards) && form.CardDetails.SequenceEqual(original.Details) && form.SummaryText == original.Summary, "History selection restores question, cards and device");
                        form.CopyQuestionForVerification();
                        Require(copied == original.Turn.Request.Question, "Copy original question");
                        if (q14Details && position == cases.Length - 1 && original.Turn.Execution!.Integrated.Reasoning is { } reasoning)
                        {
                            Require(form.IntegratedReviewToggleVisible, "History restores review disclosure");
                            var opened = await OpenIntegratedSources(form, original.Turn.Execution);
                            reviewAudits.Add(new { Model = original.Turn.Request.Options.Model, reasoning.TotalMonths,
                                Alternatives = reasoning.Alternatives.Count, CommonConditions = reasoning.CommonConditions.Count,
                                AdditionalChecks = reasoning.AdditionalChecks.Count, PdfSourceOpenings = opened.Pdf,
                                RdfSourceOpenings = opened.Rdf, ExpandedHistoryRestored = true });
                        }
                    }
                    if (injectFailure || position == cases.Length - 1)
                    {
                        using var image = new Bitmap(form.Width, form.Height);
                        form.DrawToBitmap(image, new Rectangle(Point.Empty, image.Size));
                        image.Save(Path.Combine(output, injectFailure ? "cpu-fallback.png" : "gpu-restored.png"), ImageFormat.Png);
                    }
                    Save();
                    await Task.Delay(TimeSpan.FromSeconds(1));
                }
                Require(await queries.ApprovedReadScope.FingerprintAsync(scope) == approval, "Approval fingerprint");
                passed = true;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException) { failure = ex.Message; }
            finally
            {
                Environment.SetEnvironmentVariable("CUDA_VISIBLE_DEVICES", cudaVisibility);
                form.Close();
            }
        };
        Application.Run(form);
        app.Dispose();
        Save();
        if (!passed) throw new InvalidOperationException(failure ?? "Window closed before verification completed.");

        void Save() => File.WriteAllText(Path.Combine(output, "window-results.json"), JsonSerializer.Serialize(new
        {
            Passed = passed, Failure = failure, HostPid = Environment.ProcessId, Window = window,
            HistoryAuditsCompleted = previousTurns.Count, ReviewAudits = reviewAudits, Rows = rows, Workers = workers
        }, json));
    }

    private static void CheckReviewDetails(MainForm form, App.Base.Query.QueryExecution run)
    {
        var reason = run.Integrated.Reasoning;
        Require(reason is { Status: ReasoningStatus.GeneralRuleSupported, TotalMonths: 18, PersonalEligibilityDecided: false } &&
            reason.Alternatives.Count == 3 && reason.CommonConditions.Count > 0 && reason.AdditionalChecks.Count > 0 &&
            run.Rdf.Evidence.All(e => e.RdfSource?.RuleId is not ("a58-p3-split" or "a58-p4-business-exception")),
            "Q14 conclusion and applicability guards");
        var collapsed = form.CardText[2];
        Require(form.IntegratedReviewToggleVisible && collapsed == QueryPresenter.IntegratedSummary(run.Integrated) &&
            !collapsed.Contains("공통 확인 조건", StringComparison.Ordinal) && !collapsed.Contains("추가 확인 사항", StringComparison.Ordinal),
            "Q14 details initially collapsed");
        form.ToggleIntegratedReviewForVerification();
        var expanded = form.CardText[2];
        Require(expanded.Split('\n')[0] == reason!.Conclusion &&
            reason.CommonConditions.Concat(reason.AdditionalChecks).All(item => expanded.Contains("• " + item, StringComparison.Ordinal)) &&
            expanded.Contains("공통 확인 조건", StringComparison.Ordinal) && expanded.Contains("추가 확인 사항", StringComparison.Ordinal) &&
            reason.Alternatives.All(branch => expanded.Contains("[" + branch.EvidenceId + "]", StringComparison.Ordinal)),
            "Q14 first line, common conditions, checks and evidence preserved");
        form.ToggleIntegratedReviewForVerification();
        Require(form.CardText[2] == collapsed, "Q14 collapses to its original summary");
        form.ToggleIntegratedReviewForVerification();
        Require(form.CardText[2] == expanded, "Q14 reopens the same details");
    }

    private static async Task<(int Pdf, int Rdf)> OpenIntegratedSources(MainForm form, App.Base.Query.QueryExecution run)
    {
        var view = form.Explorer;
        var pdf = 0;
        var rdf = 0;
        foreach (var id in run.Integrated.Claims.Select(claim => claim.EvidenceId).Distinct())
        {
            await form.NavigateFromCardForVerification(AnswerKind.Integrated, id);
            var source = run.Integrated.Evidence.Single(e => e.Id == id);
            Require(view.SelectedEvidenceId == id && view.PdfPage == source.Source.PageStart && view.PdfPixelHash.Length == 64,
                "Integrated source opens the cited physical PDF page");
            if (source.RdfSource is null) { pdf++; continue; }
            Require(view.GraphHasGeometry && view.GraphEdgeCount > 0 && view.SparqlText.Contains("SELECT", StringComparison.Ordinal),
                "Integrated RDF source opens approved graph and SPARQL");
            var node = view.Inspection!.Rdf!.Nodes.First(n => n.PdfSource is not null);
            await view.NavigateGraphSourceAsync(node);
            Require(view.PdfPage == node.PdfSource!.PageStart && view.PdfPixelHash.Length == 64 && view.SelectedEvidenceId == id,
                "Restored graph source goes back to the cited original");
            rdf++;
        }
        Require(pdf > 0 && rdf > 0, "Both PDF and RDF links exercised");
        return (pdf, rdf);
    }

    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static void Require(bool condition, string check)
    {
        if (!condition) throw new InvalidOperationException(check);
    }
}
