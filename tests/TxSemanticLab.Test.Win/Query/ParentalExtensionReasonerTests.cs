using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using TxSemanticLab.App.Base.Documents;
using TxSemanticLab.App.Base.Knowledge;
using TxSemanticLab.App.Base.Presentation;
using TxSemanticLab.App.Base.Query;
using TxSemanticLab.Core.Models;

namespace TxSemanticLab.Test.Win.Query;

[TestClass]
public sealed class ParentalExtensionReasonerTests
{
    private sealed class Fixture
    {
        public const string Question="육아휴직을 연장할 수 있는 경우가 있나요?";
        public DocumentSnapshot Doc;
        public RdfWorkflowSnapshot State;
        public VerifiedEvidence[] Valid;
        public QueryAnswer Pdf;
        public QueryAnswer Rdf;
        public Fixture()
        {
            Doc=new ProvisionChunker().Build("synthetic-reasoning","rev","synthetic.pdf","snapshot",null,"synthetic-file","extractor",
                [new(1,"제79조 (육아휴직)\n② 육아휴직의 기간은 1년 이내로 한다.\n③ 부모가 각각 육아휴직을 4개월 이상 사용하는 경우와 한부모 또는 중증 장애아동의 부모는 육아휴직을 1년에서 1년 8개월로 연장하여 사용할 수 있다.")]);
            var paragraph=Doc.Chunks.Single(c=>c.ProvisionId.EndsWith("/paragraph/3",StringComparison.Ordinal));
            var baseSource=Doc.Chunks.Single(c=>c.ProvisionId.EndsWith("/paragraph/2",StringComparison.Ordinal));
            var source=new SourceReference(Doc.DocumentId,Doc.Revision,paragraph.ProvisionId,Doc.FileName,1,1);
            var pe=new Evidence("P01",paragraph.Content,source,[]);
            Pdf=new(AnswerKind.Pdf,EvidenceStatus.Partial,"synthetic PDF",[new("P01",paragraph.Content)],[pe],[]);
            var candidates=new List<RuleCandidate>();var rows=new List<VerifiedEvidence>{new(pe,Doc.SnapshotId,Doc.FileSha256,null)};
            var specs=new[]{("basis-z","LimitOrdinaryParentalLeaveDuration","육아휴직의 기본 기간은 1년 이내다.","제79조의 육아휴직 대상"),
                ("parents-z","MayExtendParentalLeaveMaximum","부모가 각각 육아휴직을 4개월 이상 사용하는 경우 총 1년 8개월로 연장할 수 있다.","부모가 각각 육아휴직을 4개월 이상 사용하는 경우"),
                ("single-z","MayExtendParentalLeaveMaximum","한부모는 부모 각각 사용 조건 없이 육아휴직을 총 1년 8개월로 연장할 수 있다.","한부모인 경우"),
                ("disabled-z","MayExtendParentalLeaveMaximum","중증 장애아동의 부모는 다른 경우의 조건 없이 육아휴직을 총 1년 8개월로 연장할 수 있다.","중증 장애아동의 부모인 경우")};
            foreach(var (id,action,summary,condition) in specs)
            {
                var chunk=id=="basis-z"?baseSource:paragraph;
                var rs=new RdfRuleSource(Doc.DocumentId,Doc.SnapshotId,Doc.Revision,chunk.ProvisionId,Doc.FileName,1,1,Doc.FileSha256,chunk.ContentHash);
                var draft=new RdfRuleDraft(id,summary,[rs]);
                var body=JsonSerializer.Serialize(new{RuleId=id,RuleType="ParentalLeaveRule",Modality=id=="basis-z"?"Principle":"PermittedChoice",Summary=summary,
                    Effect=new{Action=action,Window=id=="basis-z"?"기본 육아휴직 기간: 1년 이내":"연장 후 총 육아휴직 기간: 1년 8개월"},
                    Conditions=(id=="basis-z"?new[]{condition}:new[]{"제79조의 육아휴직 대상",condition}).Select(x=>new{Label=x,Kind="RequiredCondition",SourceBindingIds=new[]{"source"}}),
                    SourceBindings=new[]{new{BindingId="source",ProvisionId=chunk.ProvisionId,Quote=chunk.Content}},
                    LinkedRuleIds=id=="basis-z"?new[]{"parents-z","single-z","disabled-z"}:new[]{"basis-z"},AppliesToRuleIds=id=="basis-z"?Array.Empty<string>():new[]{"basis-z"},
                    RequiresRuleIds=Array.Empty<string>(),OverridesRuleIds=Array.Empty<string>(),ReviewAnnotations=new{ApplicabilityUnconfirmed=false,UnconfirmedItems=new[]{new{Label="합성 인정 기준 미확정"}}}});
                var structured=new StructuredReviewBinding(2,"synth-dataset",3,"unused",[],"digest",Doc.DocumentId,"digest","urn:synth:"+id,body,"","",[]);
                candidates.Add(new(draft,1,RuleReviewStatus.Approved,"review","approval",false,structured));
                if(id=="basis-z")continue;
                var e=new Evidence("R"+(rows.Count).ToString("D2"),summary,source,[],new("synth-dataset","generation",id,"urn:txsemanticlab:rule:"+DocumentHash.Bytes(Encoding.UTF8.GetBytes("synth-dataset\n"+id)),"approved.ttl","ontology.ttl"));
                rows.Add(new(e,Doc.SnapshotId,Doc.FileSha256,"generation"));
            }
            State=new(1,"synth-dataset","generation",null,candidates,[]);Valid=rows.ToArray();
            var rdfRows=Valid.Where(v=>v.Evidence.RdfSource is not null).ToArray();var claims=rdfRows.Select(v=>new AnswerClaim(v.Evidence.Id,v.Evidence.Content)).ToArray();
            Rdf=new(AnswerKind.Rdf,EvidenceStatus.Partial,"synthetic RDF",claims,rdfRows.Select(v=>v.Evidence).ToArray(),[],RdfFactSummaryBuilder.Build(claims,rdfRows,State,Doc));
        }
        public void Mutate(string id,Action<JsonNode> change)
        {
            State=State with {Candidates=State.Candidates.Select(c=>
            {
                if(c.Draft.RuleId!=id)return c;var json=JsonNode.Parse(c.Structured!.RuleJson)!;change(json);
                return c with {Structured=c.Structured with {RuleJson=json.ToJsonString()}};
            }).ToArray()};
        }
        public ReasonedConclusion? Derive(string question=Question,EvidenceAgreement agreement=EvidenceAgreement.Unverified)=>ParentalExtensionReasoner.Derive(question,Pdf,Rdf,agreement,Doc,State,Valid);
    }
    [TestMethod]
    public void SameApprovedEffectCreatesAlternativeConclusion_FromDataNotQuestionNumbers()
    {
        var f=new Fixture();var r=f.Derive()!;Assert.AreEqual(ReasoningStatus.GeneralRuleSupported,r.Status);Assert.AreEqual(20,r.TotalMonths);Assert.IsFalse(r.PersonalEligibilityDecided);
        Assert.HasCount(3,r.Alternatives);Assert.HasCount(1,r.CommonConditions);StringAssert.Contains(r.Conclusion,"1년 8개월");
        Assert.IsTrue(r.Alternatives.All(b=>b.GenerationId==f.State.GenerationId&&f.Rdf.Claims.Any(c=>c.EvidenceId==b.EvidenceId)));
        Assert.IsTrue(r.AdditionalChecks.Any(x=>x.Contains("미확정",StringComparison.Ordinal)));
    }
    [TestMethod]
    public void PersonalQuestionRequestsInformationWithoutGrantingEntitlement()
    {
        var r=new Fixture().Derive("저는 육아휴직을 연장할 수 있나요?")!;
        Assert.AreEqual(ReasoningStatus.NeedsInformation,r.Status);Assert.IsNull(r.TotalMonths);Assert.IsFalse(r.PersonalEligibilityDecided);Assert.IsNotEmpty(r.AdditionalChecks);
    }
    [TestMethod]
    public void UnrelatedOrBlockedScopeIsNotReasoned()
    {
        var f=new Fixture();Assert.IsNull(f.Derive("육아휴직을 나눠서 연장할 수 있나요?"));Assert.IsNull(f.Derive("연차휴가는 최대 며칠인가요?"));Assert.IsNull(f.Derive("육아휴직 기본 기간이 1년 6개월인가요?"));
    }
    [TestMethod]
    public void ErrorOrConflictNeverProducesConclusion()
    {
        var f=new Fixture();Assert.IsNull(f.Derive(agreement:EvidenceAgreement.Conflict));
        f.Pdf=new(AnswerKind.Pdf,EvidenceStatus.Error,"error",f.Pdf.Claims,f.Pdf.Evidence,[]);Assert.IsNull(f.Derive());
    }
    [TestMethod]
    public void IncompleteAdoptedCatalogDoesNotClaimAllCases()
    {
        var f=new Fixture();f.Rdf=new(f.Rdf.Kind,f.Rdf.Status,f.Rdf.Message,f.Rdf.Claims.Take(2).ToArray(),f.Rdf.Evidence.Take(2).ToArray(),[],f.Rdf.Facts.Take(2).ToArray());
        var r=f.Derive()!;Assert.AreEqual(ReasoningStatus.Withheld,r.Status);Assert.IsNull(r.TotalMonths);
    }
    [TestMethod]
    public void UnapprovedOrOldGenerationCannotSupportConclusion()
    {
        var f=new Fixture();f.State=f.State with {Candidates=f.State.Candidates.Select((c,i)=>i==1?c with {Status=RuleReviewStatus.Pending}:c).ToArray()};
        Assert.AreEqual(ReasoningStatus.Withheld,f.Derive()!.Status);
        f=new Fixture();f.State=f.State with {GenerationId="new-generation"};Assert.AreEqual(ReasoningStatus.Withheld,f.Derive()!.Status);
    }
    [TestMethod]
    public void UnconfirmedApplicabilityOrExecutableOverrideIsRejected()
    {
        var f=new Fixture();f.Mutate("single-z",j=>j["ReviewAnnotations"]!["ApplicabilityUnconfirmed"]=true);Assert.AreEqual(ReasoningStatus.Withheld,f.Derive()!.Status);
        f=new Fixture();f.Mutate("single-z",j=>j["OverridesRuleIds"]=new JsonArray("blocked"));Assert.AreEqual(ReasoningStatus.Withheld,f.Derive()!.Status);
    }
    [TestMethod]
    public void DifferentEffectsAndPdfDurationMismatchAreWithheld()
    {
        var f=new Fixture();f.Mutate("single-z",j=>j["Effect"]!["Window"]="연장 후 총 육아휴직 기간: 2년");Assert.AreEqual(ReasoningStatus.Withheld,f.Derive()!.Status);
        f=new Fixture();foreach(var id in new[]{"parents-z","single-z","disabled-z"})f.Mutate(id,j=>j["Effect"]!["Window"]="연장 후 총 육아휴직 기간: 2년");
        var r=f.Derive()!;Assert.AreEqual(ReasoningStatus.Withheld,r.Status);CollectionAssert.Contains(r.Diagnostics.ToArray(),"PdfRdfDurationConflict");
    }
    [TestMethod]
    public void ValidButIncompletePdfCitationDoesNotProveGeneralConclusion()
    {
        var f=new Fixture();f.Pdf=new(f.Pdf.Kind,f.Pdf.Status,f.Pdf.Message,[new("P01","한부모")],f.Pdf.Evidence,[]);
        Assert.AreEqual(ReasoningStatus.Withheld,f.Derive()!.Status);
        f.Pdf=new(AnswerKind.Pdf,EvidenceStatus.NotFound,"none",[],[],[]);Assert.AreEqual(ReasoningStatus.Withheld,f.Derive()!.Status);
    }
    [TestMethod]
    public void InventedFactProseOrMissingUnknownCannotBeUsed()
    {
        var f=new Fixture();var x=f.Rdf.Facts[0];
        var bad=new RdfFactSummary(x.EvidenceId,x.RuleId,x.ApprovalGeneration,"무조건 개인에게 허용한다.",x.Qualifications,x.Conditions,[],x.OriginalQuotes,x.ProjectionVersion,x.SubjectContext);
        f.Rdf=new(f.Rdf.Kind,f.Rdf.Status,f.Rdf.Message,f.Rdf.Claims,f.Rdf.Evidence,[],new[]{bad}.Concat(f.Rdf.Facts.Skip(1)).ToArray());
        Assert.AreEqual(ReasoningStatus.Withheld,f.Derive()!.Status);
    }
    [TestMethod]
    public void MissingDeclaredAlternativeAndUnsupportedContractAreWithheld()
    {
        var f=new Fixture();f.Mutate("basis-z",j=>j["LinkedRuleIds"]=new JsonArray("parents-z","single-z"));Assert.AreEqual(ReasoningStatus.Withheld,f.Derive()!.Status);
        f=new Fixture();f.State=f.State with {Candidates=f.State.Candidates.Select(c=>c.Draft.RuleId=="single-z"?c with {Structured=c.Structured! with {ContractVersion=1}}:c).ToArray()};
        Assert.AreEqual(ReasoningStatus.Withheld,f.Derive()!.Status);
    }
    [TestMethod]
    public void OutputIsSeparateFromCitableClaimsAndShownInIntegratedPresenter()
    {
        var f=new Fixture();var r=f.Derive()!;var a=new QueryAnswer(AnswerKind.Integrated,EvidenceStatus.Partial,"reasoned",f.Pdf.Claims.Concat(f.Rdf.Claims).ToArray(),f.Pdf.Evidence.Concat(f.Rdf.Evidence).ToArray(),[],f.Rdf.Facts,r);
        var text=QueryPresenter.IntegratedText(a);StringAssert.Contains(text,"결론");StringAssert.Contains(text,"판단 이유");StringAssert.Contains(text,"추가 확인");StringAssert.Contains(text,"[R01]");
        Assert.ThrowsExactly<ArgumentException>(()=>new QueryAnswer(AnswerKind.Rdf,EvidenceStatus.Partial,"",f.Rdf.Claims,f.Rdf.Evidence,[],f.Rdf.Facts,r));
        var json=new JsonSerializerOptions{Converters={new JsonStringEnumConverter()}};
        var restored=JsonSerializer.Deserialize<ReasonedConclusion>(JsonSerializer.Serialize(r,json),json)!;Assert.AreEqual(r.TotalMonths,restored.TotalMonths);Assert.IsFalse(restored.PersonalEligibilityDecided);
    }
    [TestMethod]
    public void ForgedKnowledgeRuleUriCannotMasqueradeAsReviewedNode()
    {
        var f=new Fixture();var old=f.Rdf.Evidence[0];var r=old.RdfSource;
        var bad=new Evidence(old.Id,old.Content,old.Source,old.Warnings,new(r.DatasetId,r.DatasetVersionId,r.RuleId,"urn:forged",r.RdfFileName,r.OntologyFileName));
        f.Rdf=new(f.Rdf.Kind,f.Rdf.Status,f.Rdf.Message,f.Rdf.Claims,new[]{bad}.Concat(f.Rdf.Evidence.Skip(1)).ToArray(),[],f.Rdf.Facts);
        f.Valid=f.Valid.Select(v=>v.Evidence.Id==bad.Id?v with {Evidence=bad}:v).ToArray();
        Assert.AreEqual(ReasoningStatus.Withheld,f.Derive()!.Status);
    }

    [TestMethod]
    public void ExclusionOrProhibitionCannotBeReinterpretedAsPositiveCondition()
    {
        var f=new Fixture();f.Mutate("single-z",j=>j["Conditions"]![1]!["Kind"]="ExcludedCondition");Assert.AreEqual(ReasoningStatus.Withheld,f.Derive()!.Status);
        f=new Fixture();f.Mutate("single-z",j=>j["Modality"]="Prohibited");Assert.AreEqual(ReasoningStatus.Withheld,f.Derive()!.Status);
        f=new Fixture();f.Mutate("single-z",j=>j["Conditions"]![1]!["SourceBindingIds"]=new JsonArray("invented"));Assert.AreEqual(ReasoningStatus.Withheld,f.Derive()!.Status);
    }

}
