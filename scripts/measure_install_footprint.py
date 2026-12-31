#!/usr/bin/env python3
"""Measure a PAS checkout without downloading or installing dependencies."""
from __future__ import annotations
import argparse, os, subprocess, sys
from pathlib import Path
RUNTIME_DIRECTORIES=("Data","Models","Output","dlbackend","src/bin")
def git_output(root:Path,*args:str)->str:
    return subprocess.run(["git","-C",str(root),*args],check=True,stdout=subprocess.PIPE,stderr=subprocess.PIPE,text=True).stdout.strip()
def repository_root(start:Path)->Path:
    return Path(git_output(start,"rev-parse","--show-toplevel")).resolve()
def directory_bytes(path:Path)->int:
    if not path.exists() or path.is_symlink(): return 0
    total=0
    for current,dirs,files in os.walk(path,followlinks=False):
        dirs[:]=[name for name in dirs if not (Path(current)/name).is_symlink()]
        for name in files:
            try: total+=(Path(current)/name).lstat().st_size
            except FileNotFoundError: pass
    return total
def tracked_checkout_bytes(root:Path)->tuple[int,int]:
    raw=subprocess.run(["git","-C",str(root),"ls-files","-z"],check=True,stdout=subprocess.PIPE).stdout
    total=count=0
    for item in raw.split(b"\0"):
        if not item: continue
        try: total+=(root/os.fsdecode(item)).lstat().st_size; count+=1
        except FileNotFoundError: pass
    return total,count
def format_size(size:int)->str: return f"{size/1_000_000:.2f} MB ({size/1_048_576:.2f} MiB)"
def measure(start:Path)->dict[str,object]:
    root=repository_root(start); tracked,count=tracked_checkout_bytes(root)
    git_dir=(root/git_output(root,"rev-parse","--git-common-dir")).resolve()
    git_size=directory_bytes(git_dir)
    runtime={p:directory_bytes(root/p) for p in RUNTIME_DIRECTORIES if (root/p).exists()}
    return {"root":root,"tracked_files":count,"tracked_bytes":tracked,"git_bytes":git_size,"checkout_total_bytes":tracked+git_size,"runtime":runtime}
def main()->int:
    parser=argparse.ArgumentParser(description=__doc__); parser.add_argument("--start",type=Path,default=Path.cwd(),help="Any directory inside the checkout.")
    try: result=measure(parser.parse_args().start)
    except (OSError,subprocess.CalledProcessError) as error: print(f"Unable to measure PAS checkout: {error}",file=sys.stderr); return 2
    print(f"PAS checkout: {result['root']}"); print(f"Tracked files: {result['tracked_files']}")
    print(f"Tracked working-tree content: {format_size(result['tracked_bytes'])}")
    print(f"Git metadata/object database: {format_size(result['git_bytes'])}")
    print(f"Checkout + Git metadata: {format_size(result['checkout_total_bytes'])}")
    if result["runtime"]:
        print("Existing runtime data (reported separately; may overlap tracked paths):")
        for path,size in result["runtime"].items(): print(f"  {path}: {format_size(size)}")
    else: print("Runtime data: none of the standard runtime directories exist yet.")
    print("Not included: future .NET SDK/NuGet downloads, ComfyUI/Python/PyTorch, custom nodes, models, or generated outputs.")
    return 0
if __name__=="__main__": raise SystemExit(main())
