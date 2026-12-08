using System.Text.Json;
using System.Text.RegularExpressions;
using TxSemanticLab.App.Base.Knowledge;
using TxSemanticLab.Core.Models;

namespace TxSemanticLab.App.Base.Query;

public sealed record ApprovedRuleSelectionResult(IReadOnlyList<VerifiedEvidence> Items, IReadOnlyList<string> RequiredEvidenceIds,
    IReadOnlyList<string> Diagnostics);

// Query-side lexical grounding + approved relation traversal, not legal/date inference.
// Call only AFTER source/approval validation; never read pending package files as answer data.
public static class ApprovedRuleSelection
{
    private sealed record Rule(string Id, string Type, string Title, JsonElement Json, VerifiedEvidence Evidence);
    private static string Normalize(string text) => DocumentQuestionAnalysis.Fold(text.Replace("부모님", "부모").Replace("부친", "부모").Replace("모친", "부모")
        .Replace("아버지", "부모").Replace("어머니", "부모").Replace("혼인", "결혼").Replace("별세", "사망").Replace("돌아가", "사망"));
    private static string? Event(string text) => text.Contains("사망") && text.Contains("결혼") ? null : text.Contains("사망") ? "사망" : text.Contains("결혼") ? "결혼" : null;
    private static string? Person(string text) => text.Contains("부모") ? "부모" : text.Contains("자녀") || text.Contains("아들") || text.Contains("딸") ? "자녀" :
        text.Contains("배우자") || text.Contains("아내") || text.Contains("남편") ? "배우자" : Regex.IsMatch(text, "본인|제가|내가|저의|나의") ? "본인" : null;
    private static string[] Refs(Rule rule, string field) => rule.Json.GetProperty(field).EnumerateArray().Select(v => v.GetString()!).ToArray();

    public static ApprovedRuleSelectionResult Select(string question, DocumentSnapshot document, RdfWorkflowSnapshot state, IReadOnlyList<VerifiedEvidence> validated)
    {
        var plan = DocumentQuestionAnalysis.Create(question, document);
        // RDF-only disambiguation: a leave-of-absence name can be the attendance
        // condition, rather than the requested entitlement. Keep explicit articles and
        // the shared PDF search plan unchanged.
        var annualAttendance = Normalize(question);
        if (annualAttendance.Contains("연차") && Regex.IsMatch(annualAttendance, "출근|산정|간주") &&
            !Regex.IsMatch(question, @"제\s*\d+\s*조|Article\s+\d+", RegexOptions.IgnoreCase))
            plan = DocumentQuestionAnalysis.Create(question.Replace("육아휴직", "").Replace("출산휴가", ""), document);

        var scoped = validated.Where(e => plan is null || plan.Provisions.Any(p => e.Evidence.Source.ProvisionId == p || e.Evidence.Source.ProvisionId.StartsWith(p + "/", StringComparison.Ordinal))).ToArray();
        // Same summary/Rule across source rows occupies one context slot. Keep the most specific
        // source; all original bindings remain in approved TTL and rule inspection.
        var unique = scoped.GroupBy(e => (e.ApprovalGeneration, e.Evidence.RdfSource!.RuleUri, e.Evidence.Content))
            .Select(g => g.OrderByDescending(e => e.Evidence.Source.ProvisionId.Count(c => c == '/')).ThenBy(e => e.Evidence.Source.ProvisionId, StringComparer.Ordinal).First()).ToArray();
        var diagnostics = new List<string> { $"ValidatedRows:{validated.Count};ScopedRows:{scoped.Length};UniqueRules:{unique.Length}" };
        var rules = new List<Rule>(); var legacy = new List<VerifiedEvidence>();
        foreach (var item in unique)
        {
            var candidate = state.Candidates.Single(c => c.Draft.RuleId == item.Evidence.RdfSource!.RuleId);
            if (candidate.Status != RuleReviewStatus.Approved || candidate.NeedsSourceRefresh || item.ApprovalGeneration != state.GenerationId)
                throw new QueryValidationException("RdfNotApprovedOrCurrent");
            if (candidate.Structured is null) { legacy.Add(item); continue; }
            using var json = JsonDocument.Parse(candidate.Structured.RuleJson);
            var root = json.RootElement;
            rules.Add(new(candidate.Draft.RuleId, root.GetProperty("RuleType").GetString()!, root.GetProperty("Title").GetString()!, root.Clone(), item));
        }
        // Legacy rules have no typed applicability links. Require a grounded article plan or
        // meaningful lexical overlap; never use a document-wide first-row fallback.
        if (rules.Count == 0)
        {
            var terms = DocumentQuestionAnalysis.Terms(question);
            var items = legacy.Where(e => plan is not null || terms.Any(t => Normalize(e.Evidence.Content).Contains(t))).ToArray();
            return new(items, [], diagnostics.Append("LegacyLexicalScope").ToArray());
        }
        if (rules.Any(r => r.Type == "ParentalLeaveRule"))
            return ParentalRuleSelection.Select(question, plan is not null, rules.Where(r => r.Type == "ParentalLeaveRule")
                .Select(r => new ParentalRuleSelection.Rule(r.Id, r.Json, r.Evidence)).ToArray(), diagnostics);
        if (rules.Any(r => r.Type == "AnnualLeaveRule"))
            return AnnualRuleSelection.Select(question, rules.Where(r => r.Type == "AnnualLeaveRule")
                .Select(r => new AnnualRuleSelection.Rule(r.Id, r.Title, r.Json, r.Evidence)).ToArray(), diagnostics);
        var q = Normalize(Regex.Replace(question, @"제\s*\d+\s*조|Article\s+\d+", " ", RegexOptions.IgnoreCase)); var kind = Event(q); var person = Person(q);
        if (Regex.IsMatch(q, "조부모|조모|조부|형제|자매|친구|아닌|아니라|제외하고|않으면") ||
            q.Contains("자녀") && q.Contains("부모") || q.Contains("결혼") && q.Contains("사망"))
            return new([], [], diagnostics.Append("AmbiguousOrUnsupportedEventScope").ToArray());
        var timing = Regex.IsMatch(q, "언제|시작|개시|부터|발생일|다음날|연속|근무시간|종료후");
        var primary = rules.Where(r => r.Type == "LeaveDaysRule" && kind is not null && Event(Normalize(r.Title)) == kind && person is not null && Person(Normalize(r.Title)) == person).ToArray();
        // A mixed/ambiguous event or participant must not silently choose the first day rule.
        if (primary.Length > 1) return new([], [], diagnostics.Append("AmbiguousApplicableRule").ToArray());
        var selected = new List<Rule>();
        if (primary.Length == 1)
        {
            var basis = primary[0]; selected.Add(basis);
            // The day summary already preserves employee application + paid status. Preserve
            // linked start choices and principle, without consuming slots on repeated summaries.
            selected.AddRange(rules.Where(r => r.Type == "StartChoiceRule" && Refs(r, "AppliesToRuleIds").Contains(basis.Id)));
            selected.AddRange(rules.Where(r => r.Type == "TimingPrincipleRule" && (Refs(r, "AppliesToRuleIds").Contains(basis.Id) || Refs(basis, "LinkedRuleIds").Contains(r.Id))));
        }
        else if (kind == "사망" && person is null && timing)
        {
            selected.AddRange(rules.Where(r => r.Type == "StartChoiceRule" && Event(Normalize(r.Title)) == kind));
            var targets = selected.SelectMany(r => Refs(r, "AppliesToRuleIds")).ToHashSet();
            selected.AddRange(rules.Where(r => r.Type == "StartExceptionRule" && Refs(r, "AppliesToRuleIds").Any(targets.Contains)));
            selected.AddRange(rules.Where(r => r.Type == "TimingPrincipleRule" && Refs(r, "AppliesToRuleIds").Any(targets.Contains)));
        }
        // Bounded, auditable context. No truncation of a required dependency set.
        var result = selected.DistinctBy(r => r.Id).ToArray();
        if (result.Length > 3) return new([], [], diagnostics.Append("ApplicableRuleSetExceedsContextLimit").ToArray());
        diagnostics.Add(result.Length == 0 ? "NoApplicableApprovedRule" : "ApprovedRelationSelection:" + string.Join(",", result.Select(r => r.Id)));
        return new(result.Select(r => r.Evidence).ToArray(), result.Select(r => r.Evidence.Evidence.Id).ToArray(), diagnostics);
    }

