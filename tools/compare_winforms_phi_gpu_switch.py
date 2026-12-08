"""Compare the local WinForms GPU handoff against the earlier native-process controls."""
import csv
import json
from datetime import datetime, timedelta

from compare_cpu_full_regression import BLOCKED, digest, read, steps, summarize
from compare_phi_gpu_performance import phase
from compare_phi_gpu_process_switch import HASHES, IDENTITY, ROOT, RUN as BASELINE, WALL_ZONE, interval, quality

RUN = ROOT / "Data/verification/winforms-phi-gpu-switch/20261119"


def main():
    before, fresh, after = [read(path / "evaluation/results.json") for path in (
        BASELINE / "full-switch", BASELINE / "full-fresh-phi", RUN / "run")]
    assert all(before[k] == fresh[k] == after[k] for k in IDENTITY)
    assert after["SuiteSha256"] == digest(ROOT / "Data/Evaluation/current/q01-q15.json")
    cases = [f"Q{i:02}" for i in range(1, 16)]
    assert [c["Id"] for c in after["Suite"]["Cases"] if not c["AccuracyEligible"]] == cases[:5]
    old, clean, new = [r["Observations"] for r in (before, fresh, after)]
    assert all([o["CaseId"] for o in group] == cases for group in (old, clean, new))
    assert all(o["ErrorCode"] is None and not o["SourceValidationFailures"] for o in new)
    versions = {s["DatasetId"]: s["GenerationId"] for s in after["ApprovedSources"]}

    rows = []
    for a, b, c in zip(old, clean, new, strict=True):
        result = c["Execution"]
        assert result["Conversation"] is None and result["AnnualLeave"] is None and result["StructuredDate"] is None
        assert len(steps(c)) == 2
        for evidence in result["Rdf"]["Evidence"]:
            source = evidence["RdfSource"]
            assert source["RuleId"] not in BLOCKED
            assert versions[source["DatasetId"]] == source["DatasetVersionId"]
        if c["CaseId"] == "Q14":
            reason = result["Integrated"]["Reasoning"]
            prior = a["Execution"]["Integrated"]["Reasoning"]
            assert reason["Status"] == "GeneralRuleSupported" and reason["TotalMonths"] == 18
            assert not reason["PersonalEligibilityDecided"] and len(reason["Alternatives"]) == 3
            assert set(reason["AdditionalChecks"]) == set(prior["AdditionalChecks"])
        q1, q2 = quality(a, c), quality(b, c)
        assert all(q["SameScores"] and q["SameEvidenceContent"] and q["BindingsMatch"] for q in (q1, q2))
        rows.append({"Case": c["CaseId"], "SameProcess": phase(a), "FreshControl": phase(b),
                     "WinForms": phase(c), "QualityVsSameProcess": q1, "QualityVsFreshControl": q2})

    events = [json.loads(s) for s in (RUN / "run/events.jsonl").read_text(encoding="utf-8-sig").splitlines()]
    assert events[-1]["Stage"] == "verified" and len({e["HostPid"] for e in events}) == 1
    started, released, phi, finished = (e for e in events if e["Stage"].startswith("worker-"))
    assert (started["Model"], released["Model"], phi["Model"], finished["Model"]) == ("Qwen3", "Qwen3", "Phi4Mini", "Phi4Mini")
    assert (started["Stage"], released["Stage"], phi["Stage"], finished["Stage"]) == ("worker-started", "worker-exited", "worker-started", "worker-exited")
    assert started["WorkerPid"] == released["WorkerPid"] != phi["WorkerPid"] == finished["WorkerPid"]
    before_exit = datetime.fromisoformat(released["At"])
    phi_start = datetime.fromisoformat(phi["At"])
    qwen_end = datetime.fromisoformat([e["At"] for e in events if e["Stage"] == "qwen-end"][-1])
    start = datetime.fromisoformat(new[0]["StartedAt"])
    end = start + timedelta(milliseconds=new[0]["EndToEndMilliseconds"])
    with (RUN / "gpu.csv").open(encoding="utf-8-sig", newline="") as f:
        samples = [(datetime.strptime(r["timestamp"], "%Y/%m/%d %H:%M:%S.%f").replace(tzinfo=WALL_ZONE),
                    int(r["memory.used [MiB]"].split()[0])) for r in csv.DictReader(f, skipinitialspace=True)]
    memory = {"RetainedQwen": interval(samples, qwen_end, qwen_end + timedelta(seconds=2)),
              "AfterQwenExitBeforePhiStart": interval(samples, before_exit, phi_start),
              "AfterQwenExitThroughFirstPhi": interval(samples, before_exit, end),
              "FirstPhiQuery": interval(samples, start, end),
              "Transitions": [started, released, phi, finished]}
    hashes = read(HASHES)
    assert all(digest(ROOT / p) == h for p, h in hashes.items())
    baseline = read(BASELINE / "comparison.json")["Full"]
    result = {"Identity": {k: after[k] for k in IDENTITY}, "SameProcess": summarize(old),
              "FreshControl": summarize(clean), "WinForms": summarize(new), "WinFormsMemory": memory,
              "SameProcessMemory": baseline["SameProcessMemory"],
              "QwenEndThroughFirstPhiSeconds": (end - qwen_end).total_seconds(),
              "ApprovalFilesUnchanged": len(hashes), "Cases": rows}
    (RUN / "comparison.json").write_text(json.dumps(result, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    for field in ("SameProcess", "FreshControl", "WinForms", "WinFormsMemory", "QwenEndThroughFirstPhiSeconds"):
        print(field, result[field])
    for row in rows:
        print(row["Case"], *(round(row[k]["Seconds"], 2) for k in ("SameProcess", "FreshControl", "WinForms")),
              row["QualityVsSameProcess"]["ExactCards"], row["QualityVsFreshControl"]["ExactCards"])


if __name__ == "__main__":
    main()
