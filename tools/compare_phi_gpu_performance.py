"""Summarize saved Phi timing, operator profiles and GPU memory samples locally."""
from collections import defaultdict
from datetime import datetime, timedelta, timezone
from pathlib import Path
import csv
import json

from compare_cpu_full_regression import BLOCKED, CARDS, ROOT, digest, read, same_items, seconds, steps, summarize, unchanged_source

RUN = ROOT / "Data/verification/phi-gpu-performance/20261119"
REFERENCE = ROOT / "Data/verification"
TARGETS = {"Q09", "Q13", "Q15"}
IDENTITY = ("FileSha256", "SuiteSha256", "SnapshotId", "IndexGeneration", "CorpusFingerprint",
            "ApprovalGeneration", "ApprovedSources")

def phase(observation):
    calls = steps(observation)
    total = lambda key: sum(seconds(x[key]) for x in calls)
    inner = lambda key: sum(seconds(x["BackendTiming"][key]) for x in calls)
    wall = observation["EndToEndMilliseconds"] / 1000
    return {"Seconds": wall, "InputTokens": sum(x["InputTokens"] for x in calls),
            "OutputTokens": sum(x["GeneratedTokens"] for x in calls),
            "PrefillSeconds": inner("PrefillTime"), "DecodeSeconds": inner("TokenGenerationTime"),
            "CatalogSeconds": total("CatalogTime"), "LoadSeconds": total("ModelLoadTime"),
            "OutsideModelSeconds": wall - total("TotalTime")}

def phi(report):
    return {r["CaseId"]: r for r in report["Observations"] if r["ConfigurationId"].startswith("Phi4Mini")}

def profile_rows():
    for file in sorted(RUN.glob("*-profile/*.json")):
        events = read(file)
        runs = sorted((e for e in events if e["name"] == "model_run"), key=lambda e: e["ts"])
        first = runs[0]
        groups = defaultdict(lambda: {"Count": 0, "Microseconds": 0})
        for e in events:
            args = e.get("args", {})
            if e["cat"] != "Node" or "provider" not in args:
                continue
            label = "prefill" if first["ts"] <= e["ts"] < first["ts"] + first["dur"] else "later"
            group = groups[label, args["provider"], args.get("op_name", "")]
            group["Count"] += 1
            group["Microseconds"] += e.get("dur", 0)
        yield {"File": str(file.relative_to(RUN)), "FirstModelRunSeconds": first["dur"] / 1e6,
               "ModelRuns": len(runs), "OperatorGroups": [
                   {"Phase": phase, "Provider": provider, "Op": op, **counts}
                   for (phase, provider, op), counts in sorted(groups.items())]}

def memory(folder, observations):
    def csv_rows(path):
        with path.open(encoding="utf-8-sig", newline="") as file:
            return list(csv.DictReader(file, skipinitialspace=True))
    nv = [(datetime.strptime(r["timestamp"], "%Y/%m/%d %H:%M:%S.%f").replace(
        tzinfo=timezone(timedelta(hours=9))), int(r["memory.used [MiB]"].split()[0]))
          for r in csv_rows(folder / "gpu-samples.csv") if r["memory.used [MiB]"]]
    win = [(datetime.fromisoformat(r["Timestamp"]), r["Path"].rsplit("\\",1)[-1],
            float(r["CookedValue"]) / 1024**2) for r in csv_rows(RUN / "windows-gpu-comparison.csv")]
    def session(start, end):
        metric = {name: [round(n, 2) for t,k,n in win if start <= t <= end and k == name]
                  for name in ("dedicated usage", "shared usage")}
        metric["nvidia-smi total used"] = [n for t,n in nv if start <= t <= end]
        return {k: {"PeakMiB": max(v, default=None), "Samples": len(v)} for k,v in metric.items()}
    return {k: session(datetime.fromisoformat(o["StartedAt"]),
                       datetime.fromisoformat(o["StartedAt"]) + timedelta(milliseconds=o["EndToEndMilliseconds"]))
            for k,o in observations.items()}

