using System.Text.Json;
using System.Text.RegularExpressions;
using TxSemanticLab.Core.Models;

namespace TxSemanticLab.App.Base.Query;

// Select conditional, already approved summaries. This does not decide an employee's
// eligibility, calculate days, or turn a scoped exception into a whole-Rule override.
internal static class AnnualRuleSelection
{
    internal sealed record Rule(string Id, string Title, JsonElement Json, VerifiedEvidence Evidence)
    {
        internal string Action => Json.GetProperty("Effect").GetProperty("Action").GetString()!;
        internal string[] Refs(string key) => Json.GetProperty(key).EnumerateArray().Select(x => x.GetString()!).ToArray();
        internal bool Targets(string id, string aspect, string treatment) => Json.GetProperty("AnnualSemantics")
            .GetProperty("ScopedRelations").EnumerateArray().Any(x => x.GetProperty("TargetRuleId").GetString() == id &&
                x.GetProperty("TargetAspect").GetString() == aspect && x.GetProperty("Treatment").GetString() == treatment &&
                x.GetProperty("Trigger").GetString() == "ConditionsSatisfied");
    }

    internal static ApprovedRuleSelectionResult Select(string question, Rule[] rules, List<string> diagnostics)
    {
        ApprovedRuleSelectionResult Empty(string reason) => new([], [], diagnostics.Append(reason).ToArray());
        var q = DocumentQuestionAnalysis.Fold(question);
        bool Has(string pattern) => Regex.IsMatch(q, pattern);
        // Annual annotations and their source scope are part of the approval digest. Older
        // unsupported contracts must not acquire guessed relations at answer time.
        if (rules.Any(r => !r.Json.TryGetProperty("AnnualSemantics", out _))) return Empty("AnnualReviewMetadataRequired");
        if (!Has("연차|출근율|개근|휴가|휴업|출근.*인정|출근.*간주")) return Empty("NoApplicableApprovedAnnualRule");
        var selected = new List<Rule>(); var missing = false;
        Rule? One(IEnumerable<Rule> candidates)
        {
            var found = candidates.ToArray();
            if (found.Length != 1) { missing = true; return null; }
            if (selected.All(r => r.Id != found[0].Id)) selected.Add(found[0]);
            return found[0];
        }
        Rule? Action(string action) => One(rules.Where(r => r.Action == action));
        void FaultFor(Rule? target)
        {
            if (target is not null) One(rules.Where(r => r.Action == "DoNotApplyUnusedLeaveExpiryWhenEmployerAtFault" &&
                r.Targets(target.Id, "Expiry", "DoNotExpireWhenConditionsSatisfied")));
        }
        void BaseAndCap(Rule? increment)
        {
            if (increment is null) return;
            var basis = One(rules.Where(r => increment.Refs("RequiresRuleIds").Contains(r.Id) && r.Action == "GrantBaseLeave" &&
                increment.Targets(r.Id, "TotalGrantedDays", "AddToBaseGrant")));
            if (basis is not null) One(rules.Where(r => r.Action == "CapIncludingSeniorityAddition" &&
                r.Targets(increment.Id, "TotalGrantedDays", "LimitTotalIncludingAddition") &&
                r.Targets(basis.Id, "TotalGrantedDays", "LimitTotalIncludingAddition")));
        }
        var deadline = rules.SingleOrDefault(r => r.Action == "UseFirstServiceYearEndInsteadOfGeneralWindow");
        var firstYear = Has("입사.*미만|근속.*미만|근로.*미만|계속근로.*미만|1년미만|일년미만|첫해|신입");
        if (Has("업무상|산재|임신|출산|육아휴직") && Has("출근|인정|간주|산정"))
        {
            // Match the Rule's own approved summary, not the shared paragraph source
            // binding (which contains all three attendance cases).
            var terms = new List<string>();
            if (Has("업무상|산재")) terms.Add("업무상");
            if (Has("임신|출산")) terms.Add("임신");
            if (Has("육아휴직")) terms.Add("육아휴직");
            foreach (var term in terms) One(rules.Where(r => r.Action == "DeemAttendanceForParagraphsOneAndTwo" &&
                DocumentQuestionAnalysis.Fold(r.Evidence.Evidence.Content).Contains(term)));
        }
        else if (Has("소멸|사용기한|사용기간|행사기간|언제까지|못쓴|못사용|미사용|회사책임|귀책"))
        {
            var expiry = Action("ExpireIfUnusedSubjectToExceptions");
            if (expiry is not null) One(rules.Where(r => r.Action == "UseFirstServiceYearEndInsteadOfGeneralWindow" &&
                r.Targets(expiry.Id, "ExerciseWindow", "UseFirstServiceYearEnd")));
            FaultFor(expiry);
        }
        else if (Has("청구|신청.*시기|요청.*시기|휴가시기|사업운영|막대한지장"))
        {
            var requested = Action("GrantAtRequestedTime");
            if (requested is not null) One(rules.Where(r => r.Action == "MayChangeRequestedTime" &&
                r.Targets(requested.Id, "RequestedTime", "MayChangeWhenConditionsSatisfied")));
        }
        else if (Has("임금|급여|유급여부")) Action("PayOrdinaryOrAverageWageAsProvided");
        else if (Has("최대|상한|한도|가산|장기근속|근속.*이상|근속.*년"))
        {
            if (Has("최대|상한|한도")) Action("CapIncludingSeniorityAddition");
            BaseAndCap(Action("AddToParagraphOneLeave"));
        }
        else if (firstYear)
        {
            var monthly = One(rules.Where(r => r.Action == "GrantPerCompleteMonth" && deadline is not null && deadline.Refs("AppliesToRuleIds").Contains(r.Id)));
            if (monthly is not null) One(rules.Where(r => r == deadline && r.Refs("AppliesToRuleIds").Contains(monthly.Id)));
            FaultFor(deadline);
        }
        else if (Has("출근율") && Has("미만|부족|낮|못미"))
        {
            One(rules.Where(r => r.Action == "GrantPerCompleteMonth" && deadline is not null && !deadline.Refs("AppliesToRuleIds").Contains(r.Id)));
            var expiry = Action("ExpireIfUnusedSubjectToExceptions"); FaultFor(expiry);
        }
        else if (Has("월.*개근|매월|한달"))
        {
            selected.AddRange(rules.Where(r => r.Action == "GrantPerCompleteMonth"));
            // These are inclusive eligibility branches of one monthly entitlement, not
            // two grants. Preserve that distinction in diagnostics and conditional text.
            var groups = selected.Select(r => r.Json.GetProperty("AnnualSemantics").GetProperty("EntitlementGroup")).ToArray();
            if (groups.Length != 2 || groups.Any(g => g.ValueKind == JsonValueKind.Null ||
                g.GetProperty("AggregationPolicy").GetString() != "OncePerCompletedMonth") ||
                groups.Select(g => g.GetProperty("GroupId").GetString()).Distinct().Count() != 1) missing = true;
            diagnostics.Add("MonthlyEligibilityBranches:AnyOfInclusive;GrantOncePerEmployeeAndMonth;NoCalculationPerformed");
        }
        else if (Has("출근율|기본|며칠|일수"))
        {
            Action("GrantBaseLeave"); BaseAndCap(Action("AddToParagraphOneLeave"));
        }
        if (missing) return Empty("AnnualRequiredApprovedRelationMissingOrAmbiguous");
        if (selected.Count > 3) return Empty("ApplicableRuleSetExceedsContextLimit");
        diagnostics.Add(selected.Count == 0 ? "NoApplicableApprovedAnnualRule" : "ApprovedAnnualRelationSelection:" + string.Join(",", selected.Select(r => r.Id)));
        diagnostics.Add("ConditionalApprovedSummariesOnly:NoEligibilityOrCalendarInference");
        return new(selected.Select(r => r.Evidence).ToArray(), selected.Select(r => r.Evidence.Evidence.Id).ToArray(), diagnostics);
    }
}
