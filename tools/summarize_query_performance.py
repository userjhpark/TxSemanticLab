"""Summarize the explicit local Q14 diagnostic; never sum nested inclusive spans."""
import hashlib
import json
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / "Data/verification/query-performance/20261118"
def read(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))
def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()
def seconds(value):
    h,m,s=value.split(":")
    return int(h)*3600+int(m)*60+float(s)
def main():
    raw=read(OUT/"results.json")
    baseline=read(ROOT/"Data/verification/q14-confirmed/20261115/evaluation-after/results.json")
    rows=[]
    for row in raw["Rows"]:
        ex=row["Execution"]
        steps=ex["GenerationSteps"]
        stages={s["Name"]:s for s in row["Stages"]}
        prior=next(o for o in baseline["Observations"] if o["CaseId"]=="Q14" and o["ConfigurationId"]==("Qwen3-Cpu-SQLite" if row["Run"]=="cpu" else "Qwen3-GpuPreferred-SQLite"))
        assert all(s["Execution"]["CpuFallback"] is False for s in steps)
        assert all(m["CitationIntegrity"]["Numerator"]==m["CitationIntegrity"]["Denominator"] and m["QuoteIntegrity"]["Numerator"]==m["QuoteIntegrity"]["Denominator"] for m in row["Measurements"])
        expected_device="Cpu" if row["Run"]=="cpu" else "Cuda"
        assert all(s["Execution"]["Device"]==expected_device for s in steps)
        assert len(steps)==3
        reason=ex["Integrated"]["Reasoning"]
        assert reason["Status"]=="GeneralRuleSupported" and reason["TotalMonths"]==18 and not reason["PersonalEligibilityDecided"] and len(reason["Alternatives"])==3
        rows.append({"Run":row["Run"],"WallSeconds":row["WallMilliseconds"]/1000,
            "ModelCallSeconds":row["ModelMilliseconds"]/1000,"ResidualWallSeconds":row["NonModelResidualMilliseconds"]/1000,
            "CatalogSeconds":sum(seconds(s["Execution"]["CatalogTime"]) for s in steps),
            "ModelLoadSeconds":sum(seconds(s["Execution"]["ModelLoadTime"]) for s in steps),
            "GenerationSeconds":sum(seconds(s["Execution"]["GenerationTime"]) for s in steps),
            "DocumentLoads":stages["Document.LoadCurrent"]["Calls"],"DocumentLoadInclusiveSeconds":stages["Document.LoadCurrent"]["InclusiveMilliseconds"]/1000,
            "ApprovalStateCalls":stages["Approval.GetState"]["Calls"],"ApprovalStateInclusiveSeconds":stages["Approval.GetState"]["InclusiveMilliseconds"]/1000,
            "SparqlSeconds":stages["Rdf.SparqlExecute"]["InclusiveMilliseconds"]/1000,
            "ReasoningWithValidationSeconds":stages["ReasoningWithValidation"]["InclusiveMilliseconds"]/1000,
            "PureReasoningMilliseconds":stages["Reasoning.Derive"]["InclusiveMilliseconds"],
            "Devices":[s["Execution"]["Device"] for s in steps],"ModelReused":[s["Execution"]["BackendTiming"]["ModelReused"] for s in steps],
            "CitationChecks":sum(m["CitationIntegrity"]["Denominator"] for m in row["Measurements"]),
            "CitationErrors":0,"QuoteErrors":0,"LegacyFactMatch":[m["ExpectedFactMatch"] for m in row["Measurements"]],
            "PriorSingleQ14Seconds":seconds(prior["Execution"]["Elapsed"]),
            "PriorClaimsUnchanged":{kind:ex[kind]["Claims"]==prior["Execution"][kind]["Claims"] for kind in ("Pdf","Rdf","Integrated")},
            "PriorFactsUnchanged":{kind:ex[kind]["Facts"]==prior["Execution"][kind]["Facts"] for kind in ("Pdf","Rdf","Integrated")}})
    hashes=read(ROOT/"Data/verification/parental-extension-reasoning/20261118/approval-before-hashes.json")
    assert all(sha(Path(p))==h for p,h in hashes.items())
    assert sha(ROOT/"Data/Evaluation/current/q01-q15.json")=="0cc80ddadac1ae936f46f8186158b1a3d83e19d9404bfad3af9b17c8da315900"
    before=read(OUT/"before-source-hashes.json")
    changed=[p for p,h in before.items() if sha(ROOT/p)!=h]
    summary={"Protocol":raw["Protocol"],"ActualNativeQueries":3,"ActualModelCalls":9,"ApprovedFilesUnchanged":len(hashes),"SuiteUnchanged":True,"ExistingProductionFilesChanged":changed,"Rows":rows,
        "Limitations":["One question; no Q01-Q15 regression or Phi run","Different dates/builds and cache/order prevent causal old/new speed claims","Model call time includes catalog hashing/setup/load; residual is uncovered wall time, not total non-model work","Stage times are inclusive and overlap: do not add them","No optimization or new database introduced; CPU used the CUDA-capable distribution with CPU policy"]}
    (OUT/"summary.json").write_text(json.dumps(summary,ensure_ascii=False,indent=2),encoding="utf-8")
    print(json.dumps(summary,ensure_ascii=False,indent=2))
if __name__=="__main__":
    main()
