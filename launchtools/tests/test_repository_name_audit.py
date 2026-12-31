#!/usr/bin/env python3
"""Compatibility entry point for tests moved to scripts/tests."""
from pathlib import Path
import runpy
target=Path(__file__).resolve().parents[2]/"scripts"/"tests"/Path(__file__).name
runpy.run_path(str(target),run_name="__main__")
