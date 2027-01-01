"""Create the v0.07.1 portable x64 ZIP from the tracked working files."""
from pathlib import Path
from tempfile import TemporaryDirectory
from subprocess import run, check_output
import shutil
from zipfile import ZipFile, ZIP_DEFLATED

here = Path(__file__).resolve().parent
repo = here.parent
name = "ConceptCanvas-v0.07.1-Portable-win-x64.zip"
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
    payload = work / "payload"
    shutil.copyfile(here / "Readme.txt", payload / "先读我.txt")
    source = work / "packsrc"
    with ZipFile(payload / "Source.zip", "w", ZIP_DEFLATED) as archive:
        for rel in paths.decode().rstrip(chr(0)).split(chr(0)):
            archive.write(source / rel, rel)
        for item in ("build.py", "Compile.ps1", "Readme.txt"):
            archive.write(here / item, "packaging/" + item)
    with ZipFile(work / name, "w", ZIP_DEFLATED, compresslevel=6) as archive:
        for f in sorted(payload.rglob("*")):
            if f.is_file():
                archive.write(f, "ConceptCanvas/" + f.relative_to(payload).as_posix())
    with ZipFile(work / name) as archive:
        if archive.testzip() is not None:
            raise RuntimeError("压缩包校验失败")
    with out.open("xb") as target, (work / name).open("rb") as package:
        shutil.copyfileobj(package, target)
    print(out)
