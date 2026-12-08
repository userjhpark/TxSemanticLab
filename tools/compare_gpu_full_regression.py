"""Compare the two local GPU runs with the matching CPU observations."""
import json
from pathlib import Path

from compare_cpu_full_regression import (
    BLOCKED, CARDS, ROOT, digest, pair, read, same_items, steps, summarize,
    unchanged_source,
)

RUN = ROOT / "Data/verification/gpu-full-regression/20261119"
CPU = ROOT / "Data/verification/cpu-full-regression/20261119/evaluation/results.json"
REASONING = ROOT / "Data/verification/parental-extension-reasoning/20261118"
MODELS = ("Qwen3", "Phi4Mini")
KEYS = ("FileSha256", "SuiteSha256", "SnapshotId", "IndexGeneration", "CorpusFingerprint",
        "ApprovalGeneration", "ApprovedSources")


def compare_cards(before, after):
    cards = {}
    for kind in CARDS:
        left, right = before[kind], after[kind]
        row = {key + "Match": left[key] == right[key]
               for key in ("Status", "Message", "Warnings", "Reasoning")}
        for key in ("Claims", "Facts", "Evidence"):
            row[key + "Match"] = left[key] == right[key]
            row[key + "SameItems"] = same_items(left[key], right[key])
            if not row[key + "Match"]:
                row[key] = pair(left[key], right[key])
        unknown = lambda card: sorted({item for fact in card["Facts"] for item in fact["UnconfirmedItems"]})
        row["UnconfirmedItems"] = pair(unknown(left), unknown(right))
        cards[kind] = row
    return cards


