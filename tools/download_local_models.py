"""Download two pinned public ONNX GenAI CPU test models; never upload local data.

Only explicit model assets are downloaded. No Python/model repository code is executed.
"""
import argparse
from datetime import datetime, timezone
import hashlib
import json
from pathlib import Path
import time
import urllib.request

MODELS = [
    ("Qwen3-1.7B", "lokinfey/Qwen3-1.7B-ONNX-INT4-CPU", "531ac5fbaa6b2230354a8af55e0ba42221b22a75", ""),
    ("Phi4Mini", "microsoft/Phi-4-mini-instruct-onnx", "fc04c8f93df696602fd9f300a30d1bf2e3081347", "cpu_and_mobile/cpu-int4-rtn-block-32-acc-level-4/"),
]
ASSETS = {"genai_config.json", "model.onnx", "model.onnx.data", "tokenizer.json", "tokenizer_config.json",
          "special_tokens_map.json", "added_tokens.json", "config.json", "merges.txt", "vocab.json",
          "generation_config.json", "chat_template.jinja", "README.md", "LICENSE"}

def get(url):
    return urllib.request.urlopen(urllib.request.Request(url, headers={"User-Agent": "TxSemanticLab-local-model-validation"}), timeout=60)

def digest(path):
    result = hashlib.sha256()
    with path.open("rb") as stream:
        for block in iter(lambda: stream.read(1024 * 1024), b""):
            result.update(block)
    return result.hexdigest()

parser = argparse.ArgumentParser()
parser.add_argument("--output", type=Path, default=Path("Models"))
args = parser.parse_args()
for folder, repo, revision, prefix in MODELS:
    destination = args.output.resolve() / folder
    destination.mkdir(parents=True, exist_ok=True)
    with get(f"https://huggingface.co/api/models/{repo}/tree/{revision}?recursive=true") as response:
        tree = json.load(response)
    records = []
    for entry in tree:
        name = entry["path"][len(prefix):] if entry["path"].startswith(prefix) else ""
        if entry["type"] != "file" or name not in ASSETS:
            continue
        expected_hash = entry.get("lfs", {}).get("oid")
        target = destination / name
        if target.exists() and target.stat().st_size == entry["size"] and (not expected_hash or digest(target) == expected_hash):
            file_hash = digest(target)
            print(f"Verified existing {folder}/{name}", flush=True)
        else:
            temporary = target.with_name(target.name + ".part")
            print(f"Downloading {folder}/{name}: {entry['size']} bytes", flush=True)
            result = hashlib.sha256()
            count = 0
            last_message = time.monotonic()
            url = f"https://huggingface.co/{repo}/resolve/{revision}/{entry['path']}?download=true"
            with get(url) as response, temporary.open("wb") as output:
                for block in iter(lambda: response.read(1024 * 1024), b""):
                    output.write(block)
                    result.update(block)
                    count += len(block)
                    if time.monotonic() - last_message > 20:
                        print(f"{folder}/{name}: {count}/{entry['size']} bytes", flush=True)
                        last_message = time.monotonic()
            file_hash = result.hexdigest()
            if count != entry["size"] or expected_hash and file_hash != expected_hash:
                raise RuntimeError(f"Integrity mismatch: {folder}/{name}")
            temporary.replace(target)
        records.append({"Path": name, "Bytes": entry["size"], "Sha256": file_hash})
    required = {"genai_config.json", "model.onnx", "model.onnx.data", "tokenizer.json"}
    if not required.issubset({record["Path"] for record in records}):
        raise RuntimeError(f"Incomplete GenAI model assets: {folder}")
    manifest = {"Repository": repo, "Revision": revision, "VariantPath": prefix,
                "DownloadedAt": datetime.now(timezone.utc).isoformat(), "Files": records}
    (destination / "source-manifest.json").write_text(json.dumps(manifest, indent=2), encoding="utf-8")
    print(f"Ready: {folder}; {sum(record['Bytes'] for record in records)} bytes", flush=True)
