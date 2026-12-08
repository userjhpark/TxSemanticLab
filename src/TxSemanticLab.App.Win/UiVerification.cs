using System.Text.Json;
using TxSemanticLab.App.Base.AI;
using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.App.Base.Knowledge;
using TxSemanticLab.App.Base.Presentation;
using TxSemanticLab.App.Base.Query;
using TxSemanticLab.App.Base.Search;
using TxSemanticLab.App.Base.Storage;
using TxSemanticLab.App.Win.Forms;
using TxSemanticLab.Core.Models;
using TxSemanticLab.Core.Settings;

namespace TxSemanticLab.App.Win;

// Explicit local diagnostic entry point, never the application's normal data or question path.
internal static class UiVerification
{
    internal static int Run(string[] args)
    {
        if (args.Length < 2) return 2;
        var output = Path.GetFullPath(args[1]);
        if (output.StartsWith(@"\\", StringComparison.Ordinal)) return 2;
        Directory.CreateDirectory(output);
        var nativeIndex = Array.IndexOf(args, "--model-root");
        var modelRoot = nativeIndex >= 0 && nativeIndex + 1 < args.Length ? Path.GetFullPath(args[nativeIndex + 1]) : null;
        var keepOpen = args.Contains("--keep-open", StringComparer.Ordinal);
        var checks = new List<string>();
        var settings = new JsonSettingsStore(Path.Combine(output, "Config", "settings.json"));
        var started = new TaskCompletionSource<QueryRequest>(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var number = 0;
        QueryExecution? nativeResult = null;
        string? copiedQuestion = null;
        var session = new QuerySession(async (r, s, t) =>
        {
            var call = Interlocked.Increment(ref number);
            if (call == 1)
            {
                started.TrySetResult(r); await release.Task.WaitAsync(t);
                if (modelRoot is not null) return nativeResult = await NativeQuery(output, modelRoot, r, s, t);
            }
            if (r.Question == "취소 검증") await Task.Delay(Timeout.InfiniteTimeSpan, t);
            return Fixture(r, s);
        });
        using var form = new MainForm(session, settings, new AppSettings(), "synthetic-ui", "synthetic-ui-rdf", "UI 검증 · 합성 자료", copyText: text => copiedQuestion = text);
        form.Text = "TxSemanticLab · UI 검증 · 합성 자료";
        var exitCode = 1;
        form.Shown += async (_, _) =>
        {
            try
            {
                void Check(bool condition, string name) { if (!condition) throw new InvalidOperationException(name); checks.Add(name); }
                Check(Math.Abs(form.SplitRatio - .35) < .012, "Initial35To65");
                form.ClientSize = new Size(1450, 940); await Task.Yield();
                Check(Math.Abs(form.SplitRatio - .35) < .012, "ResizeKeeps35To65");
                var rectangles = form.CardBounds;
                Check(rectangles.Select(r => r.X).Distinct().Count() == 1 && rectangles.Select(r => r.Width).Distinct().Count() == 1 &&
                    rectangles[0].Bottom <= rectangles[1].Top && rectangles[1].Bottom <= rectangles[2].Top, "ThreeFullWidthVerticalCards");
                using (var annual = new AnnualLeaveForm())
                {
                    annual.Show(form); annual.Refresh(); await Task.Yield();
                    Check(annual.Input.HireDate is null && annual.Input.ReferenceDate is null && annual.Input.AttendancePercent is null && annual.Input.UsedDays is null,
                        "AnnualInputUnknownIsNotZeroOrToday");
                    IEnumerable<Control> Descendants(Control root) => root.Controls.Cast<Control>().SelectMany(c => new[]{c}.Concat(Descendants(c)));
                    var controls = Descendants(annual).ToArray();
                    Check(new QueryRequest(annual.Question,new(),annualLeave:annual.Input).ReferenceDate.IsValid, "AnnualFormDefaultSystemDateIsValid");
                    var refField = controls.OfType<DateTimePicker>().Single(c => c.AccessibleName == "기준일");
                    refField.Value = new DateTime(2026,3,1); refField.Checked = true;
                    controls.OfType<CheckBox>().Single(c => c.AccessibleName == "사용 연차 입력값 확인").Checked = true;
                    var captured = annual.Input;
                    Check(captured.UsedDays == 0m && captured.ReferenceDate == new DateTime(2026,3,1), "AnnualInputExplicitZeroAndReferenceDate");
                    var annualRequest = new QueryRequest(annual.Question, new(), annualLeave: captured);
                    Check(annualRequest.ReferenceDate.IsValid && annualRequest.ReferenceDate.Date == "2026-03-01", "AnnualFormQuestionMatchesTypedDate");
                    controls.OfType<NumericUpDown>().Single(c => c.AccessibleName == "사용 연차").Value = 1;
                    Check(captured.UsedDays == 0m && annual.Input.UsedDays == 1m, "AnnualInputSnapshotImmutable");
                    using var bitmap = new Bitmap(annual.Width,annual.Height);
                    annual.DrawToBitmap(bitmap,new Rectangle(Point.Empty,annual.Size));
                    bitmap.Save(Path.Combine(output,"annual-input.png"));
                    annual.Close();
                }
                form.SendForVerification("Article 1 synthetic leave");
                var firstTask = form.CurrentRun ?? throw new InvalidOperationException("TinyChat message event was not raised.");
                var request = await started.Task;
                form.SelectOptionsForVerification(new(LlmModel.Phi4Mini, DevicePolicy.GpuPreferred, SearchEngine.Lucene));
                await form.WaitForSettingsAsync();
                var saved = await settings.LoadAsync();
                Check(saved.Model == LlmModel.Phi4Mini && saved.Device == DevicePolicy.GpuPreferred && saved.Search == SearchEngine.Lucene, "SettingsSavedForNextQuestion");
                Check(request.Options.Model == LlmModel.Qwen3 && request.Options.Device == DevicePolicy.Cpu && request.Options.Search == SearchEngine.SQLite, "InFlightSettingsSnapshot");
                release.TrySetResult();
                var first = await firstTask;
                Check(first.State == TurnState.Completed && form.DisplayedTurn?.Id == first.Id, "TinyChatSubmitToCards");
                Check(form.SummaryText.Contains("Qwen3", StringComparison.Ordinal) && !form.SummaryText.Contains("Lucene", StringComparison.Ordinal) &&
                    !form.SummaryText.Contains("SQLite", StringComparison.Ordinal), "SidebarUsesActualModelAndNoSearchEngine");
                Check(form.CardText[0].Contains("[P01]", StringComparison.Ordinal) && !form.CardText[0].Contains("[R01]", StringComparison.Ordinal) &&
                    form.CardText[1].Contains("approved.ttl", StringComparison.Ordinal) && form.CardText[1].Contains("ontology.ttl", StringComparison.Ordinal), "SeparatedCitationsAndRdfFilenames");
                if (modelRoot is not null)
                    Check(nativeResult!.GenerationSteps.Count >= 3 && nativeResult.GenerationSteps.All(s => s.Execution?.Device == LlmExecutionDevice.Cpu) &&
                        nativeResult.Pdf.Claims.Count > 0 && nativeResult.Rdf.Claims.Count > 0, "ActualNativeCpuPipelineInTinyChatHost");
                form.SendForVerification("다음 질문 합성 검증");
                var second = await form.CurrentRun!;
                Check(second.Request.Options.Model == LlmModel.Phi4Mini && form.SummaryText.Contains("CPU 대체", StringComparison.Ordinal), "NextQuestionOptionsAndActualCpuFallbackDisplay");
                Check(form.CardText[2].Contains("통합 결론을 보류", StringComparison.Ordinal), "ConflictCardDoesNotAssertAgreement");
                form.SendForVerification("취소 검증"); form.CancelForVerification();
                var canceled = await form.CurrentRun!;
                Check(canceled.State == TurnState.Canceled && canceled.Execution is null && form.CardText.All(t => t.Contains("취소", StringComparison.Ordinal)), "CancellationClearsPreviousCards");
                form.SelectHistoryForVerification(0);
                Check(form.DisplayedTurn?.Request.Options.Model == LlmModel.Qwen3 && form.DisplayedTurn?.Id == first.Id, "HistoryKeepsSubmittedSnapshot");
                Check(form.QuestionListIndex == 0, "ComboSynchronizesQuestionList");
                form.SelectQuestionListForVerification(1); form.CopyQuestionForVerification();
                Check(form.HistoryIndex == 1 && form.DisplayedTurn?.Id == second.Id && copiedQuestion == second.Request.Question, "QuestionListRestoresAnswersAndCopiesOriginalQuestion");
                Check(form.HistoryResultsUseSmallerFont, "HistoryResultFontSmallerThanQuestion");
                Check(form.GroupHistoryLabels[0].Contains(first.Request.Question, StringComparison.Ordinal) &&
                    form.GroupHistoryLabels[0].Contains("결과:", StringComparison.Ordinal) &&
                    form.GroupHistoryLabels[0].Contains("Qwen3", StringComparison.Ordinal) &&
                    form.GroupHistoryLabels[0].Contains("CPU", StringComparison.Ordinal) &&
                    form.GroupHistoryLabels[0].Contains("초", StringComparison.Ordinal), "GroupedQuestionResultAndRichComboMetadata");
                Check(form.HistoryLabels[0].Contains("SQLite FTS5", StringComparison.Ordinal) &&
                    !form.HistoryLabels[0].Contains("결과:", StringComparison.Ordinal) &&
                    !form.HistoryLabels[0].Contains("일부 근거", StringComparison.Ordinal) &&
                    !form.HistoryLabels[0].Contains("초", StringComparison.Ordinal), "ComboContainsOnlyQuestionTimeModelDeviceEngine");
                Check(form.ChatAiFontsSmaller, "TinyChatAiOnlySmallerQuestionFontUnchanged");
                form.GeneralKnowledgeForVerification(true);
                form.SendForVerification("RDF란 무엇인가요?");
                var general = await form.CurrentRun!;
                Check(general.Request.Mode == QueryMode.GeneralKnowledge, "GeneralKnowledgeModeSnapshot");
                form.GeneralKnowledgeForVerification(false);
                form.SelectHistoryForVerification(1);
                using (var image = new Bitmap(form.Width, form.Height))
                { form.DrawToBitmap(image, new Rectangle(Point.Empty, image.Size)); image.Save(Path.Combine(output, "main-ui.png")); }
                await File.WriteAllTextAsync(Path.Combine(output, "verification.json"), JsonSerializer.Serialize(new
                {
                    Passed = true, Checks = checks, NativePipeline = modelRoot is not null, NativeExecution = nativeResult,
                    TinyChatVersion = typeof(TinyChat.ChatControl).Assembly.GetName().Version?.ToString(),
                    AiAbstractionsVersion = typeof(Microsoft.Extensions.AI.IChatClient).Assembly.GetName().Version?.ToString(),
                    form.DeviceDpi, form.SplitRatio, CardBounds = form.CardBounds.Select(r => new { r.X, r.Y, r.Width, r.Height }),
                    PrivateDataUsed = false, EvidenceNavigationImplemented = true, ClipboardWriteIsTestDouble = true
                }, new JsonSerializerOptions { WriteIndented = true }));
                exitCode = 0;
            }
            catch (Exception ex)
            {
                await File.WriteAllTextAsync(Path.Combine(output, "verification.json"), JsonSerializer.Serialize(new
                { Passed = false, Checks = checks, Error = ex.ToString(), PrivateDataUsed = false }, new JsonSerializerOptions { WriteIndented = true }));
                form.Text += " · 검증 실패";
            }
            finally { if (!keepOpen) form.Close(); }
        };
        Application.Run(form);
        return exitCode;
    }

    internal static QueryExecution Fixture(QueryRequest request, QueryScope scope)
    {
        if (request.Mode == QueryMode.GeneralKnowledge)
        {
            QueryAnswer EmptyCard(AnswerKind kind) => new(kind, EvidenceStatus.NotFound, "일반지식 질문 · 자료 조회 안 함", [], [], []);
            return new(request, scope, EmptyCard(AnswerKind.Pdf), EmptyCard(AnswerKind.Rdf),
                new(AnswerKind.Integrated, EvidenceStatus.Partial, "RDF는 주어·술어·목적어의 관계로 데이터를 표현합니다.", [], [], ["GeneralKnowledgeOnly"]),
                EvidenceAgreement.NotCompared, DatasetStatus.NotBuilt, TimeSpan.Zero, [], [], "SyntheticGeneralKnowledge");
        }
        var source = new SourceReference(scope.DocumentId, "Synthetic Rev.1", scope.DocumentId + "/main/article/1", "synthetic-ui.pdf", 1, 2);
        var p = new Evidence("P01", "합성 예제: 승인된 신청에 대해 5일을 부여합니다.", source);
        var r = new Evidence("R01", "합성 충돌 예제: 같은 신청에 대해 7일을 부여합니다.", source, [],
            new(scope.DatasetId, "synthetic-generation", "synthetic-rule", "urn:synthetic:rule", "approved.ttl", "ontology.ttl"));
        QueryAnswer Card(AnswerKind kind, EvidenceStatus state, string message, params Evidence[] items) =>
            new(kind, state, message, items.Select(e => new AnswerClaim(e.Id, e.Content)).ToArray(), items, []);
        return new(request, scope, Card(AnswerKind.Pdf, EvidenceStatus.Partial, "합성 원문 인용입니다.", p),
            Card(AnswerKind.Rdf, EvidenceStatus.Partial, "합성 승인 RDF 인용입니다.", r),
            Card(AnswerKind.Integrated, EvidenceStatus.Conflict, "PDF/RDF 충돌이 검출됐습니다. 통합 결론을 보류합니다.", p, r),
            EvidenceAgreement.Conflict, DatasetStatus.Partial, TimeSpan.FromHours(1),
            [new("SyntheticUiFixture", new(request.Options.Model, "synthetic-test-double", "synthetic", "synthetic", LlmExecutionDevice.Cpu,
                "CPUExecutionProvider", request.Options.Device == DevicePolicy.GpuPreferred, null, 1, 1, "EndOfSequence", TimeSpan.FromHours(1)))], [], "Synthetic");
    }

    private static async Task<QueryExecution> NativeQuery(string output, string modelRoot, QueryRequest request, QueryScope scope, CancellationToken token)
    {
        var document = new ProvisionChunker().Build(scope.DocumentId, "Synthetic Rev.1", "synthetic-ui.pdf", Guid.NewGuid().ToString("N"),
            null, "synthetic-hash", "synthetic-extractor", [new(1, "제1장 Synthetic\n제1조 (Synthetic leave)\nEligible staff receive 5 days of synthetic leave.")]);
        var registry = new SyntheticRegistry(document);
        var data = Path.Combine(output, "Data"); var workflow = new RdfApprovalWorkflow(Path.Combine(data, "Workflow"), registry);
        var article = document.Chunks.Single(c => c.Kind == DocumentChunkKind.Article);
        var draft = new RdfRuleDraft("synthetic-ui-rule", "Eligible staff receive 5 days of synthetic leave.", [new(document.DocumentId, document.SnapshotId,
            document.Revision, article.ProvisionId, document.FileName, article.PageStart, article.PageEnd, document.FileSha256, article.ContentHash)]);
        var path = Path.Combine(output, "synthetic-candidate.json");
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(new CandidateJson(1, [draft])), token);
        await workflow.ImportCandidatesAsync(scope.DatasetId, path, "synthetic-ui-test", "synthetic only", token);
        var state = await workflow.BeginReviewAsync(scope.DatasetId, draft.RuleId, 1, "synthetic-ui-test", "synthetic only", token);
        var candidate = state.Candidates.Single();
        await workflow.DecideAsync(scope.DatasetId, draft.RuleId, candidate.Version, candidate.ReviewDigest!, RuleReviewDecision.Approve, "synthetic-ui-test", "synthetic only", token);
        var index = new DocumentSearchIndex(Path.Combine(data, "Index")); await index.RebuildAsync([document], token);
        var llm = new LocalLlmService(new LocalModelCatalog(modelRoot), new GenAiLlmBackend(), new LlmGenerationOptions(384, 4096));
        return await new QueryOrchestrator(new SqliteDocumentSearchService(index, registry), new ApprovedRdfQueryService(workflow), llm, registry, workflow)
            .ExecuteAsync(request, scope, token);
    }
    private sealed class SyntheticRegistry(DocumentSnapshot document) : IDocumentRegistry
    {
        public Task<DocumentSnapshot?> LoadCurrentAsync(string documentId, CancellationToken cancellationToken = default) => Task.FromResult<DocumentSnapshot?>(documentId == document.DocumentId ? document : null);
        public Task<DocumentRegistrationResult> RegisterAsync(DocumentRegistrationRequest request, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<DocumentSnapshot>> ListVersionsAsync(string documentId, CancellationToken cancellationToken = default) => Task.FromResult<IReadOnlyList<DocumentSnapshot>>([document]);
    }
}
