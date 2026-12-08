"""Local exact-output comparison for byte-bound approval graph validation reuse."""
import hashlib
import json
from pathlib import Path
ROOT=Path(__file__).resolve().parents[1]
OUT=ROOT/"Data/verification/approval-graph-validation/20261118"
def read(p):return json.loads(p.read_text(encoding="utf-8-sig"))
def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def main():
    before=read(OUT/"before-results.json");after=read(OUT/"after/results.json");preparation=read(OUT/"after/preparation.json")
    assert preparation["GraphFullValidations"]==3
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
        assert stage(new,"Approval.GraphValidationReuse")["Calls"]==31
        assert not any(s["Name"]=="Approval.GraphValidationFull" for s in new["Stages"])
        for name,count in (("Document.LoadCurrent",96),("Approval.GetState",25),("Approval.ReadAndValidate",31),("Model.FullValidation",1),("Model.ValidationReuse",2)):
            assert stage(new,name)["Calls"]==count
        rows.append({"Run":new["Run"],"BeforeSeconds":old["WallMilliseconds"]/1000,"AfterSeconds":new["WallMilliseconds"]/1000,"ObservedReductionPercent":100*(1-new["WallMilliseconds"]/old["WallMilliseconds"]),
            "BeforeCommitReadValidationSeconds":stage(old,"Approval.ReadAndValidate")["InclusiveMilliseconds"]/1000,"AfterCommitReadValidationSeconds":stage(new,"Approval.ReadAndValidate")["InclusiveMilliseconds"]/1000,
            "BeforeResidualWallSeconds":old["NonModelResidualMilliseconds"]/1000,"AfterResidualWallSeconds":new["NonModelResidualMilliseconds"]/1000,
            "CommitFilesReadAndHashChecks":31,"GraphProofReuses":31,"TimedGraphFullValidations":0,"DocumentReadsUnchanged":96,"ApprovalStateChecksUnchanged":25,
            "InputTokenCountsBefore":[s["Execution"]["InputTokens"] for s in a["GenerationSteps"]],"InputTokenCountsAfter":[s["Execution"]["InputTokens"] for s in b["GenerationSteps"]],
            "OutputTokenCountsBefore":[s["Execution"]["GeneratedTokens"] for s in a["GenerationSteps"]],"OutputTokenCountsAfter":[s["Execution"]["GeneratedTokens"] for s in b["GenerationSteps"]],
            "CardsBindingsAndMeasurementsExactlyUnchanged":True,"Fallbacks":sum(s["Execution"]["CpuFallback"] for s in b["GenerationSteps"])})
    hashes=read(ROOT/"Data/verification/parental-extension-reasoning/20261118/approval-before-hashes.json")
    assert all(sha(Path(path))==h for path,h in hashes.items())
    assert sha(ROOT/"Data/Evaluation/current/q01-q15.json")==after["SuiteSha256"]
    source=read(OUT/"before-source-hashes.json");changed=[p for p,h in source.items() if sha(ROOT/p)!=h]
    assert {p.replace("\\","/") for p in changed}=={"src/TxSemanticLab.App.Base/Knowledge/RdfApprovalPersistence.cs"},changed
    result={"Protocol":"Same Q14/Qwen/SQLite; one sample per configuration. Existing fingerprint preflight warms graph proofs before timed queries, including process-first GPU. Preparation recorded separately; inclusive spans overlap; no statistical guarantee.","Preparation":preparation,"ActualNativeQueriesAfter":3,"ActualModelCallsAfter":9,"ExistingProductionFilesChanged":changed,"ApprovedFilesUnchanged":len(hashes),"GoldSuiteUnchanged":True,"Rows":rows}
    (OUT/"comparison.json").write_text(json.dumps(result,ensure_ascii=False,indent=2),encoding="utf-8")
    print(json.dumps(result,ensure_ascii=False,indent=2))
if __name__=="__main__":main()
