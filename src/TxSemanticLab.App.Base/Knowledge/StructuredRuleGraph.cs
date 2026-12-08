using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.Core.Models;
using VDS.RDF;
using VDS.RDF.Writing;

namespace TxSemanticLab.App.Base.Knowledge;

/// <summary>Deterministic structured JSON projection; parsed TTL must match it exactly.</summary>
internal static class StructuredRuleGraph
{
    internal const string Namespace = "urn:txsemanticlab:review:condition:v1:";
    private static readonly HashSet<string> Types = ["LeaveDaysRule", "ApplicationRule", "TimingPrincipleRule", "StartChoiceRule", "StartExceptionRule", "AnnualLeaveRule", "ParentalLeaveRule"];
    private static readonly HashSet<string> Effects = ["Days", "Unit", "Paid", "Window", "Continuous", "IncludeEventDay", "StartOffsetDays", "StartChoiceOffsetsDays", "Action"];
    internal static IUriNode Term(string name) => new UriNode(new Uri(Namespace + name));
    internal static IUriNode Node(string value) => new UriNode(new Uri("urn:txsemanticlab:review:node:" + DocumentHash.Bytes(Encoding.UTF8.GetBytes(value))));
    internal static string Text(JsonElement node, string key) => node.GetProperty(key).GetString() ?? throw new InvalidDataException("Missing string: " + key);
    internal static string[] Strings(JsonElement node, string key) => node.GetProperty(key).EnumerateArray().Select(v => v.GetString() ?? throw new InvalidDataException(key)).ToArray();
    internal static void Keys(JsonElement node, params string[] allowed)
    {
        var names = node.EnumerateObject().Select(p => p.Name).ToArray();
        if (names.Distinct(StringComparer.Ordinal).Count() != names.Length || names.Except(allowed, StringComparer.Ordinal).Any())
            throw new InvalidDataException("Duplicate or unsupported structured fields.");
    }
    internal static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidDataException(message);
    }
    internal static IGraph Build(string dataset, JsonElement rule, DocumentSnapshot snapshot)
    {
        Keys(rule, "RuleId", "Title", "RuleType", "Modality", "Status", "Summary", "SourceBindings", "Conditions", "Effect", "EffectSourceBindingIds", "LinkedRuleIds", "RequiresRuleIds", "AppliesToRuleIds", "OverridesRuleIds", "HumanChecks", "AlternativeSemantics", "EffectSemantics", "EffectQualifications", "AnnualSemantics", "ReviewAnnotations");
        var id = Text(rule, "RuleId");
        Check(Regex.IsMatch(id, "^[a-z0-9-]+$"), "Invalid Rule ID.");
        Check(Text(rule, "Status") == "Pending", "Input cannot grant approval.");
        var type = Text(rule, "RuleType"); var modality = Text(rule, "Modality");
        Check(Types.Contains(type), "Unsupported Rule type.");
        Check(new[] { "Grant", "Required", "Principle", "PermittedChoice", "MandatoryStart" }.Contains(modality), "Unsupported modality.");
        var semantics = Text(rule, "EffectSemantics");
        Check(semantics is "AsStated" or "DefeasiblePrinciple", "Unsupported effect semantics.");
        var graph = new Graph(); var root = Node(dataset + "/" + id);
        var bindings = new Dictionary<string, INode>(StringComparer.Ordinal);
        void Triple(INode subject, string property, INode value) => graph.Assert(subject, Term(property), value);
        void Literal(INode subject, string property, object value)
        {
            var datatype = value is bool ? "boolean" : value is int ? "integer" : "string";
            var text = value is bool b ? (b ? "true" : "false") : Convert.ToString(value, CultureInfo.InvariantCulture)!;
            Triple(subject, property, graph.CreateLiteralNode(text, new Uri("http://www.w3.org/2001/XMLSchema#" + datatype)));
        }
        void Type(INode subject, string name) => graph.Assert(subject, new UriNode(new Uri(RdfVocabulary.RdfType)), Term(name));
        void LinkSources(INode subject, JsonElement owner, string property)
        {
            var refs = Strings(owner, property); Check(refs.Length > 0 && refs.Distinct().Count() == refs.Length, "Missing/duplicate source binding.");
            foreach (var source in refs) Triple(subject, "source", bindings[source]);
        }
        Type(root, type); Literal(root, "ruleId", id); Literal(root, "summary", Text(rule, "Summary")); Literal(root, "status", "Pending");
        Literal(root, "modality", modality); Literal(root, "requiredSemantics", "AllOf"); Literal(root, "effectSemantics", semantics);
        if (rule.TryGetProperty("AlternativeSemantics", out var alternative))
        { Check(alternative.GetString() == "OneOf", "Invalid choice semantics."); Literal(root, "alternativeSemantics", "OneOf"); }
        foreach (var binding in rule.GetProperty("SourceBindings").EnumerateArray())
        {
            Keys(binding, "BindingId", "ProvisionId", "Quote");
            var bindingId = Text(binding, "BindingId"); var source = Node(dataset + "/" + id + "/" + bindingId);
            Check(bindings.TryAdd(bindingId, source), "Duplicate source binding.");
            var chunk = snapshot.Chunks.Single(c => c.ProvisionId == Text(binding, "ProvisionId"));
            var quote = Text(binding, "Quote"); var start = chunk.Content.IndexOf(quote, StringComparison.Ordinal);
            Check(quote.Length > 0 && start >= 0 && DocumentHash.Text(chunk.Content) == chunk.ContentHash, "Source quote/hash mismatch.");
            Type(source, "SourceSpan"); Triple(root, "source", source);
            foreach (var pair in new (string Key, object Value)[] {
                ("bindingId",bindingId),("documentId",snapshot.DocumentId),("snapshotId",snapshot.SnapshotId),("revision",snapshot.Revision),
                ("fileName",snapshot.FileName),("fileSha256",snapshot.FileSha256),("provisionId",chunk.ProvisionId),("chunkId",chunk.ChunkId),
                ("contentHash",chunk.ContentHash),("pageStart",chunk.PageStart),("pageEnd",chunk.PageEnd),("quote",quote),
                ("sourceStart",chunk.Content[..start].EnumerateRunes().Count()) }) Literal(source, pair.Key, pair.Value);
        }
        Check(bindings.Count > 0, "No source bindings.");
        var conditionIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var condition in rule.GetProperty("Conditions").EnumerateArray())
        {
            Keys(condition, "ConditionId", "Label", "SourceBindingIds", "Kind", "StartOffsetDays");
            var conditionId = Text(condition, "ConditionId"); var kind = Text(condition, "Kind");
            Check(conditionIds.Add(conditionId) && Regex.IsMatch(conditionId,"^[a-z0-9-]+$") && kind is "RequiredCondition" or "AlternativeCondition", "Invalid condition.");
            if (kind == "AlternativeCondition") Check(rule.GetProperty("AlternativeSemantics").GetString() == "OneOf", "Choice semantics missing.");
            var node = Node(dataset + "/" + id + "/condition/" + conditionId); Type(node, kind);
            Triple(root, kind == "RequiredCondition" ? "requiresCondition" : "hasAlternativeCondition", node); Literal(node, "label", Text(condition,"Label"));
            if (condition.TryGetProperty("StartOffsetDays", out var offset)) Literal(node, "startOffsetDays", offset.GetInt32());
            LinkSources(node, condition, "SourceBindingIds");
        }
        var effect = Node(dataset + "/" + id + "/effect"); Triple(root, "effect", effect); Type(effect,"Effect");
        Keys(rule.GetProperty("Effect"), Effects.ToArray());
        foreach (var property in rule.GetProperty("Effect").EnumerateObject())
        {
            Check(Effects.Contains(property.Name), "Unsupported effect.");
            foreach (var value in property.Value.ValueKind == JsonValueKind.Array ? property.Value.EnumerateArray().ToArray() : [property.Value])
            {
                object literal = value.ValueKind switch { JsonValueKind.String => value.GetString()!, JsonValueKind.Number => value.GetInt32(), JsonValueKind.True => true, JsonValueKind.False => false, _ => throw new InvalidDataException("Invalid effect value.") };
                Literal(effect, char.ToLowerInvariant(property.Name[0]) + property.Name[1..], literal);
            }
        }
        LinkSources(effect, rule, "EffectSourceBindingIds");
        var qualificationIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var q in rule.GetProperty("EffectQualifications").EnumerateArray())
        {
            Keys(q, "QualificationId", "EffectProperty", "QualifyingRuleId", "Trigger", "Treatment", "AppliesToRuleIds", "PreservedEffectProperties", "SourceBindingIds", "Basis", "StartOffsetDays");
            Check(type == "TimingPrincipleRule" && modality == "Principle" && semantics == "DefeasiblePrinciple", "Qualification must belong to a principle.");
            var qualificationId = Text(q,"QualificationId");
            Check(qualificationIds.Add(qualificationId) && Regex.IsMatch(qualificationId,"^[a-z0-9-]+$"), "Duplicate/invalid qualification.");
            Check(Text(q,"EffectProperty") == "IncludeEventDay" && Text(q,"Treatment") == "NotRequiredWhenTriggered" && Text(q,"Basis") == "HumanConfirmedInterpretation", "Invalid qualified effect.");
            Check(rule.GetProperty("Effect").GetProperty("IncludeEventDay").GetBoolean() && rule.GetProperty("Effect").GetProperty("Continuous").GetBoolean() && Strings(q,"PreservedEffectProperties").SequenceEqual(["Continuous"]), "Continuity principle must be preserved.");
            var node = Node(dataset + "/" + id + "/qualification/" + qualificationId); Type(node,"EffectQualification"); Triple(root,"effectQualification",node);
            Literal(node,"qualificationId",qualificationId); Triple(node,"effectProperty",Term("includeEventDay")); Triple(node,"qualifyingRule",Node(dataset+"/"+Text(q,"QualifyingRuleId")));
            foreach (var key in new[] { "Trigger", "Treatment", "Basis" }) Literal(node,char.ToLowerInvariant(key[0])+key[1..],Text(q,key));
            if (Text(q,"Trigger") == "SelectedStartOffsetDays") { Check(q.GetProperty("StartOffsetDays").GetInt32() == 1,"Invalid next-day trigger."); Literal(node,"selectedStartOffsetDays",1); }
            else Check(Text(q,"Trigger") == "QualifyingRuleConditionsSatisfied", "Invalid trigger.");
            foreach (var target in Strings(q,"AppliesToRuleIds")) Triple(node,"appliesToRule",Node(dataset+"/"+target));
            Triple(node,"preservesEffectProperty",Term("continuous")); LinkSources(node,q,"SourceBindingIds");
        }
        foreach (var (key,property) in new[] { ("LinkedRuleIds","linkedRule"),("RequiresRuleIds","requiresRule"),("AppliesToRuleIds","appliesToRule"),("OverridesRuleIds","overridesRule") })
            foreach (var target in Strings(rule,key)) Triple(root,property,Node(dataset+"/"+target));
        AnnualReviewSemantics.Project(graph,dataset,rule);
        ParentalReviewAnnotations.Project(graph,dataset,rule);
        return graph;
    }
    internal static string Save(IGraph graph)
    {
        using var writer = new System.IO.StringWriter(CultureInfo.InvariantCulture); new CompressingTurtleWriter().Save(graph,writer); return writer.ToString();
    }
    internal static void ValidateRelations(JsonElement[] rules)
    {
        AnnualReviewSemantics.Validate(rules);
        ParentalReviewAnnotations.Validate(rules);
        var byId = rules.ToDictionary(r=>Text(r,"RuleId"),StringComparer.Ordinal);
        foreach (var rule in rules)
        {
            var id = Text(rule,"RuleId");
            foreach (var key in new[] { "LinkedRuleIds","RequiresRuleIds","AppliesToRuleIds","OverridesRuleIds" })
                foreach(var target in Strings(rule,key)) Check(target != id && byId.ContainsKey(target),"Dangling/self Rule reference.");
            foreach(var q in rule.GetProperty("EffectQualifications").EnumerateArray())
            {
                var special = byId[Text(q,"QualifyingRuleId")];
                Check(Text(special,"RuleId") != id,"Self qualification.");
                var scope = Strings(q,"AppliesToRuleIds");
                Check(scope.Length>0 && scope.Distinct().Count()==scope.Length && scope.Order().SequenceEqual(Strings(special,"AppliesToRuleIds").Order()) && scope.All(x=>Strings(rule,"AppliesToRuleIds").Contains(x)),"Qualification scope mismatch.");
                if(Text(q,"Trigger")=="SelectedStartOffsetDays") Check(Text(special,"RuleType")=="StartChoiceRule" && special.GetProperty("Effect").GetProperty("StartChoiceOffsetsDays").EnumerateArray().Any(v=>v.GetInt32()==1),"Choice trigger mismatch.");
                else Check(Text(special,"RuleType")=="StartExceptionRule" && Text(special,"Modality")=="MandatoryStart" && special.GetProperty("Effect").GetProperty("StartOffsetDays").GetInt32()==1,"Exception trigger mismatch.");
            }
        }
    }
    internal static string[] References(JsonElement rule) => new[] { "LinkedRuleIds","RequiresRuleIds","AppliesToRuleIds","OverridesRuleIds" }.SelectMany(key=>Strings(rule,key))
        .Concat(rule.GetProperty("EffectQualifications").EnumerateArray().SelectMany(q=>Strings(q,"AppliesToRuleIds").Append(Text(q,"QualifyingRuleId")) )).Concat(AnnualReviewSemantics.References(rule)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
}