def main():
    cpu, gpu = read(CPU), read(RUN / "evaluation/results.json")
    for key in KEYS:
        if cpu[key] != gpu[key]:
            raise ValueError("Evaluation inputs differ: " + key)
    assert gpu["SuiteSha256"] == digest(ROOT / "Data/Evaluation/current/q01-q15.json")
    approvals = read(REASONING / "approval-before-hashes.json")
    assert all(digest(Path(path)) == expected for path, expected in approvals.items())
    assert len(cpu["Observations"]) == len(gpu["Observations"]) == 30
    suite = {case["Id"]: case for case in gpu["Suite"]["Cases"]}
    assert set(suite) == {f"Q{i:02}" for i in range(1, 16)}
    excluded = sorted(k for k, c in suite.items() if not c["AccuracyEligible"])
    assert excluded == [f"Q{i:02}" for i in range(1, 6)]
    approved_generations = {s["DatasetId"]: s["GenerationId"] for s in gpu["ApprovedSources"]}

    results = {}
    for model in MODELS:
        left = {r["CaseId"]: r for r in cpu["Observations"] if r["ConfigurationId"] == f"{model}-Cpu-SQLite"}
        right = {r["CaseId"]: r for r in gpu["Observations"] if r["ConfigurationId"] == f"{model}-GpuPreferred-SQLite"}
        assert set(left) == set(right) == set(suite)
        cases = []
        for case in sorted(suite):
            old, new = left[case], right[case]
            a, b = old["Execution"], new["Execution"]
            assert a["Request"]["Question"] == b["Request"]["Question"] == suite[case]["Question"]
            assert b["Conversation"] is None and b.get("AnnualLeave") is None and b.get("StructuredDate") is None
            assert a["RdfIntentStrategy"] == b["RdfIntentStrategy"] == "NoExplicitArticle"
            assert [s["Purpose"] for s in b["GenerationSteps"]] == ["PdfAnswer", "RdfAnswer"]
            assert len(steps(new)) == 2
            for persisted, current in zip(steps(old), steps(new), strict=True):
                assert persisted["Device"] == "Cpu" and not persisted["CpuFallback"]
                for key in ("Model", "Repository", "Revision", "ConfigurationHash"):
                    assert persisted[key] == current[key], key
                if current["CpuFallback"]:
                    assert current["Device"] == "Cpu" and current["FallbackReason"]
                    assert current["ExecutionProvider"] == "CPUExecutionProvider"
                else:
                    assert current["Device"] == "Cuda"
                    assert current["ExecutionProvider"] == "CUDAExecutionProvider"
            for evidence in b["Rdf"]["Evidence"]:
                source = evidence["RdfSource"]
                assert source["RuleId"] not in BLOCKED
                assert approved_generations[source["DatasetId"]] == source["DatasetVersionId"]
            reason = b["Integrated"].get("Reasoning")
            if case == "Q14":
                old_reason = a["Integrated"]["Reasoning"]
                assert reason and reason["Status"] == "GeneralRuleSupported" and reason["TotalMonths"] == 18
                assert not reason["PersonalEligibilityDecided"] and len(reason["Alternatives"]) == 3
                assert set(reason["AdditionalChecks"]) == set(old_reason["AdditionalChecks"])
                assert {x["RuleId"] for x in reason["Alternatives"]} == {x["RuleId"] for x in old_reason["Alternatives"]}
                assert set(reason["EvidenceIds"]) <= {e["Id"] for e in b["Integrated"]["Evidence"]}
            else:
                assert reason is None
            cases.append({"CaseId": case, "Cards": compare_cards(a, b),
                          "MeasurementsMatch": old["Answers"] == new["Answers"],
                          "Measurements": pair(old["Answers"], new["Answers"]),
                          "BindingsMatch": a["EvidenceBindings"] == b["EvidenceBindings"],
                          "RdfTraceMatch": a["RdfTrace"] == b["RdfTrace"],
                          "WallSeconds": pair(old["EndToEndMilliseconds"] / 1000, new["EndToEndMilliseconds"] / 1000),
                          "GpuRunCalls": [{"Purpose": s["Purpose"], **{k: s["Execution"][k] for k in
                                           ("Device", "ExecutionProvider", "CpuFallback", "FallbackReason")}}
                                          for s in b["GenerationSteps"]],
                          "SourceValidationFailures": new.get("SourceValidationFailures", {})})
        summary = {"CPU": summarize(list(left.values())), "GPU": summarize(list(right.values()))}
        calls = [c for case in cases for c in case["GpuRunCalls"]]
        summary["GPU"]["CudaCalls"] = sum(c["Device"] == "Cuda" for c in calls)
        summary["GPU"]["CpuFallbacks"] = sum(c["CpuFallback"] for c in calls)
        results[model] = {"Summary": summary, "Cases": cases}

    profiles = read(RUN / "kernel-diagnostic/cuda-profiled-model-switch.json")
    kernel_proof = {model: [r["CudaMatMulNBitsEvents"] for r in profiles if r["result"]["Repository"] in
                           {s["Repository"] for row in gpu["Observations"] if row["ConfigurationId"].startswith(model)
                            for s in steps(row)}] for model in MODELS}
    assert all(counts and all(n > 0 for n in counts) for counts in kernel_proof.values())
    result = {"CPUReference": str(CPU.relative_to(ROOT)), "Inputs": {k: gpu[k] for k in KEYS},
              "ExcludedGoldCases": excluded, "OriginalApprovalFilesUnchanged": len(approvals),
              "ProductionSourceFilesUnchanged": unchanged_source(),
              "BlockedRuleAdoptions": 0, "Q14GuardsVerified": True,
              "SyntheticCudaMatMulNBitsEvents": kernel_proof, "Models": results}
    (RUN / "comparison.json").write_text(json.dumps(result, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    for model, item in results.items():
        print(model, json.dumps(item["Summary"]))
        for case in item["Cases"]:
            for kind, card in case["Cards"].items():
                changed = [key for key, value in card.items() if key.endswith("Match") and value is False]
                if changed:
                    print(case["CaseId"], kind, changed, "same claim/fact/evidence content",
                          [card[key + "SameItems"] for key in ("Claims", "Facts", "Evidence")])
            if not case["MeasurementsMatch"]:
                print(case["CaseId"], "SCORING CHANGED")
    print("CUDA kernel events", kernel_proof)


if __name__ == "__main__":
    main()

