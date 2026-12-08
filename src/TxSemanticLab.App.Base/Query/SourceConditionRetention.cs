using System.Text.Json;
using System.Text.RegularExpressions;
using TxSemanticLab.Core.Models;

namespace TxSemanticLab.App.Base.Query;

public sealed record SourceConditionRetentionRecord(AnswerKind Kind, string EvidenceId, string? ParentPassageId,
    string RequiredPassageId, int SourceStart, string ProvisionId, string SnapshotId, string Reason, string ModelSelection);
public sealed record SourceConditionRetentionResult(string Selection, IReadOnlyList<SourceConditionRetentionRecord> Additions);

// Retain source dependencies only after the model's own selection passes the existing validator.
public static class SourceConditionRetention
{
    public static SourceConditionRetentionResult Apply(string question,RagContext context,string modelSelection,IReadOnlyList<AnswerClaim> validatedClaims)
    {
        var death=Regex.IsMatch(question,"사망|돌아가|별세");
        var annual=AnnualLeaveSourceDependencies.IsLimitQuestion(question);
        if(context.Kind!=AnswerKind.Pdf||context.AllowHeadingOnly||validatedClaims.Count==0||!death&&!annual)return new(modelSelection,[]);
        using var json=EvidenceValidator.ParseJsonOutput(modelSelection);
        var rows=json.RootElement.GetProperty("claims").EnumerateArray().Select(r=>r.Clone()).ToList();
        var additions=new List<SourceConditionRetentionRecord>();
        var covered=validatedClaims.Select(c=>(c.EvidenceId,c.Quote)).ToHashSet();
        foreach(var item in context.Items)
        {
            var original=item.Verified.Evidence;
            if(original.RdfSource is not null||!SourcePassageSelector.IsHeadingOnly(original.Content.Split('\n')[0]))continue;
            var blocks=SourcePassageSelector.Blocks(original.Content);
            void Add((int Start,string Text) required,AnswerClaim parent,string reason)
            {
                if(covered.Contains((original.Id,required.Text)))return;
                if(required.Text.Length>240)throw new QueryValidationException("LinkedSourceConditionTooLong");
                var passage=item.Passages.SingleOrDefault(p=>p.Start==required.Start&&p.Text==required.Text)
                    ??throw new QueryValidationException("LinkedSourceConditionNotInContext");
                if(rows.Count>=3)throw new QueryValidationException("LinkedSourceConditionClaimLimit");
                rows.Add(JsonSerializer.SerializeToElement(new{evidenceId=original.Id,passageId=passage.Id}));
                covered.Add((original.Id,required.Text));
                string? parentId=null;
                foreach(var row in json.RootElement.GetProperty("claims").EnumerateArray())
                    if(row.GetProperty("evidenceId").GetString()==original.Id&&row.TryGetProperty("passageId",out var id)&&item.Passages.Any(p=>p.Id==id.GetString()&&p.Text==parent.Quote))
                    {parentId=id.GetString();break;}
                additions.Add(new(context.Kind,original.Id,parentId,passage.Id,passage.Start,original.Source.ProvisionId,item.Verified.SnapshotId,reason,modelSelection));
            }
            if(death&&Regex.IsMatch(original.Content,@"경조\s*휴가"))
            {
                bool Timing(string text)
                {
                    var folded=Regex.Replace(text,@"\s+","");
                    return Regex.IsMatch(folded,@"^[①-⑳]사망으로인한(?:경조)?휴가는")&&Regex.IsMatch(folded,"발생한날|발생일")&&Regex.IsMatch(folded,"다음날|익일")&&Regex.IsMatch(folded,"사용|실시|시작");
                }
                var parents=validatedClaims.Where(c=>c.EvidenceId==original.Id&&!Timing(c.Quote)&&c.Quote.Contains("사망",StringComparison.Ordinal)&&Regex.IsMatch(c.Quote,@"휴가|\d+\s*일")).ToArray();
                if(parents.Length>0)
                {
                    var temporal=blocks.Where(b=>Timing(b.Text)).ToArray();
                    if(temporal.Length>1)throw new QueryValidationException("AmbiguousLinkedSourceCondition");
                    if(temporal.Length==1)Add(temporal[0],parents[0],"SameArticleDeathLeaveStartCondition");
                }
            }
            if(annual&&Regex.IsMatch(original.Content.Split('\n')[0],@"연차\s*유급\s*휴가"))
            {
                var parent=validatedClaims.FirstOrDefault(c=>c.EvidenceId==original.Id&&AnnualLeaveSourceDependencies.IsCap(c.Quote));
                if(parent is not null)
                {
                    var bundle=AnnualLeaveSourceDependencies.Resolve(original.Content)??throw new QueryValidationException("AmbiguousAnnualLeaveSourceConditions");
                    Add(bundle.Basic,parent,"AnnualLeaveCapReferencedBasicCondition");
                    Add(bundle.Monthly,parent,"AnnualLeaveAlternativeMonthlyBranch");
                }
            }
        }
        return additions.Count==0?new(modelSelection,[]):new(JsonSerializer.Serialize(new{claims=rows}),additions.AsReadOnly());
    }
}
