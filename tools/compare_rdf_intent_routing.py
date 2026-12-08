"""Local strict comparison for deterministic RDF article intent routing."""
import hashlib
import json
from pathlib import Path
ROOT=Path(__file__).resolve().parents[1]
OUT=ROOT/"Data/verification/rdf-intent-routing/20261118"
def read(p):return json.loads(p.read_text(encoding="utf-8-sig"))
def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def main():
    before=read(OUT/"before-results.json");after=read(OUT/"after/results.json")
    for field in ("PdfSha256","SuiteSha256","ApprovalFingerprint","ActualNativeQueries"):assert before[field]==after[field],field
    rows=[]
    for old,new in zip(before["Rows"],after["Rows"],strict=True):
        assert old["Run"]==new["Run"]
        a=old["Execution"];b=new["Execution"]
        assert all(a[k]==b[k] for k in ("Pdf","Rdf","Integrated","EvidenceBindings","Agreement","RdfDatasetStatus","RdfTrace"))
        assert old["Measurements"]==new["Measurements"]
        retained=[s for s in a["GenerationSteps"] if s["Purpose"]!="RdfIntent"]
        assert len(a["GenerationSteps"])==3 and len(retained)==len(b["GenerationSteps"])==2
        assert b["RdfIntentStrategy"]=="NoExplicitArticle"
        for x,y in zip(retained,b["GenerationSteps"],strict=True):
            assert x["Purpose"]==y["Purpose"]
            for field in ("Model","Repository","Revision","ConfigurationHash","Device","ExecutionProvider","CpuFallback","FallbackReason","InputTokens","StopReason","ResponseFormat"):
                assert x["Execution"][field]==y["Execution"][field],field
        stage=lambda row,name:next(s for s in row["Stages"] if s["Name"]==name)
        for name,count in (("Document.LoadCurrent",96),("Approval.GetState",25),("Approval.GraphValidationReuse",31),("Model.FullValidation",1),("Model.ValidationReuse",1)):
            assert stage(new,name)["Calls"]==count
        rows.append({"Run":new["Run"],"BeforeSeconds":old["WallMilliseconds"]/1000,"AfterSeconds":new["WallMilliseconds"]/1000,"ObservedReductionPercent":100*(1-new["WallMilliseconds"]/old["WallMilliseconds"]),
            "BeforeModelCalls":3,"AfterModelCalls":2,"AfterPurposes":[s["Purpose"] for s in b["GenerationSteps"]],"InputTokenCountsBeforeRetained":[s["Execution"]["InputTokens"] for s in retained],"InputTokenCountsAfter":[s["Execution"]["InputTokens"] for s in b["GenerationSteps"]],
            "OutputTokenCountsBeforeRetained":[s["Execution"]["GeneratedTokens"] for s in retained],"OutputTokenCountsAfter":[s["Execution"]["GeneratedTokens"] for s in b["GenerationSteps"]],"CardsBindingsTraceAndMeasurementsExactlyUnchanged":True,"Fallbacks":sum(s["Execution"]["CpuFallback"] for s in b["GenerationSteps"])})
    hashes=read(ROOT/"Data/verification/parental-extension-reasoning/20261118/approval-before-hashes.json")
    assert all(sha(Path(path))==h for path,h in hashes.items())
    assert sha(ROOT/"Data/Evaluation/current/q01-q15.json")==after["SuiteSha256"]
    sources=read(OUT/"before-source-hashes.json");changed=[p for p,h in sources.items() if sha(ROOT/p)!=h]
    assert {p.replace("\\","/") for p in changed}=={"src/TxSemanticLab.App.Base/Query/QueryOrchestrator.cs","src/TxSemanticLab.App.Base/Query/QueryModels.cs"},changed
    result={"Protocol":"Q14 same input/configuration, one run per GPU-first/GPU-repeat/CPU; approval proof preflight is warm; inclusive spans overlap. First catalog/model load moves to PdfAnswer, so the old intent call duration is not a standalone predicted saving.","ActualQ14QueriesAfter":3,"ActualQ14ModelCallsAfter":6,"ExistingProductionFilesChanged":changed,"ApprovedFilesUnchanged":len(hashes),"GoldSuiteUnchanged":True,"Rows":rows}
    (OUT/"comparison.json").write_text(json.dumps(result,ensure_ascii=False,indent=2),encoding="utf-8")
    full_path=OUT/"all-fifteen/evaluation/results.json"
    if full_path.exists() and (OUT/"all-fifteen/completed.json").exists():
        current=read(full_path);prior=read(ROOT/"Data/verification/q14-confirmed/20261115/evaluation-after/results.json")
        for field in ("SuiteSha256","FileSha256","SnapshotId","CorpusFingerprint","IndexGeneration","ApprovalGeneration"):assert current[field]==prior[field],field
        originals={x["CaseId"]:x for x in prior["Observations"] if x["ConfigurationId"]=="Qwen3-GpuPreferred-SQLite"}
        cases=[]
        for obs in current["Observations"]:
            old=originals[obs["CaseId"]];a=old["Execution"];b=obs["Execution"]
            assert b["RdfIntentStrategy"]=="NoExplicitArticle" and len(b["GenerationSteps"])==2
            assert not obs["ErrorCode"] and not obs["SourceValidationFailures"]
            cases.append({"CaseId":obs["CaseId"],"MeasurementsUnchanged":old["Answers"]==obs["Answers"],
                "TraceUnchanged":a["RdfTrace"]==b["RdfTrace"],"BindingsUnchanged":a["EvidenceBindings"]==b["EvidenceBindings"],"ClaimsUnchanged":{k:a[k]["Claims"]==b[k]["Claims"] for k in ("Pdf","Rdf","Integrated")},"FactsUnchanged":{k:a[k]["Facts"]==b[k]["Facts"] for k in ("Pdf","Rdf","Integrated")},
                "CurrentScores":obs["Answers"],"CurrentEndToEndMilliseconds":obs["EndToEndMilliseconds"]})
        assert len(cases)==15
        result_full={"Reference":"Older actual Qwen GPU fifteen cases from q14-confirmed replay/regrade (native answers originally 2026-11-15); same PDF/suite/index/approval fingerprint, but predates optimizations 1-3 and Q14 conclusion display, so latency is not a causal step-4 comparison.","ActualCurrentQuestions":15,"ActualCurrentModelCalls":30,"OriginalActualModelCalls":45,"Cases":cases,"Summaries":current["Summaries"],"AllMeasurementsUnchanged":all(c["MeasurementsUnchanged"] for c in cases),"AllClaimsUnchanged":all(all(c["ClaimsUnchanged"].values()) for c in cases),"AllFactsUnchanged":all(all(c["FactsUnchanged"].values()) for c in cases),"AllTracesUnchanged":all(c["TraceUnchanged"] for c in cases),"AllBindingsUnchanged":all(c["BindingsUnchanged"] for c in cases)}
        (OUT/"fifteen-comparison.json").write_text(json.dumps(result_full,ensure_ascii=False,indent=2),encoding="utf-8")
        result["FifteenComparison"]={k:v for k,v in result_full.items() if k not in ("Cases","Summaries")}
    print(json.dumps(result,ensure_ascii=False,indent=2))
if __name__=="__main__":main()
