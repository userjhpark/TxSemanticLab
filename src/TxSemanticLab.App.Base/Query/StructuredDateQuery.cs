using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using TxSemanticLab.App.Base.AI;
using TxSemanticLab.Core.Models;

namespace TxSemanticLab.App.Base.Query;

internal static class StructuredDateQuery
{
    // Only date-information requests. General discussions and policy/calculation questions keep their existing channel.
    internal static bool IsInformationQuestion(string question) =>
        Regex.IsMatch(question, @"(?:질문\s*접수\s*시각|기준일과.*(?:날짜|시각)).*(?:알려|형식|구분)");
    internal static object Values(QueryRequest request) => new
    {
        referenceDate = request.ReferenceDate.Date,
        capturedAt = request.CapturedAt.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture),
        timeZoneId = request.TimeZoneId
    };
    internal static string Schema(QueryRequest request)
    {
        var values = JsonSerializer.SerializeToElement(Values(request));
        return JsonSerializer.Serialize(new { type = "object", properties = values.EnumerateObject().ToDictionary(
            p => p.Name, p => new { type = "string", @enum = new[] { p.Value.GetString()! } }),
            required = new[] { "referenceDate", "capturedAt", "timeZoneId" }, additionalProperties = false });
    }
    internal static void Validate(string raw, QueryRequest request)
    {
        using var json = EvidenceValidator.ParseJsonOutput(raw);
        EvidenceValidator.ExactFields(json.RootElement, "referenceDate", "capturedAt", "timeZoneId");
        var expected = JsonSerializer.SerializeToElement(Values(request));
        foreach (var field in expected.EnumerateObject())
            if (json.RootElement.GetProperty(field.Name).ValueKind != JsonValueKind.String ||
                json.RootElement.GetProperty(field.Name).GetString() != field.Value.GetString())
                throw new QueryValidationException("ReferenceDateMismatch");
    }
}

public sealed partial class QueryOrchestrator
{
    private async Task<QueryExecution> AnswerStructuredDateAsync(QueryRequest request, QueryScope scope, CancellationToken cancellationToken)
    {
        var watch = Stopwatch.StartNew();
        var basis = SystemTimeQuery.Answer(request, scope);
        var steps = new List<QueryGenerationStep>();
        string? raw = null;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        var token = timeout.Token;
        await generationGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            // No free-form dates or model-selected baseline: code owns these values, native grammar constrains the copy.
            var prompt = "Copy the validated date context exactly into JSON with referenceDate, capturedAt, timeZoneId. " +
                "Do not calculate or replace dates. This is system information, not document evidence.\n" +
                JsonSerializer.Serialize(StructuredDateQuery.Values(request));
            if (llm is LocalLlmService local)
            {
                var result = await local.GenerateJsonAsync(prompt, request.Options, StructuredDateQuery.Schema(request), token).ConfigureAwait(false);
                raw = result.Text;
                steps.Add(new("StructuredDateVerification", new(result.Model, result.Repository, result.Revision, result.ConfigurationHash,
                    result.Device, result.ExecutionProvider, result.CpuFallback, result.FallbackReason, result.InputTokens,
                    result.GeneratedTokens, result.StopReason, result.TotalTime) { ResponseFormat = result.ResponseFormat }));
            }
            else { raw = await llm.GenerateAsync(prompt, request.Options, token).ConfigureAwait(false); steps.Add(new("StructuredDateVerification", null)); }
            StructuredDateQuery.Validate(raw, request);
            return basis with { GenerationSteps = steps, Elapsed = watch.Elapsed, StructuredDate = new(raw, true, null) };
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return basis with { Integrated = new(AnswerKind.Integrated, EvidenceStatus.Error,
                "모델의 기준일·시각 출력 검증에 실패했습니다. 해당 출력으로 계산하지 않습니다.", [], [], ["SystemClockOnly", Code(ex)]),
                GenerationSteps = steps, Elapsed = watch.Elapsed, StructuredDate = new(raw, false, Code(ex)) };
        }
        finally { generationGate.Release(); }
    }
}
