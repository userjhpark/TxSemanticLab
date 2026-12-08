"""Compare the local CPU rerun with the original CPU observations on the same inputs."""
import hashlib
import json
import statistics
from collections import Counter
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
RUN = ROOT / "Data/verification/cpu-full-regression/20261119"
BASELINE = ROOT / "Data/verification/q14-confirmed/20261115/evaluation-after/results.json"
REASONING = ROOT / "Data/verification/parental-extension-reasoning/20261118"
MODELS = ("Qwen3-Cpu-SQLite", "Phi4Mini-Cpu-SQLite")
CARDS = ("Pdf", "Rdf", "Integrated")
BLOCKED = {"a58-p3-split", "a58-p4-business-exception"}


def read(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def seconds(duration):
    hours, minutes, secs = duration.split(":")
    return 3600 * int(hours) + 60 * int(minutes) + float(secs)


def pair(old, new):
    return {"Before": old, "After": new}


def same_items(left, right):
    def multiset(rows):
        return Counter(json.dumps(row, sort_keys=True, ensure_ascii=False) for row in rows)

    return multiset(left) == multiset(right)


def steps(observation):
    return [s["Execution"] for s in observation["Execution"]["GenerationSteps"]]


def summarize(rows):
    times = [r["EndToEndMilliseconds"] / 1000 for r in rows]
    metrics = {}
    for kind in CARDS:
        answers = [next(a for a in r["Answers"] if a["Kind"] == kind) for r in rows]
        checked = [a["ExpectedFactMatch"] for a in answers if a["ExpectedFactMatch"] is not None]
        metrics[kind] = {
            "ExactMatch": [sum(checked), len(checked)],
            "Citations": [sum(a["CitationIntegrity"][key] for a in answers) for key in ("Numerator", "Denominator")],
            "Quotes": [sum(a["QuoteIntegrity"][key] for a in answers) for key in ("Numerator", "Denominator")],
            "Answered": sum(a["Answered"] for a in answers),
            "Conflicts": sum(a["Status"] == "Conflict" for a in answers),
            "Errors": sum(a["Status"] == "Error" for a in answers),
        }
    return {
        "MeanSeconds": statistics.mean(times), "MedianSeconds": statistics.median(times),
        "P95Seconds": max(times),  # nearest-rank p95 with 15 samples
        "ModelCalls": sum(len(steps(r)) for r in rows),
        "ModelReuseCalls": sum(bool((s.get("BackendTiming") or {}).get("ModelReused")) for r in rows for s in steps(r)),
        "ModelLoadSeconds": sum(seconds(s["ModelLoadTime"]) for r in rows for s in steps(r)),
        "ExecutionErrors": sum(r["ErrorCode"] is not None for r in rows),
        "SourceFailures": sum(len(r.get("SourceValidationFailures", {})) for r in rows),
        "Metrics": metrics,
    }


def unchanged_source():
    baseline = read(ROOT / "Data/verification/cpu-model-retention/20261118/final-source-hashes.json")
    current = {str(p.relative_to(ROOT)): digest(p) for p in (ROOT / "src").rglob("*.cs")
               if "obj" not in p.parts and "bin" not in p.parts}
    assert current == baseline
    return len(current)


def main():
    before = read(BASELINE)
    after = read(RUN / "evaluation/results.json")
    replay = read(REASONING / "evaluation-after/results.json")
    identity = ("FileSha256", "SuiteSha256", "SnapshotId", "IndexGeneration", "CorpusFingerprint", "ApprovalGeneration", "ApprovedSources")
    for key in identity:
        if before[key] != after[key]:
            raise ValueError("Evaluation inputs differ: " + key)
    assert after["SuiteSha256"] == digest(ROOT / "Data/Evaluation/current/q01-q15.json")
    panel = read(REASONING / "approval-before-hashes.json")
    assert all(digest(Path(path)) == expected for path, expected in panel.items())
    suite = {c["Id"]: c for c in after["Suite"]["Cases"]}
    assert set(suite) == {f"Q{i:02}" for i in range(1, 16)}
    excluded = sorted(k for k, c in suite.items() if not c["AccuracyEligible"])
    assert excluded == [f"Q{i:02}" for i in range(1, 6)]
    assert len(after["Observations"]) == 30

    models = {}
    for model in MODELS:
        old = {r["CaseId"]: r for r in before["Observations"] if r["ConfigurationId"] == model}
        new = {r["CaseId"]: r for r in after["Observations"] if r["ConfigurationId"] == model}
        old_reasoning = next(r["Execution"]["Integrated"]["Reasoning"] for r in replay["Observations"]
                             if r["ConfigurationId"] == model and r["CaseId"] == "Q14")
        assert set(old) == set(new) == set(suite)
        details = []
        for case in sorted(suite):
            left = old[case]
            right = new[case]
            a, b = left["Execution"], right["Execution"]
            assert b["Request"]["Question"] == a["Request"]["Question"] == suite[case]["Question"]
            assert b["Conversation"] is None and b.get("AnnualLeave") is None and b.get("StructuredDate") is None
            assert len(steps(right)) == 2
            assert b["RdfIntentStrategy"] == "NoExplicitArticle"
            assert [s["Purpose"] for s in b["GenerationSteps"]] == ["PdfAnswer", "RdfAnswer"]
            for fresh in steps(right):
                assert fresh["Device"] == "Cpu" and fresh["ExecutionProvider"] == "CPUExecutionProvider" and not fresh["CpuFallback"]
                assert any(all(original[k] == fresh[k] for k in ("Model", "Repository", "Revision", "ConfigurationHash")) for original in steps(left))
            expected = {s["DatasetId"]: s["GenerationId"] for s in after["ApprovedSources"]}
            for evidence in b["Rdf"]["Evidence"]:
                source = evidence["RdfSource"]
                assert source["RuleId"] not in BLOCKED
                assert expected[source["DatasetId"]] == source["DatasetVersionId"]
            reason = b["Integrated"].get("Reasoning")
            if case == "Q14":
                assert reason and reason["Status"] == "GeneralRuleSupported" and reason["TotalMonths"] == 18
                assert not reason["PersonalEligibilityDecided"] and len(reason["Alternatives"]) == 3
                assert set(reason["AdditionalChecks"]) == set(old_reasoning["AdditionalChecks"])
                assert {x["RuleId"] for x in reason["Alternatives"]} == {x["RuleId"] for x in old_reasoning["Alternatives"]}
                assert set(reason["EvidenceIds"]).issubset({e["Id"] for e in b["Integrated"]["Evidence"]})
            else:
                assert reason is None
            cards = {}
            for kind in CARDS:
                x, y = a[kind], b[kind]
                cards[kind] = {
                    "ClaimsMatch": x["Claims"] == y["Claims"],
                    "FactsMatch": x["Facts"] == y["Facts"],
                    "EvidenceMatch": x["Evidence"] == y["Evidence"],
                    "ClaimsSameItems": same_items(x["Claims"], y["Claims"]),
                    "FactsSameItems": same_items(x["Facts"], y["Facts"]),
                    "EvidenceSameItems": same_items(x["Evidence"], y["Evidence"]),
                    "StatusMatch": x["Status"] == y["Status"],
                    "MessageMatch": x["Message"] == y["Message"],
                    "WarningsMatch": x["Warnings"] == y["Warnings"],
                    "UnconfirmedItemsBefore": sorted({v for f in x["Facts"] for v in f["UnconfirmedItems"]}),
                    "UnconfirmedItemsAfter": sorted({v for f in y["Facts"] for v in f["UnconfirmedItems"]}),
                }
                if not cards[kind]["ClaimsMatch"]:
                    cards[kind]["Claims"] = pair(x["Claims"], y["Claims"])
                if not cards[kind]["FactsMatch"]:
                    cards[kind]["Facts"] = pair(x["Facts"], y["Facts"])
            details.append({
                "CaseId": case, "Cards": cards, "MeasurementsMatch": left["Answers"] == right["Answers"],
                "Measurements": pair(left["Answers"], right["Answers"]),
                "EvidenceBindingsMatch": a["EvidenceBindings"] == b["EvidenceBindings"],
                "EvidenceBindingsSameItems": same_items(a["EvidenceBindings"], b["EvidenceBindings"]),
                "RdfTraceMatch": a["RdfTrace"] == b["RdfTrace"],
                "WallSeconds": pair(left["EndToEndMilliseconds"] / 1000, right["EndToEndMilliseconds"] / 1000),
                "ModelReuseFlags": [s["BackendTiming"]["ModelReused"] for s in steps(right)],
                "SourceValidationFailures": right.get("SourceValidationFailures", {}),
            })
        timings = pair(summarize(list(old.values())), summarize(list(new.values())))
        models[model] = {"Summary": timings, "Cases": details}

    result = {
        "Baseline": str(BASELINE.relative_to(ROOT)),
        "BaselineNote": "Stored native CPU run from 2026-11-15, rescored with the current suite. All intervening changes and host variation can affect latency.",
        "TimingNote": "Fixed order, one repetition per question, Qwen then Phi. Times cover query execution only. CPU retention lets later generations reuse a loaded model. The runner's legacy timing note about every call loading a model is superseded by observed per-call timing.",
        "Inputs": {k: after[k] for k in identity},
        "ExcludedGoldCases": excluded, "OriginalApprovalFilesUnchanged": len(panel),
        "Q14GuardsVerified": True, "BlockedAdoptions": 0, "Models": models,
        "ProductionSourceIdenticalToStep5": unchanged_source(),
    }
    (RUN / "comparison.json").write_text(json.dumps(result, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    for model, item in models.items():
        print(model, json.dumps(item["Summary"]))
        changed = {k: [c["CaseId"] for c in item["Cases"] if not c["Cards"][k]["ClaimsMatch"] or not c["Cards"][k]["FactsMatch"]] for k in CARDS}
        print("Changed claims/facts:", changed)


if __name__ == "__main__":
    main()

