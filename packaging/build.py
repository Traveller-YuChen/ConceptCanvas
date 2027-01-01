"""Create the v0.07 per-user x64 MSI from the tracked working files."""
from pathlib import Path
from tempfile import TemporaryDirectory
from subprocess import run, check_output
import shutil
import sys

here = Path(__file__).resolve().parent
repo = here.parent
name = "ConceptCanvas-0.07-win-x64.msi"
out = repo / "ConceptCanvas" / "artifacts" / name
if out.exists():
    raise SystemExit(f"请先移走旧安装包 {out}")
paths = check_output(["git", "-C", repo, "ls-files", "-z", "--", "ConceptCanvas", "LICENSE"])
out.parent.mkdir(exist_ok=True)
with TemporaryDirectory(dir=out.parent, prefix="cc-") as temp:
    work = Path(temp)
    for rel in paths.decode().rstrip(chr(0)).split(chr(0)):
        src = repo / rel
        if not src.resolve().is_relative_to(repo) or any(x.lower() in
                ("bin", "obj", ".runtime-data", "artifacts", ".vs") for x in Path(rel).parts):
            raise SystemExit(f"请检查打包范围 {rel}")
        dst = work / "packsrc" / rel
        dst.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(src, dst)
    run(["pwsh", "-NoProfile", "-File", here / "Compile.ps1"], cwd=work, check=True)
    shutil.copyfile(here / "Readme.txt", work / "payload" / "Readme.txt")
    run([sys.executable, here / "cab.py"], cwd=work, check=True)
    cab = run(["makecab.exe", "/F", "cc.ddf"], cwd=work, stdout=-1)
    if cab.returncode:
        raise SystemExit(cab.stdout[-900:].decode("mbcs", errors="replace"))
    run([sys.executable, here / "msi.py"], cwd=work, check=True)
    with out.open("xb") as target, (work / name).open("rb") as source:
        shutil.copyfileobj(source, target)
    print(out)
