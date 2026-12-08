"""Local-only before/after comparison for bounded document validation reuse."""
import hashlib
import json
from pathlib import Path
ROOT=Path(__file__).resolve().parents[1]
OUT=ROOT/"Data/verification/document-validation-batch/20261118"
def read(p):return json.loads(p.read_text(encoding="utf-8-sig"))
def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def main():
    before=read(OUT/"before-results.json");after=read(OUT/"after/results.json")
    for field in ("PdfSha256","SuiteSha256","ApprovalFingerprint","ActualNativeQueries"):
        assert before[field]==after[field],field
    rows=[]
    for old,new in zip(before["Rows"],after["Rows"],strict=True):
        assert old["Run"]==new["Run"]
        a=old["Execution"];b=new["Execution"]
        same={kind:a[kind]==b[kind] for kind in ("Pdf","Rdf","Integrated")}
        assert all(same.values()),same
        assert old["Measurements"]==new["Measurements"]
        assert a["EvidenceBindings"]==b["EvidenceBindings"]
        assert a["Agreement"]==b["Agreement"] and a["RdfDatasetStatus"]==b["RdfDatasetStatus"]
        for x,y in zip(a["GenerationSteps"],b["GenerationSteps"],strict=True):
            assert x["Purpose"]==y["Purpose"]
            for field in ("Model","Repository","Revision","ConfigurationHash","Device","ExecutionProvider","CpuFallback","FallbackReason","InputTokens","StopReason","ResponseFormat"):
                assert x["Execution"][field]==y["Execution"][field],field
        stage=lambda row,name:next(s for s in row["Stages"] if s["Name"]==name)
        row={"Run":new["Run"],"BeforeSeconds":old["WallMilliseconds"]/1000,"AfterSeconds":new["WallMilliseconds"]/1000,"ObservedReductionPercent":100*(1-new["WallMilliseconds"]/old["WallMilliseconds"]),
            "BeforeResidualSeconds":old["NonModelResidualMilliseconds"]/1000,"AfterResidualSeconds":new["NonModelResidualMilliseconds"]/1000,
            "BeforeDocumentReads":stage(old,"Document.LoadCurrent")["Calls"],"AfterDocumentReads":stage(new,"Document.LoadCurrent")["Calls"],
            "BeforeDocumentInclusiveSeconds":stage(old,"Document.LoadCurrent")["InclusiveMilliseconds"]/1000,"AfterDocumentInclusiveSeconds":stage(new,"Document.LoadCurrent")["InclusiveMilliseconds"]/1000,
            "ApprovalChecksBefore":stage(old,"Approval.GetState")["Calls"],"ApprovalChecksAfter":stage(new,"Approval.GetState")["Calls"],
            "BeforeReasoningWithValidationSeconds":stage(old,"ReasoningWithValidation")["InclusiveMilliseconds"]/1000,"AfterReasoningWithValidationSeconds":stage(new,"ReasoningWithValidation")["InclusiveMilliseconds"]/1000,
            "OutputTokenCountsBefore":[s["Execution"]["GeneratedTokens"] for s in a["GenerationSteps"]],"OutputTokenCountsAfter":[s["Execution"]["GeneratedTokens"] for s in b["GenerationSteps"]],"CardsExactlyUnchanged":same,"MeasurementsUnchanged":True,"DeviceFallbacks":sum(s["Execution"]["CpuFallback"] for s in b["GenerationSteps"])}
        assert row["BeforeDocumentReads"]>row["AfterDocumentReads"]
        rows.append(row)
    hashes=read(ROOT/"Data/verification/parental-extension-reasoning/20261118/approval-before-hashes.json")
    assert all(sha(Path(path))==h for path,h in hashes.items())
    assert sha(ROOT/"Data/Evaluation/current/q01-q15.json")==after["SuiteSha256"]
    before_sources=read(OUT/"before-source-hashes.json")
    changed=[path for path,h in before_sources.items() if sha(ROOT/path)!=h]
    assert changed==["src\\TxSemanticLab.App.Base\\Knowledge\\RdfApprovalWorkflow.cs"],changed
    result={"Protocol":"Same Q14/Qwen/SQLite/GPU-first,GPU-repeat,CPU sequence; one sample each, no statistical claim; inclusive nested times must not be added.","ActualNativeQueriesAfter":3,"ActualModelCallsAfter":9,"ExistingProductionFilesChanged":changed,"NewProductionFile":"src/TxSemanticLab.App.Base/Documents/DocumentValidationBatch.cs","ApprovedFilesUnchanged":len(hashes),"GoldSuiteUnchanged":True,"Rows":rows}
    (OUT/"comparison.json").write_text(json.dumps(result,ensure_ascii=False,indent=2),encoding="utf-8")
    print(json.dumps(result,ensure_ascii=False,indent=2))
if __name__=="__main__":main()
