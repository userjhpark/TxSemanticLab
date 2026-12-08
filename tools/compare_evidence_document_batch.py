"""Compare local evidence-document batch timing without relaxing answer checks."""
import hashlib
import json
from pathlib import Path
ROOT=Path(__file__).resolve().parents[1]
OUT=ROOT/"Data/verification/evidence-document-batch/20261118"
def read(p):return json.loads(p.read_text(encoding="utf-8-sig"))
def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def main():
    before=read(OUT/"before-results.json");after=read(OUT/"after/results.json")
    for field in ("PdfSha256","SuiteSha256","ApprovalFingerprint","ActualNativeQueries"):assert before[field]==after[field],field
    rows=[]
    for old,new in zip(before["Rows"],after["Rows"],strict=True):
        assert old["Run"]==new["Run"]
        a=old["Execution"];b=new["Execution"]
        assert all(a[k]==b[k] for k in ("Pdf","Rdf","Integrated","EvidenceBindings","Agreement","RdfDatasetStatus"))
        assert old["Measurements"]==new["Measurements"]
        for x,y in zip(a["GenerationSteps"],b["GenerationSteps"],strict=True):
            assert x["Purpose"]==y["Purpose"]
            for field in ("Model","Repository","Revision","ConfigurationHash","Device","ExecutionProvider","CpuFallback","FallbackReason","InputTokens","StopReason","ResponseFormat"):
                assert x["Execution"][field]==y["Execution"][field],field
        stage=lambda row,name:next(s for s in row["Stages"] if s["Name"]==name)
        assert stage(new,"Model.FullValidation")["Calls"]==1
        assert stage(new,"Model.ValidationReuse")["Calls"]==2
        assert stage(old,"Document.LoadCurrent")["Calls"]==149
        assert stage(new,"Document.LoadCurrent")["Calls"]==96
        assert stage(new,"Approval.GetState")["Calls"]==stage(old,"Approval.GetState")["Calls"]==25
        rows.append({"Run":new["Run"],"BeforeSeconds":old["WallMilliseconds"]/1000,"AfterSeconds":new["WallMilliseconds"]/1000,"ObservedReductionPercent":100*(1-new["WallMilliseconds"]/old["WallMilliseconds"]),
            "BeforeDocumentReads":149,"AfterDocumentReads":96,"BeforeDocumentInclusiveSeconds":stage(old,"Document.LoadCurrent")["InclusiveMilliseconds"]/1000,"AfterDocumentInclusiveSeconds":stage(new,"Document.LoadCurrent")["InclusiveMilliseconds"]/1000,
            "BeforeResidualWallSeconds":old["NonModelResidualMilliseconds"]/1000,"AfterResidualWallSeconds":new["NonModelResidualMilliseconds"]/1000,"ApprovalChecksUnchanged":25,
            "InputTokenCountsBefore":[s["Execution"]["InputTokens"] for s in a["GenerationSteps"]],"InputTokenCountsAfter":[s["Execution"]["InputTokens"] for s in b["GenerationSteps"]],
            "OutputTokenCountsBefore":[s["Execution"]["GeneratedTokens"] for s in a["GenerationSteps"]],"OutputTokenCountsAfter":[s["Execution"]["GeneratedTokens"] for s in b["GenerationSteps"]],
            "CardsAndBindingsExactlyUnchanged":True,"MeasurementsUnchanged":True,"Fallbacks":sum(s["Execution"]["CpuFallback"] for s in b["GenerationSteps"])})
    hashes=read(ROOT/"Data/verification/parental-extension-reasoning/20261118/approval-before-hashes.json")
    assert all(sha(Path(path))==h for path,h in hashes.items())
    assert sha(ROOT/"Data/Evaluation/current/q01-q15.json")==after["SuiteSha256"]
    sources=read(OUT/"before-source-hashes.json");changed=[p for p,h in sources.items() if sha(ROOT/p)!=h]
    assert {p.replace("\\","/") for p in changed}=={"src/TxSemanticLab.App.Base/Documents/DocumentValidationBatch.cs","src/TxSemanticLab.App.Base/Query/EvidenceValidator.cs"},changed
    result={"Protocol":"Same Q14/Qwen/SQLite; one sample each of process-first GPU, repeated GPU, CPU. Inclusive nested times must not be added; no statistical guarantee.","ActualNativeQueriesAfter":3,"ActualModelCallsAfter":9,"ExistingProductionFilesChanged":changed,"ApprovedFilesUnchanged":len(hashes),"GoldSuiteUnchanged":True,"Rows":rows}
    (OUT/"comparison.json").write_text(json.dumps(result,ensure_ascii=False,indent=2),encoding="utf-8")
    print(json.dumps(result,ensure_ascii=False,indent=2))
if __name__=="__main__":main()
