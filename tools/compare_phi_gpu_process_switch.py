"""Compare repeated local Phi GPU handoffs and the optional full-suite follow-up."""
import csv
from datetime import datetime, timedelta, timezone
import json
from pathlib import Path
import statistics

from compare_cpu_full_regression import (
    CARDS, ROOT, digest, read, same_items, seconds, steps, summarize, unchanged_source,
)
from compare_phi_gpu_performance import phase

RUN = ROOT / "Data/verification/phi-gpu-process-switch/20261119"
CPU = ROOT / "Data/verification/cpu-full-regression/20261119/evaluation/results.json"
HASHES = ROOT / "Data/verification/parental-extension-reasoning/20261118/approval-before-hashes.json"
IDENTITY = ("FileSha256", "SuiteSha256", "SnapshotId", "IndexGeneration", "CorpusFingerprint",
            "ApprovalGeneration", "ApprovedSources")
EVENT_KEYS = ("Document", "SnapshotId", "Approval", "Index", "CorpusFingerprint", "Suite")
WALL_ZONE = timezone(timedelta(hours=9))


def dt(value):
    return datetime.fromisoformat(value)


def events(folder):
    return [json.loads(line) for line in (RUN / folder / "events.jsonl").read_text(encoding="utf-8-sig").splitlines()]


def mark(rows, stage, last=False):
    matches = [dt(r["At"]) for r in rows if r["Stage"] == stage]
    return matches[-1 if last else 0]


def samples(mode):
    with (RUN / (mode + "-gpu.csv")).open(encoding="utf-8-sig", newline="") as f:
        for r in csv.DictReader(f, skipinitialspace=True):
            amount = r.get("memory.used [MiB]")
            if amount:
                t = datetime.strptime(r["timestamp"], "%Y/%m/%d %H:%M:%S.%f").replace(tzinfo=WALL_ZONE)
                yield t, int(amount.split()[0])


def interval(samples, start, end):
    values = [value for t, value in samples if start <= t <= end]
    return {"Count": len(values), "MinMiB": min(values, default=None),
            "MaxMiB": max(values, default=None), "LastMiB": values[-1] if values else None}


def boundary(samples, qwen, phi, full=False):
    qrows, prows = events(qwen), events(phi)
    qend = mark(qrows, "qwen-end", last=True)
    start = mark(prows, "phi-suite-start" if full else "phi-start")
    if full:
        first = read(RUN / phi / "evaluation/results.json")["Observations"][0]
        end = dt(first["StartedAt"]) + timedelta(milliseconds=first["EndToEndMilliseconds"])
    else:
        end = mark(prows, "phi-end")
    before = interval(samples, qend - timedelta(seconds=2), qend)
    gap = interval(samples, qend, start)
    query = interval(samples, start, end)
    qpeak = before["MaxMiB"]
    return {
        "QwenPid": qrows[-1]["Pid"], "PhiPid": prows[0]["Pid"],
        "QwenEnd": qend.isoformat(), "PhiStart": start.isoformat(),
        "SecondsBetween": (start - qend).total_seconds(),
        "ThroughFirstPhiSeconds": (end - qend).total_seconds(),
        "BeforeQwenEnd": before, "BetweenModels": gap, "FirstPhiQuestion": query,
        "ObservedReleaseBeforePhiMiB": qpeak - gap["MinMiB"] if qpeak is not None and gap["MinMiB"] is not None else None,
    }


def quality(a, b):
    before, after = a["Execution"], b["Execution"]
    assert before["Request"]["Question"] == after["Request"]["Question"]
    for x, y in zip(steps(a), steps(b), strict=True):
        assert all(x[k] == y[k] for k in ("Model", "Revision", "Repository", "ConfigurationHash", "InputTokens"))
        assert y["Device"] == "Cuda" and y["ExecutionProvider"] == "CUDAExecutionProvider" and not y["CpuFallback"]
    return {"ExactCards": [k for k in CARDS if before[k] == after[k]],
            "SameEvidenceContent": all(same_items(before[k][f], after[k][f]) for k in CARDS
                                       for f in ("Claims", "Facts", "Evidence")),
            "SameScores": a["Answers"] == b["Answers"],
            "BindingsMatch": before["EvidenceBindings"] == after["EvidenceBindings"],
            "ChangedFields": {k:[f for f in before[k] if before[k][f] != after[k][f]] for k in CARDS},
            "BeforeOutputs": [s["GeneratedTokens"] for s in steps(a)],
            "AfterOutputs": [s["GeneratedTokens"] for s in steps(b)]}


