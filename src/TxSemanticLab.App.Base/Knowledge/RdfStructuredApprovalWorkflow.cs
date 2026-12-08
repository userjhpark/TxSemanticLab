using TxSemanticLab.Core.Models;

namespace TxSemanticLab.App.Base.Knowledge;

public sealed partial class RdfApprovalWorkflow
{
    public Task<RdfWorkflowSnapshot> ImportStructuredCandidatesAsync(string datasetId, string packageDirectory,
        string actor, string reason, CancellationToken token = default) => Task.Run(() =>
    {
        Actor(actor,reason);
        var candidates = StructuredReviewContract.Load(datasetId,packageDirectory,documents,token);
        return Run(datasetId,state =>
        {
            if(candidates.Any(c=>state.Candidates.Any(old=>old.Draft.RuleId==c.Draft.RuleId)))
                throw Error("CandidateExists","기존 상세 후보는 최신 세대를 지정해 갱신하세요.");
            foreach(var c in candidates)
            {
                ValidateDraft(datasetId,c.Draft,token); StructuredReviewContract.ValidateLive(c.Structured!,documents,token);
                state=Append(state,null,c,"StructuredImported",actor,reason);
            }
            return state;
        },token);
    },token);

    public Task<RdfWorkflowSnapshot> RefreshStructuredPackageAsync(string datasetId, string expectedGeneration,
        string packageDirectory, string actor, string reason, CancellationToken token = default) => Task.Run(() =>
    {
        Actor(actor,reason);
        var replacements=StructuredReviewContract.Load(datasetId,packageDirectory,documents,token);
        return Run(datasetId,state =>
        {
            if(state.GenerationId!=expectedGeneration) throw Error("VersionConflict","최신 검토 세대를 다시 확인하세요.");
            var current=state.Candidates.Where(c=>c.Structured is not null).ToArray();
            if(!current.Select(c=>c.Draft.RuleId).Order().SequenceEqual(replacements.Select(c=>c.Draft.RuleId).Order()))
                throw Error("StructuredRuleSetChanged","갱신은 동일 Rule 집합이어야 합니다. 새 집합은 별도 데이터셋으로 검토하세요.");
            foreach(var replacement in replacements)
            {
                var previous=Find(state,replacement.Draft.RuleId);
                ValidateDraft(datasetId,replacement.Draft,token); StructuredReviewContract.ValidateLive(replacement.Structured!,documents,token);
                state=Append(state,previous,replacement with {Version=previous.Version+1},"StructuredEdited",actor,reason);
            }
            return state;
        },token);
    },token);
}
