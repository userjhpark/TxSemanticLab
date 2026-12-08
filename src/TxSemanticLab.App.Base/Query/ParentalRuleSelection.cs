using System.Text.Json;
using System.Text.RegularExpressions;
using TxSemanticLab.Core.Models;

namespace TxSemanticLab.App.Base.Query;

// Select approved conditional summaries, never determine personal eligibility or dates.
// LinkedRuleIds are descriptive; unresolved applicability never becomes an executable edge.
internal static class ParentalRuleSelection
{
    internal sealed record Rule(string Id, JsonElement Json, VerifiedEvidence Evidence)
    {
        internal string Action => Json.GetProperty("Effect").GetProperty("Action").GetString()!;
        internal JsonElement Review => Json.GetProperty("ReviewAnnotations");
        internal bool Blocked => Review.GetProperty("ApplicabilityUnconfirmed").GetBoolean();
        internal string[] Linked => Json.GetProperty("LinkedRuleIds").EnumerateArray().Select(x=>x.GetString()!).ToArray();
        internal string[] Applies => Json.GetProperty("AppliesToRuleIds").EnumerateArray().Select(x=>x.GetString()!).ToArray();
    }
    internal static ApprovedRuleSelectionResult Select(string question, bool groundedArticle, Rule[] rules, List<string> diagnostics)
    {
        ApprovedRuleSelectionResult Empty(string reason) => new([],[],diagnostics.Append(reason).ToArray());
        var q=DocumentQuestionAnalysis.Fold(question);
        bool Has(string pattern)=>Regex.IsMatch(q,pattern);
        if(!groundedArticle&&!Has("육아휴직|모성|자녀양육"))return Empty("NoApplicableApprovedParentalRule");
        if(rules.Any(r=>!r.Json.TryGetProperty("ReviewAnnotations",out _)))return Empty("ParentalReviewRequired:MissingReviewAnnotations");
        if(Has("분할|나누|나눠|횟수|몇번|사용간격|회차|최소.*기간|사업.*계속|폐업|도산|경영상"))
            return Empty("ParentalReviewRequired:ApplicabilityUnconfirmed;AutomaticSelectionBlocked");
        var selected=new List<Rule>();var missing=false;
        Rule? One(IEnumerable<Rule> candidates)
        {
            var found=candidates.Where(r=>!r.Blocked).ToArray();
            if(found.Length!=1){missing=true;return null;}
            if(selected.All(r=>r.Id!=found[0].Id))selected.Add(found[0]);return found[0];
        }
        Rule? Action(string action)=>One(rules.Where(r=>r.Action==action));
        void TenureFor(IEnumerable<Rule> targets)
        {
            var ids=targets.Select(r=>r.Id).ToArray();
            One(rules.Where(r=>r.Action=="ExceptionToLeavePermissionDuty"&&ids.All(r.Applies.Contains)));
        }
        if(Has("복귀|복직|직무|같은업무|돌아가"))Action("ReturnToSameWorkOrSamePayJob");
        else if(Has("해고|불리한처우|불이익"))
        {
            Action("ProhibitDismissalOrDisadvantageBecauseOfLeave");Action("ProhibitDismissalDuringParentalLeave");
        }
        else if(Has("급여|증빙|서류|협조|고용보험"))Action("CooperateWithBenefitEvidence");
        else if(Has("입사|계속근로|근무.*개월|근속.*개월"))Action("ExceptionToLeavePermissionDuty");
        else if(Has("연장|한부모|중증|장애아동|부모.*각각|맞돌봄|[0-9]+년[0-9]+개월"))
        {
            var extension=rules.Where(r=>r.Action=="MayExtendParentalLeaveMaximum"&&!r.Blocked).ToArray();
            var subjects=new List<string>();if(Has("한부모"))subjects.Add("한부모");if(Has("중증|장애아동"))subjects.Add("중증");if(Has("각각|맞돌봄"))subjects.Add("각각");
            if(subjects.Count>0)
            {
                foreach(var term in subjects)One(extension.Where(r=>DocumentQuestionAnalysis.Fold(r.Json.GetProperty("Title").GetString()!).Contains(term)));
            }
            else
            {
                // The baseline's approved links declare the complete extension group.
                // Never present a retrieval subset as the complete list of cases.
                var basis=rules.Where(r=>!r.Blocked&&r.Action=="LimitOrdinaryParentalLeaveDuration").ToArray();
                if(basis.Length!=1||basis[0].Linked.Length==0||
                    !basis[0].Linked.ToHashSet(StringComparer.Ordinal).SetEquals(extension.Select(r=>r.Id)))
                    missing=true;
                else selected.AddRange(extension); // Preserve existing approved source order.
            }
            if(selected.Count==0)missing=true;
            // Keep only approved extension-to-baseline relations; do not invent a branch
            // from numbers in the question or copy conditions between extension subjects.
            if(selected.Any(r=>!r.Applies.Any(id=>rules.Any(b=>b.Id==id&&!b.Blocked&&b.Action=="LimitOrdinaryParentalLeaveDuration"))))missing=true;
        }
        else if(Has("임신|모성"))
        {
            var pregnancy=Action("AllowPregnancyProtectionLeave");if(pregnancy is not null)TenureFor([pregnancy]);
        }
        else if(Has("나이|연령|몇세|[0-9]+세|학년|입양"))
        {
            var age=Action("AllowChildcareLeaveByAge");var grade=Action("AllowChildcareLeaveByGrade");
            if(age is not null&&grade is not null)TenureFor([age,grade]);
        }
        else if(Has("대상|자격|양육"))
        {
            Action("AllowPregnancyProtectionLeave");Action("AllowChildcareLeaveByAge");Action("AllowChildcareLeaveByGrade");TenureFor(selected.ToArray());
        }
        else if(Has("근속|근로기간.*포함"))Action("IncludeParentalLeaveInServicePeriod");
        else if(Has("기간|얼마|언제까지"))Action("LimitOrdinaryParentalLeaveDuration");
        if(missing)return Empty("ParentalReviewRequired:ApprovedDependencyMissingOrAmbiguous");
        if(selected.Count>3)return Empty("ParentalReviewRequired:CompleteConditionalSetExceedsContextLimit");
        if(selected.Count==0)return Empty("NoApplicableApprovedParentalRule");
        diagnostics.Add("ApprovedParentalRelationSelection:"+string.Join(",",selected.Select(r=>r.Id)));
        diagnostics.Add("ConditionalApprovedSummariesOnly:NoPersonalEligibilityDateOrUnresolvedScopeInference");
        var evidence=selected.Select(r=>
        {
            var e=r.Evidence.Evidence;
            var unknown=r.Review.GetProperty("UnconfirmedItems").EnumerateArray().Select(x=>"RdfUnconfirmedReviewItem: "+r.Id+": "+x.GetProperty("Label").GetString()).ToArray();
            diagnostics.AddRange(unknown);
            return r.Evidence with {Evidence=new(e.Id,e.Content,e.Source,e.Warnings.Concat(unknown).Append("RdfConditionalSummaryOnly: no personal eligibility or date calculation.").ToArray(),e.RdfSource)};
        }).ToArray();
        return new(evidence,evidence.Select(e=>e.Evidence.Id).ToArray(),diagnostics);
    }
}
