using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.App.Base.Query;
using TxSemanticLab.Core.Models;

namespace TxSemanticLab.App.Base.Knowledge;

public sealed record ApprovedReadSource(string DatasetId,string WorkflowPath);
public sealed record ApprovedReadManifest(int SchemaVersion,string GroupId,string DocumentId,ApprovedReadSource[] Sources);
public sealed record ApprovedDatasetBinding(string DatasetId,string GenerationId,int ApprovedRules);

// A read-only query group, never an approval dataset or a merged TTL generation.
public sealed class ApprovedRdfReadScope : IRdfQueryService
{
    private readonly RdfApprovalWorkflow fallback;
    private readonly IReadOnlyDictionary<string,RdfApprovalWorkflow> sources;
    public string? GroupId { get; }
    public string? DocumentId { get; }
    public ApprovedRdfReadScope(RdfApprovalWorkflow fallback,string? groupId=null,string? documentId=null,
        IReadOnlyDictionary<string,RdfApprovalWorkflow>? sources=null)
    {
        this.fallback=fallback;GroupId=groupId;DocumentId=documentId;
        this.sources=sources is null?new Dictionary<string,RdfApprovalWorkflow>():new Dictionary<string,RdfApprovalWorkflow>(sources,StringComparer.Ordinal);
        if(groupId is not null&&(string.IsNullOrWhiteSpace(groupId)||string.IsNullOrWhiteSpace(documentId)||this.sources.Count is <2 or >16||this.sources.ContainsKey(groupId)))
            throw new ArgumentException("Invalid approved read group.");
    }
    public static ApprovedRdfReadScope Load(RdfApprovalWorkflow fallback,IDocumentRegistry documents,string? path)
    {
        if(path is null)return new(fallback);
        path=Path.GetFullPath(path);if(path.StartsWith(@"\\",StringComparison.Ordinal))throw new ArgumentException("Local read manifest required.");
        var m=JsonSerializer.Deserialize<ApprovedReadManifest>(File.ReadAllText(path),new JsonSerializerOptions{UnmappedMemberHandling=JsonUnmappedMemberHandling.Disallow})
            ??throw new ArgumentException("Missing read group.");
        if(m.SchemaVersion!=1||m.Sources is null||m.Sources.Any(s=>string.IsNullOrWhiteSpace(s.DatasetId)||!Path.IsPathFullyQualified(s.WorkflowPath)||!Directory.Exists(s.WorkflowPath)))throw new ArgumentException("Invalid local read sources.");
        return new(fallback,m.GroupId,m.DocumentId,m.Sources.ToDictionary(s=>s.DatasetId,s=>new RdfApprovalWorkflow(s.WorkflowPath,documents),StringComparer.Ordinal));
    }
    public bool IsGroup(QueryScope scope)=>GroupId is not null&&scope.DatasetId==GroupId;
    public IReadOnlyList<string> DatasetIds(QueryScope scope)
    {
        if(!IsGroup(scope))return [scope.DatasetId];
        if(scope.DocumentId!=DocumentId)throw new QueryValidationException("ReadGroupDocumentMismatch");
        return sources.Keys.Order(StringComparer.Ordinal).ToArray();
    }
    public RdfApprovalWorkflow Resolve(QueryScope scope,string datasetId)
    {
        if(!DatasetIds(scope).Contains(datasetId,StringComparer.Ordinal))throw new QueryValidationException("RdfOutsideApprovedReadScope");
        return sources.TryGetValue(datasetId,out var wf)?wf:fallback;
    }
    public async Task<IReadOnlyList<RdfWorkflowSnapshot>> StatesAsync(QueryScope scope,CancellationToken token=default)
    {
        var result=new List<RdfWorkflowSnapshot>();
        foreach(var id in DatasetIds(scope))result.Add(await Resolve(scope,id).GetStateAsync(id,token).ConfigureAwait(false));
        return result;
    }
    public async Task<string> FingerprintAsync(QueryScope scope,CancellationToken token=default)
    {
        var states=await StatesAsync(scope,token).ConfigureAwait(false);
        return !IsGroup(scope)?states.Single().GenerationId:"read-group-sha256:"+DocumentHash.Bytes(Encoding.UTF8.GetBytes(string.Join("\n",states.Select(s=>s.DatasetId+"="+s.GenerationId))));
    }
    public static DatasetStatus Status(IReadOnlyList<RdfWorkflowSnapshot> states)=>states.Count==1?states[0].Status:
        states.Any(s=>s.Status==DatasetStatus.Error)?DatasetStatus.Error:states.Any(s=>s.Status==DatasetStatus.Outdated)?DatasetStatus.Outdated:
        states.All(s=>s.Status==DatasetStatus.Ready)?DatasetStatus.Ready:states.All(s=>s.Status==DatasetStatus.NotBuilt)?DatasetStatus.NotBuilt:DatasetStatus.Partial;
    private QueryScope RequestScope(RdfQueryRequest request)
    {
        DiagnosticRdfQueryService.CreateQuery(request); // Preserve existing template/slot validation, including rules-by-id.
        return new(request.Slots["datasetId"],request.Slots.TryGetValue("documentId",out var doc)?doc:DocumentId??"read-by-id");
    }
    private IReadOnlyList<RdfQueryRequest> Requests(RdfQueryRequest request)
    {
        var scope=RequestScope(request);
        return DatasetIds(scope).Select(id=>new RdfQueryRequest(request.TemplateId,request.Slots.ToDictionary(p=>p.Key,p=>p.Key=="datasetId"?id:p.Value,StringComparer.Ordinal))).ToArray();
    }
    public async Task<IReadOnlyList<Evidence>> QueryAsync(RdfQueryRequest request,CancellationToken cancellationToken=default)
    {
        using var performance = TxSemanticLab.App.Base.Query.QueryPerformanceTrace.Start("Rdf.QueryGroup");
        var scope=RequestScope(request);var rows=new List<Evidence>();
        foreach(var q in Requests(request))
        foreach(var e in await new ApprovedRdfQueryService(Resolve(scope,q.Slots["datasetId"])).QueryAsync(q,cancellationToken).ConfigureAwait(false))
        {
            if(IsGroup(scope)&&e.Source.DocumentId!=DocumentId)continue;
            rows.Add(new("R"+(rows.Count+1).ToString("D2"),e.Content,e.Source,e.Warnings,e.RdfSource));
        }
        return rows;
    }
    public RdfQueryTrace Trace(RdfQueryRequest request,bool executed)
    {
        var children=Requests(request).Select(q=>new RdfQueryTrace(q.TemplateId,q.Slots,DiagnosticRdfQueryService.CreateQuery(q).Query.ToString(),executed)).ToArray();
        if(children.Length==1)return children[0];
        return new("approved-read-group-v1",request.Slots,string.Join("\n\n",children.Select(c=>"# dataset: "+c.Slots["datasetId"]+"\n"+c.Sparql)),executed){SourceQueries=children};
    }
    public async Task<ApprovedRuleSelectionResult> SelectAsync(string question,DocumentSnapshot document,QueryScope scope,IReadOnlyList<VerifiedEvidence> validated,CancellationToken token)
    {
        var states=await StatesAsync(scope,token).ConfigureAwait(false);
        if(!IsGroup(scope))return ApprovedRuleSelection.Select(question,document,states.Single(),validated);
        var selections=states.Select(state=>ApprovedRuleSelection.Select(question,document,state,validated.Where(v=>v.Evidence.RdfSource!.DatasetId==state.DatasetId).ToArray())).ToArray();
        var items=selections.SelectMany(s=>s.Items).ToArray();var diagnostics=selections.SelectMany(s=>s.Diagnostics).ToList();
        if(items.Length>3)return new([],[],diagnostics.Append("ReadGroupReviewRequired:ApplicableRuleSetExceedsContextLimit").ToArray());
        if(selections.Any(s=>s.Diagnostics.Any(d=>d.StartsWith("ParentalReviewRequired:",StringComparison.Ordinal))))return new([],[],diagnostics);
        return new(items,selections.SelectMany(s=>s.RequiredEvidenceIds).ToArray(),diagnostics);
    }
    public async Task<IReadOnlyList<RdfFactSummary>> BuildFactsAsync(IReadOnlyList<AnswerClaim> claims,IReadOnlyList<VerifiedEvidence> adopted,QueryScope scope,DocumentSnapshot document,CancellationToken token)
    {
        var facts=new List<RdfFactSummary>();
        foreach(var group in adopted.GroupBy(v=>v.Evidence.RdfSource!.DatasetId))
        {
            var state=await Resolve(scope,group.Key).GetStateAsync(group.Key,token).ConfigureAwait(false);var ids=group.Select(v=>v.Evidence.Id).ToHashSet(StringComparer.Ordinal);
            facts.AddRange(RdfFactSummaryBuilder.Build(claims.Where(c=>ids.Contains(c.EvidenceId)).ToArray(),group.ToArray(),state,document));
        }
        return claims.Where(c=>facts.Any(f=>f.EvidenceId==c.EvidenceId)).Select(c=>facts.Single(f=>f.EvidenceId==c.EvidenceId)).ToArray();
    }
}