    public static SourceConditionRetentionResult Retain(RagContext context, string modelSelection, IReadOnlyList<AnswerClaim> validatedClaims, IReadOnlyList<string> requiredIds)
    {
        if (context.Kind != AnswerKind.Rdf || validatedClaims.Count == 0 || requiredIds.Count == 0) return new(modelSelection, []);
        using var json = EvidenceValidator.ParseJsonOutput(modelSelection);
        var rows = json.RootElement.GetProperty("claims").EnumerateArray().Select(r => r.Clone()).ToList();
        var additions = new List<SourceConditionRetentionRecord>();
        foreach (var id in requiredIds)
        {
            var item = context.Items.SingleOrDefault(i => i.Verified.Evidence.Id == id) ?? throw new QueryValidationException("LinkedRdfRuleNotInContext");
            // Existing 240-character/exact-span/3-claim contract remains unchanged.
            if (item.Passages.Count != 1 || item.Passages[0].Text != item.Verified.Evidence.Content || item.Passages[0].Text.Length > 240)
                throw new QueryValidationException("LinkedRdfRuleNotComplete");
            var passage = item.Passages[0];
            if (validatedClaims.Any(c => c.EvidenceId == id && c.Quote == passage.Text)) continue;
            if (rows.Count >= 3) throw new QueryValidationException("LinkedRdfRuleClaimLimit");
            rows.Add(JsonSerializer.SerializeToElement(new { evidenceId = id, passageId = passage.Id }));
            additions.Add(new(AnswerKind.Rdf, id, null, passage.Id, passage.Start, item.Verified.Evidence.Source.ProvisionId,
                item.Verified.SnapshotId, "ApprovedRdfQuestionRuleAndLinkedCondition", modelSelection));
        }
        return additions.Count == 0 ? new(modelSelection, []) : new(JsonSerializer.Serialize(new { claims = rows }), additions);
    }
}
