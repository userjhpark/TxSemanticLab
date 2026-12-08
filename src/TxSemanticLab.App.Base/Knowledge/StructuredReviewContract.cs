using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.Core.Models;
using VDS.RDF;

namespace TxSemanticLab.App.Base.Knowledge;

internal static class StructuredReviewContract
{
    internal static readonly string[] FileNames = ["candidates.json", "structured-candidates.json", "candidate-facts.ttl", "schema.ttl", "source-snapshot.json", "source.pdf"];
    private static readonly JsonSerializerOptions Strict = new() { UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
    internal static string SnapshotDigest(DocumentSnapshot snapshot) => DocumentHash.Bytes(JsonSerializer.SerializeToUtf8Bytes(snapshot));
    internal static IReadOnlyList<RuleCandidate> Load(string datasetId, string packageDirectory, IDocumentRegistry documents, CancellationToken token)
    {
        try
        {
            var directory = Path.GetFullPath(packageDirectory);
            StructuredRuleGraph.Check(!directory.StartsWith(@"\\",StringComparison.Ordinal),"Local package required.");
            var bytes = new Dictionary<string,byte[]>(StringComparer.Ordinal);
            foreach(var file in FileNames)
            {
                token.ThrowIfCancellationRequested(); var path = Path.Combine(directory,file);
                StructuredRuleGraph.Check(new FileInfo(path).Length <= 32_000_000,"Package file too large."); bytes[file] = File.ReadAllBytes(path);
            }
            var bindings = FileNames.Select(name=>new ApprovalFileBinding(name,DocumentHash.Bytes(bytes[name]))).ToArray();
            using var json = JsonDocument.Parse(bytes["structured-candidates.json"]);
            var root = json.RootElement;
            StructuredRuleGraph.Keys(root,"SchemaVersion","CandidateRevision","DatasetId","PdfSha256","Rules");
            StructuredRuleGraph.Check(root.GetProperty("SchemaVersion").GetInt32()==2 && root.GetProperty("CandidateRevision").GetInt32()>=2 && StructuredRuleGraph.Text(root,"DatasetId")==datasetId,"Structured contract identity/version mismatch.");
            var snapshot = JsonSerializer.Deserialize<DocumentSnapshot>(bytes["source-snapshot.json"],Strict) ?? throw new InvalidDataException("Missing snapshot.");
            var current = documents.LoadCurrentAsync(snapshot.DocumentId,token).GetAwaiter().GetResult() ?? throw new InvalidDataException("Unregistered document.");
            var snapshotDigest = SnapshotDigest(snapshot);
            StructuredRuleGraph.Check(snapshotDigest == SnapshotDigest(current) && snapshot.FileSha256 == StructuredRuleGraph.Text(root,"PdfSha256") && snapshot.FileSha256 == DocumentHash.Bytes(bytes["source.pdf"]),"Current PDF/snapshot mismatch.");
            var candidates = JsonSerializer.Deserialize<CandidateJson>(bytes["candidates.json"],Strict) ?? throw new InvalidDataException("Missing candidates.");
            var rules = root.GetProperty("Rules").EnumerateArray().ToArray();
            StructuredRuleGraph.Check(rules.Length is >0 and <=128 && candidates.SchemaVersion==1 && candidates.Rules.Count==rules.Length,"Invalid structured rule count.");
            if(root.GetProperty("CandidateRevision").GetInt32()>=3)
                StructuredRuleGraph.Check(rules.Where(r=>StructuredRuleGraph.Text(r,"RuleType")=="AnnualLeaveRule").All(r=>r.TryGetProperty("AnnualSemantics",out _)),"Annual candidate revision 3 requires complete period/effect annotations.");
            if(root.GetProperty("CandidateRevision").GetInt32()>=3)
                StructuredRuleGraph.Check(rules.Where(r=>StructuredRuleGraph.Text(r,"RuleType")=="ParentalLeaveRule").All(r=>r.TryGetProperty("ReviewAnnotations",out _)),"Parental revision 3 requires source-comparison annotations.");
            StructuredRuleGraph.ValidateRelations(rules);
            using var schema = Parse(bytes["schema.ttl"],"structured-schema"); ValidateSchema(schema);
            if(rules.Any(r=>r.TryGetProperty("AnnualSemantics",out _)))
                foreach(var name in new[]{"AnnualLeaveRule","ReviewPeriod","SharedEntitlementGroup","ScopedEffectRelation"})
                    StructuredRuleGraph.Check(schema.ContainsTriple(new Triple(StructuredRuleGraph.Term(name),new UriNode(new Uri(RdfVocabulary.RdfType)),new UriNode(new Uri("http://www.w3.org/2000/01/rdf-schema#Class")))),"Required annual review class missing.");
            if (rules.Any(r => StructuredRuleGraph.Text(r,"RuleType") == "ParentalLeaveRule"))
                StructuredRuleGraph.Check(schema.ContainsTriple(new Triple(StructuredRuleGraph.Term("ParentalLeaveRule"),new UriNode(new Uri(RdfVocabulary.RdfType)),new UriNode(new Uri("http://www.w3.org/2000/01/rdf-schema#Class")))),"Required parental review class missing.");
            if(rules.Any(r=>r.TryGetProperty("ReviewAnnotations",out _)))
                foreach(var name in new[]{"SourceComparisonReview","UnconfirmedReviewItem"})
                    StructuredRuleGraph.Check(schema.ContainsTriple(new Triple(StructuredRuleGraph.Term(name),new UriNode(new Uri(RdfVocabulary.RdfType)),new UriNode(new Uri("http://www.w3.org/2000/01/rdf-schema#Class")))),"Required source-comparison class missing.");
            using var supplied = Parse(bytes["candidate-facts.ttl"],"structured-candidates");
            using var expected = new Graph(); var projected = new Dictionary<string,IGraph>(StringComparer.Ordinal);
            try
            {
                foreach(var rule in rules)
                {
                    var id = StructuredRuleGraph.Text(rule,"RuleId"); var draft = candidates.Rules.Single(r=>r.RuleId==id);
                    StructuredRuleGraph.Check(draft.Summary==StructuredRuleGraph.Text(rule,"Summary"),"Summary differs between candidate contracts.");
                    var provisions = rule.GetProperty("SourceBindings").EnumerateArray().Select(b=>StructuredRuleGraph.Text(b,"ProvisionId")).Distinct(StringComparer.Ordinal).ToArray();
                    StructuredRuleGraph.Check(provisions.Length==draft.Sources.Count && provisions.ToHashSet(StringComparer.Ordinal).SetEquals(draft.Sources.Select(s=>s.ProvisionId)),"Candidate source sets differ.");
                    foreach(var source in draft.Sources)
                    {
                        var chunk = snapshot.Chunks.Single(c=>c.ProvisionId==source.ProvisionId);
                        StructuredRuleGraph.Check(source.DocumentId==snapshot.DocumentId && source.SnapshotId==snapshot.SnapshotId && source.Revision==snapshot.Revision && source.FileName==snapshot.FileName && source.FileSha256==snapshot.FileSha256 && source.ContentHash==chunk.ContentHash && source.PageStart==chunk.PageStart && source.PageEnd==chunk.PageEnd,"Candidate source metadata mismatch.");
                    }
                    var graph = StructuredRuleGraph.Build(datasetId,rule,snapshot); projected.Add(id,graph); expected.Merge(graph);
                }
                StructuredRuleGraph.Check(expected.Triples.Count==supplied.Triples.Count && expected.Triples.All(supplied.ContainsTriple),"Structured JSON and candidate TTL differ.");
                var packageDigest = DocumentHash.Bytes(JsonSerializer.SerializeToUtf8Bytes(new { ContractVersion=2,DatasetId=datasetId,Files=bindings,RegisteredSnapshotDigest=snapshotDigest }));
                var schemaText = File.ReadAllText(Path.Combine(directory,"schema.ttl"));
                var result = rules.Select(rule=>
                {
                    var id = StructuredRuleGraph.Text(rule,"RuleId");
                    var attachment = new StructuredReviewBinding(2,datasetId,root.GetProperty("CandidateRevision").GetInt32(),directory,bindings,packageDigest,snapshot.DocumentId,snapshotDigest,
                        StructuredRuleGraph.Node(datasetId+"/"+id).Uri.AbsoluteUri,rule.GetRawText(),StructuredRuleGraph.Save(projected[id]),schemaText,StructuredRuleGraph.References(rule));
                    return new RuleCandidate(candidates.Rules.Single(r=>r.RuleId==id),1,RuleReviewStatus.Pending,null,null,false,attachment);
                }).ToArray();
                foreach(var candidate in result) ValidateLive(candidate.Structured!,documents,token); // Detect file/source changes during import.
                return result;
            }
            finally { foreach(var graph in projected.Values) graph.Dispose(); }
        }
        catch(Exception ex) when(ex is not (OperationCanceledException or OutOfMemoryException))
        { throw new RdfDataException("InvalidStructuredPackage","상세 후보 JSON·TTL·스키마·원문 묶음을 확인하지 못했습니다.",ex); }
    }
    internal static void ValidateLive(StructuredReviewBinding binding,IDocumentRegistry documents,CancellationToken token)
    {
        if(binding.ContractVersion!=2 || binding.Files.Count!=FileNames.Length || !binding.Files.Select(f=>f.FileName).Order().SequenceEqual(FileNames.Order()) || binding.PackageDirectory.StartsWith(@"\\",StringComparison.Ordinal))
            throw new RdfDataException("StructuredBindingInvalid","상세 승인 계약이 올바르지 않습니다.");
        foreach(var file in binding.Files)
        {
            token.ThrowIfCancellationRequested();
            var path=Path.Combine(binding.PackageDirectory,file.FileName);
            if(!File.Exists(path) || new FileInfo(path).Length>32_000_000 || DocumentHash.Bytes(File.ReadAllBytes(path))!=file.Sha256)
                throw new RdfDataException("ReviewArtifactChanged","검토한 후보·TTL·스키마·원문 파일이 변경되었거나 없습니다.");
        }
        var current=documents.LoadCurrentAsync(binding.DocumentId,token).GetAwaiter().GetResult();
        if(current is null || SnapshotDigest(current)!=binding.RegisteredSnapshotDigest)
            throw new RdfDataException("StructuredSnapshotChanged","검토한 원문 스냅샷이 현재 등록본과 다릅니다.");
    }
    internal static IGraph Parse(byte[] bytes,string role) => RdfVocabulary.Parse(bytes,role,"urn:txsemanticlab:structured:"+role);
    internal static void ValidateSchema(IGraph graph)
    {
        const string rdfs="http://www.w3.org/2000/01/rdf-schema#";
        var allowed=new HashSet<string>(StringComparer.Ordinal) {RdfVocabulary.RdfType,rdfs+"subClassOf",rdfs+"subPropertyOf",rdfs+"domain",rdfs+"range",rdfs+"label",rdfs+"comment"};
        StructuredRuleGraph.Check(graph.Triples.All(t=>t.Predicate is IUriNode u && allowed.Contains(u.Uri.AbsoluteUri)),"Schema contains non-vocabulary statements.");
        StructuredRuleGraph.Check(graph.GetTriplesWithPredicate(new UriNode(new Uri(RdfVocabulary.RdfType))).All(t => t.Object is IUriNode type && (type.Uri.AbsoluteUri == rdfs + "Class" || type.Uri.AbsoluteUri == "http://www.w3.org/1999/02/22-rdf-syntax-ns#Property")), "Schema contains individual facts.");
        foreach(var type in new[]{"CandidateRule","Condition","RequiredCondition","AlternativeCondition","Effect","SourceSpan","EffectQualification"})
            StructuredRuleGraph.Check(graph.ContainsTriple(new Triple(StructuredRuleGraph.Term(type),new UriNode(new Uri(RdfVocabulary.RdfType)),new UriNode(new Uri(rdfs+"Class")))),"Required review class missing.");
    }
}