def main():
    cpu = read(REFERENCE / "cpu-full-regression/20261119/evaluation/results.json")
    old_gpu = read(REFERENCE / "gpu-full-regression/20261119/evaluation/results.json")
    baseline = read(RUN / "full/evaluation/results.json")
    arena = read(RUN / "arena-full/evaluation/results.json")
    threads = read(RUN / "threads-full/evaluation/results.json")
    for report in (cpu, baseline, arena, threads):
        assert all(report[k] == old_gpu[k] for k in IDENTITY)
    assert arena["SuiteSha256"] == digest(ROOT / "Data/Evaluation/current/q01-q15.json")
    hashes = read(REFERENCE / "parental-extension-reasoning/20261118/approval-before-hashes.json")
    assert all(digest(Path(path)) == h for path,h in hashes.items())
    expected_gen = {s["DatasetId"]:s["GenerationId"] for s in arena["ApprovedSources"]}
    excluded = sorted(c["Id"] for c in arena["Suite"]["Cases"] if not c["AccuracyEligible"])
    assert excluded == [f"Q{i:02}" for i in range(1,6)]
    reports = {key:phi(report) for key,report in (("CPU",cpu),("PriorGpu",old_gpu),("DefaultArena",baseline),("ExactArena",arena),("Threads8",threads))}
    assert all(set(obs) == {f"Q{i:02}" for i in range(1,16)} for obs in reports.values())
    case_comparison = {}
    for key,fresh in reports["Threads8"].items():
        assert not fresh["ErrorCode"] and not fresh["SourceValidationFailures"]
        b = fresh["Execution"]
        assert b["Conversation"] is None and b.get("AnnualLeave") is None
        assert len(steps(fresh)) == 2 and all(x["Device"] == "Cuda" and not x["CpuFallback"]
                                                 and x["ExecutionProvider"] == "CUDAExecutionProvider" for x in steps(fresh))
        for e in b["Rdf"]["Evidence"]:
            source = e["RdfSource"]
            assert source["RuleId"] not in BLOCKED and expected_gen[source["DatasetId"]] == source["DatasetVersionId"]
        if key == "Q14":
            reason = b["Integrated"]["Reasoning"]
            previous = reports["CPU"][key]["Execution"]["Integrated"]["Reasoning"]
            assert reason["Status"] == "GeneralRuleSupported" and not reason["PersonalEligibilityDecided"]
            assert reason["TotalMonths"] == 18 and len(reason["Alternatives"]) == 3
            assert set(reason["AdditionalChecks"]) == set(previous["AdditionalChecks"])
        comparison = {}
        for name, observations in reports.items():
            original = observations[key]
            a = original["Execution"]
            assert b["Request"]["Question"] == a["Request"]["Question"]
            for x,y in zip(steps(original),steps(fresh),strict=True):
                assert all(x[f] == y[f] for f in ("Repository", "Revision", "ConfigurationHash", "Model", "InputTokens"))
            comparison[name] = {"Timing": phase(original),
                                "CardMatches": {k:a[k] == b[k] for k in CARDS},
                                "SameClaimAndFactItems": {k: all(same_items(a[k][f], b[k][f]) for f in ("Claims", "Facts", "Evidence")) for k in CARDS},
                                "MeasurementsMatch": original["Answers"] == fresh["Answers"],
                                "BindingsMatch": a["EvidenceBindings"] == b["EvidenceBindings"],
                                "TraceMatch": a["RdfTrace"] == b["RdfTrace"]}
        case_comparison[key] = comparison
    focused = read(RUN / "probe.json") + read(RUN / "switch/switch.json")
    for row in focused:
        assert len(row["Execution"]["GenerationSteps"]) == 2
        assert all(x["Execution"]["Device"] == "Cuda" and not x["Execution"]["CpuFallback"]
                   for x in row["Execution"]["GenerationSteps"])
    focused_summaries = [{"Variant": r["Variant"], "CaseId": r["CaseId"], "WallSeconds": r["WallSeconds"],
                          "CardsMatchDefaultFull": {k: r["Execution"][k] == reports["DefaultArena"][r["CaseId"]]["Execution"][k] for k in CARDS},
                          "PrefillSeconds": sum(seconds(x["Execution"]["BackendTiming"]["PrefillTime"]) for x in r["Execution"]["GenerationSteps"])}
                         for r in focused]
    result = {"PinnedInputs": {k:arena[k] for k in IDENTITY}, "ExcludedGoldCases":excluded,
              "ApprovalFilesUnchanged":len(hashes), "ProductionSourceFilesUnchanged":unchanged_source(), "BlockedRuleAdoptions":0,
              "Runs": {k:summarize(list(v.values())) for k,v in reports.items()},
              "MemoryByCase": {key:memory(RUN / folder, reports[key]) for key,folder in
                               (("DefaultArena","full"),("ExactArena","arena-full"),("Threads8","threads-full"))},
              "Q13RuntimeProfiles":list(profile_rows()), "FocusedRuns":focused_summaries, "Cases":case_comparison}
    (RUN / "comparison.json").write_text(json.dumps(result, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    for name, summary in result["Runs"].items():
        print(name, "mean", round(summary["MeanSeconds"],3), "median", round(summary["MedianSeconds"],3),
              "p95", round(summary["P95Seconds"],3), "scores/citations", summary["Metrics"])
    for k in sorted(TARGETS):
        print(k, {n:{x:round(v,3) for x,v in row["Timing"].items()} for n,row in case_comparison[k].items()})
    for name, cases in result["MemoryByCase"].items():
        print(name, {k:max((v[k]["PeakMiB"] for v in cases.values() if v[k]["PeakMiB"] is not None), default=None) for k in next(iter(cases.values()))})
    print("changed", [(case, run, v["CardMatches"], v["MeasurementsMatch"]) for case, rr in case_comparison.items()
                       for run,v in rr.items() if not all(v["CardMatches"].values()) or not v["MeasurementsMatch"]])

if __name__ == "__main__":
    main()

