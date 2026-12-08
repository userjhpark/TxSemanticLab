"""Compare local extraction against manually transcribed samples; never send data."""
import argparse
import hashlib
import json
from pathlib import Path
import re
import unicodedata

parser = argparse.ArgumentParser()
parser.add_argument("registry", type=Path)
parser.add_argument("document_id")
parser.add_argument("samples", type=Path)
parser.add_argument("output", type=Path)
args = parser.parse_args()
if "Data" not in args.output.parts:
    parser.error("Audit must be written beneath an ignored Data directory")
folder = args.registry / hashlib.sha256(args.document_id.encode("utf-8")).hexdigest()
version = json.loads((folder / "current.json").read_text("utf-8"))
snapshot = json.loads((folder / "versions" / version / "manifest.json").read_text("utf-8"))
samples = json.loads(args.samples.read_text("utf-8"))
chunks = {chunk["ProvisionId"]: chunk for chunk in snapshot["Chunks"]}

def normalize(text):
    return re.sub(r"\s+", "", unicodedata.normalize("NFC", text))

checks = []
for index, sample in enumerate(samples, 1):
    chunk = chunks[args.document_id + "/main/article/" + str(sample["ArticleNo"])]
    checks.append({"Sample": index, "ArticleNo": sample["ArticleNo"],
                   "PageStart": chunk["PageStart"], "PageEnd": chunk["PageEnd"],
                   "Matches": normalize(sample["Expected"]) in normalize(chunk["Content"])})
matched = sum(check["Matches"] for check in checks)
report = {"SnapshotId": version, "Samples": len(checks), "Matched": matched,
          "Mismatched": len(checks) - matched, "Status": "NeedsHumanReview",
          "Scope": "Manual spot checks only; not a full transcription accuracy estimate.", "Checks": checks}
args.output.parent.mkdir(parents=True, exist_ok=True)
args.output.write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding="utf-8")
print(f"Local visual spot-checks: {matched}/{len(checks)} matched, {len(checks)-matched} mismatched. Human review required.")
