#!/usr/bin/env python3
"""Validate manual release tag against the checked-out manifest."""
import json
import os
import re
import subprocess
from pathlib import Path

root = Path(__file__).resolve().parents[1]
tag = os.environ["TAG"]
if not re.fullmatch(r"v\d+\.\d+\.\d+", tag):
    raise SystemExit("Expected tag vMAJOR.MINOR.PATCH")
version = json.loads((root / "src/PathSwitch.Run/plugin.json").read_text(encoding="utf-8"))["Version"]
if tag != f"v{version}":
    raise SystemExit("Release tag differs from plugin.json")
commit = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=root, text=True).strip()
with open(os.environ["GITHUB_OUTPUT"], "a", encoding="utf-8") as output:
    output.write(f"commit={commit}\narchive=PathSwitch-PowerToysRun-{version}-x64.zip\n")