def runs():
    memory = list(samples("repeated"))
    pairs = []
    reference = None
    for n in range(1, 4):
        same, old, fresh = (f"pair{n}-{part}" for part in ("switch", "fresh-qwen", "fresh-phi"))
        folders = (same, old, fresh)
        for folder in folders:
            row = read(RUN / folder / "inputs.json")
            identity = {k:row[k] for k in EVENT_KEYS}
            if reference is None:
                reference = identity
            assert identity == reference
        a, b = [read(RUN / s / "observations.json") for s in (same, fresh)]
        assert len(a) == len(b) == 3
        swa, swb = boundary(memory, same, same), boundary(memory, old, fresh)
        assert swa["QwenPid"] == swa["PhiPid"] and swb["QwenPid"] != swb["PhiPid"]
        pairs.append({"Pair": n, "SameProcessMemory": swa, "FreshProcessMemory": swb,
                      "Cases": [{"Case": x["CaseId"], "SameProcess": phase(x), "FreshProcess": phase(y),
                                 "Quality": quality(x,y)} for x,y in zip(a,b,strict=True)]})
    return reference, pairs


def full_suite(result):
    cpu = read(CPU)
    a,b = (read(RUN / s / "evaluation/results.json") for s in ("full-switch", "full-fresh-phi"))
    assert all(a[k] == b[k] == cpu[k] for k in IDENTITY)
    assert a["SuiteSha256"] == digest(ROOT / "Data/Evaluation/current/q01-q15.json")
    assert [q["Id"] for q in a["Suite"]["Cases"] if not q["AccuracyEligible"]] == [f"Q{i:02}" for i in range(1,6)]
    assert len(a["Observations"]) == len(b["Observations"]) == 15
    memory = list(samples("full"))
    qa, qb = boundary(memory, "full-switch", "full-switch", True), boundary(memory, "full-fresh-qwen", "full-fresh-phi", True)
    assert qa["PhiPid"] == qa["QwenPid"] and qb["PhiPid"] != qb["QwenPid"]
    prior = {r["CaseId"]:r for r in cpu["Observations"] if r["ConfigurationId"].startswith("Phi4Mini")}
    pairs = []
    for x,y in zip(a["Observations"],b["Observations"],strict=True):
        assert x["CaseId"] == y["CaseId"]
        k = x["CaseId"]
        if k == "Q14":
            canon = prior[k]["Execution"]["Integrated"]["Reasoning"]
            for o in (x,y):
                reason = o["Execution"]["Integrated"]["Reasoning"]
                assert reason["Status"] == "GeneralRuleSupported" and reason["TotalMonths"] == 18
                assert not reason["PersonalEligibilityDecided"] and len(reason["Alternatives"]) == 3
                assert set(reason["AdditionalChecks"]) == set(canon["AdditionalChecks"])
        pairs.append({"Case":k, "SameProcess":phase(x), "FreshProcess":phase(y),
                      "Quality":quality(x,y), "PriorCpuToFreshQuality":quality(prior[k],y)})
    result["Full"] = {"SameProcess":summarize(a["Observations"]), "FreshProcess":summarize(b["Observations"]),
                      "SameProcessMemory":qa, "FreshProcessMemory":qb, "Cases":pairs}


def main():
    inputs,pairs = runs()
    rows = [x for p in pairs for x in p["Cases"]]
    measures = ("Seconds", "PrefillSeconds", "DecodeSeconds", "CatalogSeconds", "LoadSeconds")
    summarize_timing = lambda data: {mode: {k: statistics.median(r[mode][k] for r in data) for k in measures}
                                 for mode in ("SameProcess","FreshProcess")}
    hashes = read(HASHES)
    assert all(digest(Path(p)) == h for p,h in hashes.items())
    result = {"Inputs":inputs, "FirstQuestionMedians":summarize_timing([p["Cases"][0] for p in pairs]),
              "AllNineMedians":summarize_timing(rows), "Pairs":pairs, "ApprovalFilesUnchanged":len(hashes),
              "ProductionSourceFilesUnchanged":unchanged_source()}
    if (RUN / "full-switch/evaluation/results.json").exists():
        full_suite(result)
    (RUN / "comparison.json").write_text(json.dumps(result, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print("First",result["FirstQuestionMedians"])
    print("All",result["AllNineMedians"])
    for p in pairs:
        print("Pair",p["Pair"],"memory",[(k,p[k]["QwenPid"],p[k]["PhiPid"],p[k]["BetweenModels"],round(p[k]["ThroughFirstPhiSeconds"],2)) for k in ("SameProcessMemory","FreshProcessMemory")])
        for f in p["Cases"]:
            print(f["Case"],[(round(f[k]["Seconds"],2),round(f[k]["PrefillSeconds"],2)) for k in ("SameProcess","FreshProcess")],f["Quality"]["SameScores"],f["Quality"]["SameEvidenceContent"])
    if "Full" in result:
        f = result["Full"]
        for k in ("SameProcess","FreshProcess"):
            print(k,f[k])
        for x in f["Cases"]:
            if len(x["Quality"]["ExactCards"]) < 3 or len(x["PriorCpuToFreshQuality"]["ExactCards"]) < 3:
                print(x["Case"],x["Quality"],x["PriorCpuToFreshQuality"])


if __name__ == "__main__":
    main()

