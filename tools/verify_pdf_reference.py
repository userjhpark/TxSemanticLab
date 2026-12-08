"""Create an independent, local-only PDF reference for the opt-in integration test.

Uses bundled pdfplumber, not the C# extractor/chunker. Output contains private metadata;
always place it under an ignored Data directory. No network operations are performed.
"""
import argparse
import hashlib
import json
from pathlib import Path
import re
import pdfplumber

parser = argparse.ArgumentParser()
parser.add_argument("pdf", type=Path)
parser.add_argument("output", type=Path)
parser.add_argument("--body-start", type=int, required=True)
args = parser.parse_args()
if "Data" not in args.output.parts:
    parser.error("Reference must be written beneath an ignored Data directory")

articles = []
scope = "main"
last = None
last_page = None
with pdfplumber.open(args.pdf) as pdf:
    for page_no, page in enumerate(pdf.pages, 1):
        if page_no < args.body_start:
            continue
        # Crop out the visual masthead after reviewing the physical page layout.
        text = page.crop((0, 100, page.width, page.height - 35)).extract_text() or ""
        for line in text.splitlines():
            article = re.match(r"^제\s*(\d+)\s*조(?:\s*의\s*(\d+))?\s*[(（]([^）)]+)[)）]", line)
            boundary = re.match(r"^제\s*\d+\s*장\s|^부\s*칙\s*$", line)
            if article or boundary:
                if last:
                    last["PageEnd"] = last_page
                    last = None
                if re.match(r"^부\s*칙\s*$", line):
                    scope = "supplement/1"
                if article:
                    number = article[1] + ("-" + article[2] if article[2] else "")
                    last = {"Scope": scope, "Number": number, "Title": article[3].strip(),
                            "PageStart": page_no, "PageEnd": page_no}
                    articles.append(last)
            if last:
                last_page = page_no
                last["PageEnd"] = page_no
    result = {"Pages": len(pdf.pages), "BodyStartPage": args.body_start,
              "FileSha256": hashlib.sha256(args.pdf.read_bytes()).hexdigest(), "Articles": articles}
args.output.parent.mkdir(parents=True, exist_ok=True)
args.output.write_text(json.dumps(result, ensure_ascii=False, indent=2), encoding="utf-8")
print(f"Local reference created: {result['Pages']} pages, {len(articles)} article locations; no body text printed.")
