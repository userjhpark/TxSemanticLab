"""Stage-07 verification only: fetch pinned official NuGet/NVIDIA assets into ignored Data.

Does not install system software, change PATH, upload files, or execute downloaded code.
NuGet signatures are checked by restore; NVIDIA archive SHA-256 is checked here.
"""
from concurrent.futures import ThreadPoolExecutor
import hashlib
import json
from pathlib import Path
import time
import urllib.request
import zipfile

ROOT = Path("Data/verification/gpu-packages")
ROOT.mkdir(parents=True, exist_ok=True)


def download(url, target, expected=None):
    if not target.exists():
        with urllib.request.urlopen(url, timeout=60) as response:
            size = int(response.headers["Content-Length"])
        chunks = [(start, min(start + 16 * 1024 * 1024, size) - 1) for start in range(0, size, 16 * 1024 * 1024)]

        def part(bounds):
            start, end = bounds
            path = target.with_name(target.name + f".part-{start}")
            for attempt in range(5):
                completed = path.stat().st_size if path.exists() else 0
                if completed == end - start + 1:
                    return path
                if completed > end - start + 1:
                    raise RuntimeError("Invalid existing range size")
                resume = start + completed
                request = urllib.request.Request(url, headers={"Range": f"bytes={resume}-{end}"})
                try:
                    with urllib.request.urlopen(request, timeout=30) as response, path.open("ab") as output:
                        if response.status != 206 or response.headers.get("Content-Range") != f"bytes {resume}-{end}/{size}":
                            raise RuntimeError("Unexpected range response")
                        while data := response.read(64 * 1024):
                            output.write(data)
                except (OSError, TimeoutError) as error:
                    if attempt == 4:
                        raise
                    print(f"Retry {target.name} range {resume}-{end}: {type(error).__name__}", flush=True)
                    time.sleep(1 + attempt)
                    continue
                break
            if path.stat().st_size != end - start + 1:
                raise RuntimeError("Incomplete range")
            print(f"{target.name}: ready {start}-{end}", flush=True)
            return path

        with ThreadPoolExecutor(max_workers=6) as executor:
            parts = list(executor.map(part, chunks))
        temporary = target.with_suffix(target.suffix + ".partial")
        with temporary.open("wb") as output:
            for path in parts:
                with path.open("rb") as source:
                    while data := source.read(1024 * 1024):
                        output.write(data)
        temporary.replace(target)
        for path in parts:
            path.unlink()
    with target.open("rb") as source:
        digest = hashlib.file_digest(source, "sha256").hexdigest()
    if expected and digest != expected:
        raise RuntimeError(f"SHA-256 mismatch: {target}")
    print(f"Ready: {target.name} ({target.stat().st_size} bytes)", flush=True)
    return {"url": url, "file": target.name, "bytes": target.stat().st_size, "sha256": digest}


records = []
for package, version in [("microsoft.ml.onnxruntimegenai.cuda", "0.19.0"),
                         ("microsoft.ml.onnxruntime.gpu", "1.31.0"),
                         ("microsoft.ml.onnxruntime.gpu.windows", "1.31.0"),
                         ("microsoft.ml.onnxruntime.gpu.linux", "1.31.0")]:
    filename = f"{package}.{version}.nupkg"
    records.append(download(f"https://api.nuget.org/v3-flatcontainer/{package}/{version}/{filename}", ROOT / filename))

index_url = "https://developer.download.nvidia.com/compute/cudnn/redist/redistrib_9.21.0.json"
with urllib.request.urlopen(index_url, timeout=60) as response:
    index = json.load(response)
asset = index["cudnn"]["windows-x86_64"]["cuda13"]
url = "https://developer.download.nvidia.com/compute/cudnn/redist/" + asset["relative_path"]
archive = ROOT / Path(asset["relative_path"]).name
records.append(download(url, archive, asset["sha256"]))
with zipfile.ZipFile(archive) as zipped:
    for entry in zipped.infolist():
        if entry.filename.endswith("/"):
            continue
        path = Path(entry.filename)
        if path.is_absolute() or ".." in path.parts:
            raise ValueError("Unsafe archive path")
        zipped.extract(entry, ROOT / "cudnn")
(ROOT / "download-manifest.json").write_text(json.dumps(records, indent=2), encoding="utf-8")
print("Verified CUDA dependencies ready; system settings unchanged.", flush=True)
