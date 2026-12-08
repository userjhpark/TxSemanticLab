using System.Text.Json;
using System.Text.RegularExpressions;
using VDS.RDF;

namespace TxSemanticLab.App.Base.Knowledge;

// Human source-comparison notes are not an approval or an executable applicability rule.
internal static class ParentalReviewAnnotations
{
    private static string S(JsonElement e,string k)=>StructuredRuleGraph.Text(e,k);
    private static string[] A(JsonElement e,string k)=>StructuredRuleGraph.Strings(e,k);
    private static void Check(bool b,string reason)=>StructuredRuleGraph.Check(b,reason);
    internal static void Validate(JsonElement[] rules)
    {
        var blocked=rules.Where(r=>r.TryGetProperty("ReviewAnnotations",out var m)&&m.GetProperty("ApplicabilityUnconfirmed").GetBoolean()).Select(r=>S(r,"RuleId")).ToHashSet();
        foreach(var rule in rules)
        {
            Check(new[]{"AppliesToRuleIds","OverridesRuleIds"}.All(k=>!A(rule,k).Any(blocked.Contains)),"Cannot apply another rule to unknown scope.");
            if(!rule.TryGetProperty("ReviewAnnotations",out var m))continue;
            StructuredRuleGraph.Keys(m,"Version","OpinionId","ReviewStatus","InterpretationStatements","UnconfirmedItems","ApplicabilityUnconfirmed");
            Check(S(rule,"RuleType")=="ParentalLeaveRule"&&m.GetProperty("Version").GetInt32()==1&&S(m,"ReviewStatus")=="SourceComparedNotApproved","Invalid source comparison annotation.");
            Check(Regex.IsMatch(S(m,"OpinionId"),"^[a-z0-9-]+$")&&A(m,"InterpretationStatements").Length>0&&A(m,"InterpretationStatements").All(s=>!string.IsNullOrWhiteSpace(s)),"Missing source comparison statements.");
            var sources=rule.GetProperty("SourceBindings").EnumerateArray().Select(x=>S(x,"BindingId")).ToHashSet();var ids=new HashSet<string>();
            foreach(var item in m.GetProperty("UnconfirmedItems").EnumerateArray())
            {
                StructuredRuleGraph.Keys(item,"ItemId","Label","Status","SourceBindingIds");
                Check(Regex.IsMatch(S(item,"ItemId"),"^[a-z0-9-]+$")&&ids.Add(S(item,"ItemId"))&&S(item,"Status")=="Unconfirmed"&&!string.IsNullOrWhiteSpace(S(item,"Label")),"Invalid unresolved review item.");
                var refs=A(item,"SourceBindingIds");Check(refs.Length>0&&refs.Length==refs.Distinct().Count()&&refs.All(sources.Contains),"Unresolved item lacks source binding.");
            }
            if(m.GetProperty("ApplicabilityUnconfirmed").GetBoolean())
                Check(ids.Count>0&&new[]{"AppliesToRuleIds","OverridesRuleIds","RequiresRuleIds"}.All(k=>A(rule,k).Length==0),"Unknown scope cannot carry operative relations.");
            Check(new[]{"AppliesToRuleIds","OverridesRuleIds"}.All(k=>!A(rule,k).Any(blocked.Contains)),"Cannot apply another rule to unknown scope.");
        }
    }
    internal static void Project(IGraph graph,string dataset,JsonElement rule)
    {
        if(!rule.TryGetProperty("ReviewAnnotations",out var m))return;
        var id=S(rule,"RuleId");var root=StructuredRuleGraph.Node(dataset+"/"+id);var owner=StructuredRuleGraph.Node(dataset+"/"+id+"/source-comparison");
        void Link(INode s,string p,INode o)=>graph.Assert(s,StructuredRuleGraph.Term(p),o);
        void Type(INode s,string t)=>graph.Assert(s,new UriNode(new Uri(RdfVocabulary.RdfType)),StructuredRuleGraph.Term(t));
        void Literal(INode s,string p,JsonElement v)
        {
            var datatype=v.ValueKind==JsonValueKind.Number?"integer":v.ValueKind is JsonValueKind.True or JsonValueKind.False?"boolean":"string";
            var text=v.ValueKind==JsonValueKind.String?v.GetString()!:v.GetRawText();Link(s,p,graph.CreateLiteralNode(text,new Uri("http://www.w3.org/2001/XMLSchema#"+datatype)));
        }
        Type(owner,"SourceComparisonReview");Link(root,"sourceComparisonReview",owner);
        foreach(var (key,prop) in new[]{("OpinionId","opinionId"),("ReviewStatus","reviewStatus"),("ApplicabilityUnconfirmed","applicabilityUnconfirmed"),("Version","reviewAnnotationVersion")})Literal(owner,prop,m.GetProperty(key));
        foreach(var statement in m.GetProperty("InterpretationStatements").EnumerateArray())Literal(owner,"interpretationStatement",statement);
        foreach(var item in m.GetProperty("UnconfirmedItems").EnumerateArray())
        {
            var child=StructuredRuleGraph.Node(dataset+"/"+id+"/unconfirmed/"+S(item,"ItemId"));Type(child,"UnconfirmedReviewItem");Link(owner,"unconfirmedItem",child);
            foreach(var (key,prop) in new[]{("ItemId","itemId"),("Label","itemLabel"),("Status","resolutionStatus")})Literal(child,prop,item.GetProperty(key));
            foreach(var source in A(item,"SourceBindingIds"))Link(child,"source",StructuredRuleGraph.Node(dataset+"/"+id+"/"+source));
        }
    }
}
