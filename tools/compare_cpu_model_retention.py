"""Compare CPU retention against the immediately preceding local Q14 baseline."""
import hashlib
import json
from pathlib import Path
ROOT=Path(__file__).resolve().parents[1]
OUT=ROOT/"Data/verification/cpu-model-retention/20261118"
def read(p):return json.loads(p.read_text(encoding="utf-8-sig"))
def sha(p):return hashlib.sha256(p.read_bytes()).hexdigest()
def sec(t):
    h,m,s=t.split(":");return int(h)*3600+int(m)*60+float(s)
def main():
    before=read(OUT/"before-results.json");after=read(OUT/"after/results.json")
    for field in ("PdfSha256","SuiteSha256","ApprovalFingerprint"):assert before[field]==after[field],field
    old_runs={r["Run"]:r for r in before["Rows"]};rows=[]
    assert len(after["Rows"])==4
    for new in after["Rows"]:
        old=old_runs["cpu" if new["Run"]=="cpu-repeat" else new["Run"]]
        a=old["Execution"];b=new["Execution"]
        assert all(a[k]==b[k] for k in ("Pdf","Rdf","Integrated","EvidenceBindings","Agreement","RdfDatasetStatus","RdfTrace","RdfIntentStrategy"))
        assert old["Measurements"]==new["Measurements"]
        for x,y in zip(a["GenerationSteps"],b["GenerationSteps"],strict=True):
            assert x["Purpose"]==y["Purpose"]
            for f in ("Model","Repository","Revision","ConfigurationHash","Device","ExecutionProvider","CpuFallback","FallbackReason","InputTokens","StopReason","ResponseFormat"):
                assert x["Execution"][f]==y["Execution"][f],f
        flags=[s["Execution"]["BackendTiming"]["ModelReused"] for s in b["GenerationSteps"]]
        assert flags==([False,True] if new["Run"] in ("gpu-first","cpu") else [True,True])
        rows.append({"Run":new["Run"],"BeforeReferenceRun":old["Run"],"PairedBaselineAvailable":new["Run"]!="cpu-repeat","BeforeSeconds":old["WallMilliseconds"]/1000,"AfterSeconds":new["WallMilliseconds"]/1000,
            "ObservedReductionPercent":100*(1-new["WallMilliseconds"]/old["WallMilliseconds"]) if new["Run"]!="cpu-repeat" else None,
            "BeforeLoadSeconds":sum(sec(s["Execution"]["ModelLoadTime"]) for s in a["GenerationSteps"]),"AfterLoadSeconds":sum(sec(s["Execution"]["ModelLoadTime"]) for s in b["GenerationSteps"]),
            "BeforeModelReused":[s["Execution"]["BackendTiming"]["ModelReused"] for s in a["GenerationSteps"]],"AfterModelReused":flags,
            "BeforeOutputTokens":[s["Execution"]["GeneratedTokens"] for s in a["GenerationSteps"]],"AfterOutputTokens":[s["Execution"]["GeneratedTokens"] for s in b["GenerationSteps"]],
            "CardsTraceBindingsAndScoresExactlyUnchanged":True})
    hashes=read(ROOT/"Data/verification/parental-extension-reasoning/20261118/approval-before-hashes.json")
    assert all(sha(Path(p))==h for p,h in hashes.items())
    assert sha(ROOT/"Data/Evaluation/current/q01-q15.json")==after["SuiteSha256"]
    sources=read(OUT/"before-source-hashes.json");changed=[p for p,h in sources.items() if sha(ROOT/p)!=h]
    assert {p.replace("\\","/") for p in changed}=={"src/TxSemanticLab.App.Base/AI/GenAiLlmBackend.cs","src/TxSemanticLab.App.Base/Composition/ApplicationServices.cs"},changed
    result={"Protocol":"Same Q14; one sample per configuration. CPU repeat is an additional warm observation without a separately measured pre-change repeat. GPU/approval preflight and OS cache are not controlled cold starts; overlapping stages must not be added.","ActualQueriesAfter":4,"ActualModelCallsAfter":8,"ApprovedFilesUnchanged":len(hashes),"GoldSuiteUnchanged":True,"ExistingProductionFilesChanged":changed,"Rows":rows}
    (OUT/"comparison.json").write_text(json.dumps(result,ensure_ascii=False,indent=2),encoding="utf-8")
    print(json.dumps(result,ensure_ascii=False,indent=2))
if __name__=="__main__":main()
