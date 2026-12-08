using System.Text.Json;
using System.Text.RegularExpressions;
using VDS.RDF;

namespace TxSemanticLab.App.Base.Knowledge;

// Source-bound review annotations only. This class validates/projects data; it does not
// calculate dates/days, decide applicability, grant approval, or execute exceptions.
internal static class AnnualReviewSemantics
{
    private static string S(JsonElement e,string key)=>StructuredRuleGraph.Text(e,key);
    private static string[] A(JsonElement e,string key)=>StructuredRuleGraph.Strings(e,key);
    private static void Check(bool value,string message)=>StructuredRuleGraph.Check(value,message);
    private static void Keys(JsonElement e,params string[] names)=>StructuredRuleGraph.Keys(e,names);
    internal static IEnumerable<string> References(JsonElement rule)
    {
        if(!rule.TryGetProperty("AnnualSemantics",out var m))return [];
        var refs=m.GetProperty("ScopedRelations").EnumerateArray().Select(x=>S(x,"TargetRuleId"));
        if(m.GetProperty("EntitlementGroup").ValueKind!=JsonValueKind.Null)refs=refs.Concat(A(m.GetProperty("EntitlementGroup"),"MemberRuleIds"));
        return refs.Where(x=>x!=S(rule,"RuleId"));
    }
    internal static void Validate(JsonElement[] rules)
    {
        var byId=rules.ToDictionary(r=>S(r,"RuleId"),StringComparer.Ordinal);
        foreach(var rule in rules)
        {
            if(!rule.TryGetProperty("AnnualSemantics",out var m))continue; // Keep older packages byte-compatible.
            Keys(m,"Version","DayValueMeaning","Periods","EntitlementGroup","ScopedRelations");
            Check(S(rule,"RuleType")=="AnnualLeaveRule"&&m.GetProperty("Version").GetInt32()==1,"Invalid annual review metadata version/type.");
            Check(!rule.GetProperty("Effect").TryGetProperty("Window",out _)&&A(rule,"OverridesRuleIds").Length==0,"Annual annotations cannot retain ambiguous Window or whole-Rule overrides.");
            var action=S(rule.GetProperty("Effect"),"Action");var meaning=S(m,"DayValueMeaning");
            var expected=action switch {"GrantBaseLeave"=>"BaseGrant","GrantPerCompleteMonth"=>"PerCompleteMonthGrant","AddToParagraphOneLeave"=>"SeniorityIncrement","CapIncludingSeniorityAddition"=>"TotalCap",_=>"None"};
            Check(meaning==expected&&rule.GetProperty("Effect").TryGetProperty("Days",out _)==(meaning!="None"),"Day value role does not match effect.");
            var sources=rule.GetProperty("SourceBindings").EnumerateArray().Select(b=>S(b,"BindingId")).ToHashSet();
            void Source(JsonElement owner){var ids=A(owner,"SourceBindingIds");Check(ids.Length>0&&ids.Distinct().Count()==ids.Length&&ids.All(sources.Contains),"Annual annotation source missing/duplicate.");}
            var periodIds=new HashSet<string>();
            foreach(var period in m.GetProperty("Periods").EnumerateArray())
            {
                Keys(period,"PeriodId","Role","Kind","Amount","Unit","Anchor","SourceBindingIds");Source(period);
                Check(Regex.IsMatch(S(period,"PeriodId"),"^[a-z0-9-]+$")&&periodIds.Add(S(period,"PeriodId")),"Invalid/duplicate period ID.");
                var role=action switch {"GrantBaseLeave"=>"AttendanceAssessment","GrantPerCompleteMonth"=>"MonthlyAccrual","AddToParagraphOneLeave"=>"SeniorityIncrementCycle","ExpireIfUnusedSubjectToExceptions" or "UseFirstServiceYearEndInsteadOfGeneralWindow"=>"LeaveExercise",_=>"None"};
                Check(S(period,"Role")==role&&role!="None","Wrong period role.");
                if(S(period,"Kind")=="Deadline")Check(action=="UseFirstServiceYearEndInsteadOfGeneralWindow"&&S(period,"Anchor")=="FirstServiceYearEnd"&&!period.TryGetProperty("Amount",out _)&&!period.TryGetProperty("Unit",out _),"Deadline is not a fresh duration.");
                else
                {
                    Check(S(period,"Kind")=="Duration"&&period.GetProperty("Amount").TryGetInt32(out var amount)&&amount>0,"Invalid period duration.");
                    var unit=role=="MonthlyAccrual"?"Month":"Year";
                    var anchor=role switch {"AttendanceAssessment"=>"AssessmentPeriodToConfirm","MonthlyAccrual"=>"AccrualMonthToConfirm","SeniorityIncrementCycle"=>"AfterFirstServiceYear",_=>"ExercisePeriodToConfirm"};
                    Check(action!="UseFirstServiceYearEndInsteadOfGeneralWindow"&&S(period,"Unit")==unit&&S(period,"Anchor")==anchor,"Period unit/anchor mismatch.");
                }
            }
            var hasPeriod=expected!="None"&&meaning!="TotalCap"||action is "ExpireIfUnusedSubjectToExceptions" or "UseFirstServiceYearEndInsteadOfGeneralWindow";
            Check(m.GetProperty("Periods").GetArrayLength()==(hasPeriod?1:0),"Missing/excess period annotation.");
            var group=m.GetProperty("EntitlementGroup");
            Check((group.ValueKind!=JsonValueKind.Null)==(action=="GrantPerCompleteMonth"),"Monthly branches need a shared entitlement group.");
            if(group.ValueKind!=JsonValueKind.Null)
            {
                Keys(group,"GroupId","MemberRuleIds","EligibilityCombination","AggregationPolicy","DeduplicationKey","SourceBindingIds");Source(group);
                var members=A(group,"MemberRuleIds");
                Check(Regex.IsMatch(S(group,"GroupId"),"^[a-z0-9-]+$")&&members.Length>=2&&members.Distinct().Count()==members.Length&&members.Contains(S(rule,"RuleId")),"Invalid entitlement membership.");
                Check(S(group,"EligibilityCombination")=="AnyOfInclusive"&&S(group,"AggregationPolicy")=="OncePerCompletedMonth"&&S(group,"DeduplicationKey")=="EmployeeAndAccrualMonth","Inclusive branches must not double-grant.");
                foreach(var id in members)
                {
                    Check(byId.ContainsKey(id),"Dangling entitlement member.");var other=byId[id];var otherGroup=other.GetProperty("AnnualSemantics").GetProperty("EntitlementGroup");
                    Check(S(other.GetProperty("Effect"),"Action")==action&&S(otherGroup,"GroupId")==S(group,"GroupId")&&A(otherGroup,"MemberRuleIds").Order().SequenceEqual(members.Order()),"Entitlement membership mismatch.");
                    Check(other.GetProperty("Effect").GetProperty("Days").GetInt32()==rule.GetProperty("Effect").GetProperty("Days").GetInt32(),"One entitlement cannot carry conflicting day amounts.");
                }
            }
            var requiredTargets=action switch {
                "AddToParagraphOneLeave"=>A(rule,"RequiresRuleIds"),
                "CapIncludingSeniorityAddition" or "MayChangeRequestedTime" or "DeemAttendanceForParagraphsOneAndTwo" or "DoNotApplyUnusedLeaveExpiryWhenEmployerAtFault"=>A(rule,"AppliesToRuleIds"),
                "UseFirstServiceYearEndInsteadOfGeneralWindow"=>A(rule,"LinkedRuleIds").Where(id=>byId.ContainsKey(id)&&S(byId[id].GetProperty("Effect"),"Action")=="ExpireIfUnusedSubjectToExceptions").ToArray(),_=>[]};
            var targets=m.GetProperty("ScopedRelations").EnumerateArray().Select(x=>S(x,"TargetRuleId")).ToArray();
            Check(targets.Length==targets.Distinct().Count()&&targets.Order().SequenceEqual(requiredTargets.Order()),"Missing/excess scoped effect target.");
            var relationIds=new HashSet<string>();
            foreach(var relation in m.GetProperty("ScopedRelations").EnumerateArray())
            {
                Keys(relation,"RelationId","TargetRuleId","TargetAspect","Treatment","Trigger","SourceBindingIds");Source(relation);
                Check(Regex.IsMatch(S(relation,"RelationId"),"^[a-z0-9-]+$")&&relationIds.Add(S(relation,"RelationId")),"Invalid/duplicate relation ID.");
                var target=S(relation,"TargetRuleId");Check(target!=S(rule,"RuleId")&&byId.ContainsKey(target),"Dangling/self scoped relation.");
                var targetAction=S(byId[target].GetProperty("Effect"),"Action");
                var expectedScope=(action,targetAction) switch {
                    ("AddToParagraphOneLeave","GrantBaseLeave")=>("TotalGrantedDays","AddToBaseGrant"),
                    ("CapIncludingSeniorityAddition","GrantBaseLeave" or "AddToParagraphOneLeave")=>("TotalGrantedDays","LimitTotalIncludingAddition"),
                    ("MayChangeRequestedTime","GrantAtRequestedTime")=>("RequestedTime","MayChangeWhenConditionsSatisfied"),
                    ("DeemAttendanceForParagraphsOneAndTwo","GrantBaseLeave")=>("AttendanceAssessment","CountPeriodAsAttendance"),
                    ("DeemAttendanceForParagraphsOneAndTwo","GrantPerCompleteMonth")=>("MonthlyCompleteness","CountPeriodAsAttendance"),
                    ("UseFirstServiceYearEndInsteadOfGeneralWindow","ExpireIfUnusedSubjectToExceptions")=>("ExerciseWindow","UseFirstServiceYearEnd"),
                    ("DoNotApplyUnusedLeaveExpiryWhenEmployerAtFault","ExpireIfUnusedSubjectToExceptions" or "UseFirstServiceYearEndInsteadOfGeneralWindow")=>("Expiry","DoNotExpireWhenConditionsSatisfied"),
                    _=>("Invalid","Invalid")};
                Check(S(relation,"TargetAspect")==expectedScope.Item1&&S(relation,"Treatment")==expectedScope.Item2&&expectedScope.Item1!="Invalid"&&S(relation,"Trigger")=="ConditionsSatisfied","Scope expansion or unconditional exception.");
            }
        }
    }
    internal static void Project(IGraph graph,string dataset,JsonElement rule)
    {
        if(!rule.TryGetProperty("AnnualSemantics",out var m))return;
        var id=S(rule,"RuleId");var root=StructuredRuleGraph.Node(dataset+"/"+id);
        void Link(INode owner,string key,INode value)=>graph.Assert(owner,StructuredRuleGraph.Term(key),value);
        void Text(INode owner,string key,JsonElement value)
        {
            var number=value.ValueKind==JsonValueKind.Number;Link(owner,key,graph.CreateLiteralNode(number?value.GetInt32().ToString(System.Globalization.CultureInfo.InvariantCulture):value.GetString()!,new Uri("http://www.w3.org/2001/XMLSchema#"+(number?"integer":"string"))));
        }
        void Type(INode owner,string type)=>graph.Assert(owner,new UriNode(new Uri(RdfVocabulary.RdfType)),StructuredRuleGraph.Term(type));
        void Sources(INode owner,JsonElement body){foreach(var binding in A(body,"SourceBindingIds"))Link(owner,"source",StructuredRuleGraph.Node(dataset+"/"+id+"/"+binding));}
        Text(root,"dayValueMeaning",m.GetProperty("DayValueMeaning"));
        foreach(var period in m.GetProperty("Periods").EnumerateArray())
        {
            var node=StructuredRuleGraph.Node(dataset+"/"+id+"/period/"+S(period,"PeriodId"));Type(node,"ReviewPeriod");Link(root,"reviewPeriod",node);
            foreach(var key in new[]{"PeriodId","Role","Kind","Amount","Unit","Anchor"})if(period.TryGetProperty(key,out var v))Text(node,key=="PeriodId"?"periodId":"period"+key,v);
            Sources(node,period);
        }
        var group=m.GetProperty("EntitlementGroup");
        if(group.ValueKind!=JsonValueKind.Null)
        {
            var node=StructuredRuleGraph.Node(dataset+"/entitlement/"+S(group,"GroupId"));Type(node,"SharedEntitlementGroup");Link(root,"entitlementGroup",node);
            foreach(var key in new[]{"GroupId","EligibilityCombination","AggregationPolicy","DeduplicationKey"})Text(node,char.ToLowerInvariant(key[0])+key[1..],group.GetProperty(key));
            foreach(var member in A(group,"MemberRuleIds"))Link(node,"memberRule",StructuredRuleGraph.Node(dataset+"/"+member));Sources(node,group);
        }
        foreach(var relation in m.GetProperty("ScopedRelations").EnumerateArray())
        {
            var node=StructuredRuleGraph.Node(dataset+"/"+id+"/scope/"+S(relation,"RelationId"));Type(node,"ScopedEffectRelation");Link(root,"scopedEffectRelation",node);
            foreach(var key in new[]{"RelationId","TargetAspect","Treatment","Trigger"})Text(node,char.ToLowerInvariant(key[0])+key[1..],relation.GetProperty(key));
            Link(node,"targetsRule",StructuredRuleGraph.Node(dataset+"/"+S(relation,"TargetRuleId")));Sources(node,relation);
        }
    }
}
