"""Build the portable release ZIPs. Requires the .NET 10 SDK and Python 3.10+."""

import argparse
import json
import re
import shutil
import subprocess
from pathlib import Path
from zipfile import ZIP_DEFLATED, ZipFile

ROOT = Path(__file__).resolve().parents[1]
RIDS = ("win-x64", "osx-arm64", "osx-x64", "linux-x64")


def publish(project, rid, directory):
    subprocess.run(
        ["dotnet", "publish", str(ROOT / project), "-c", "Release", "-r", rid,
         "--self-contained", "true", "-o", str(directory)],
        cwd=ROOT, check=True,
    )


def frameworks(directory, assembly):
    config = json.loads((directory / f"{assembly}.runtimeconfig.json").read_text())
    return {
        framework["name"]: framework["version"]
        for framework in config["runtimeOptions"]["includedFrameworks"]
    }


def package(rid, version, output, nuget):
    name = f"ygo-omega-bots-{rid}"
    app = output / name
    launcher = output / f"launcher-{rid}"
    if app.exists() or launcher.exists() or (output / f"{name}.zip").exists():
        raise FileExistsError(f"Choose an empty output directory for {rid}.")

    publish("BotTest/BotTest.csproj", rid, app)
    publish("OmegaLauncher/OmegaLauncher.csproj", rid, launcher)
    app_frameworks = frameworks(app, "BotTest")
    if app_frameworks["Microsoft.NETCore.App"] != frameworks(launcher, "OmegaLauncher")["Microsoft.NETCore.App"]:
        raise ValueError("BotTest and OmegaLauncher must use the same bundled .NET runtime.")

    suffix = ".exe" if rid.startswith("win-") else ""
    for extension in (suffix, ".dll", ".deps.json", ".runtimeconfig.json"):
        filename = f"OmegaLauncher{extension}"
        shutil.copy2(launcher / filename, app / filename)
    for filename in ("README.md", "README.pt-BR.md"):
        shutil.copy2(ROOT / filename, app / filename)
    (app / "VERSION").write_text(version + "\n", encoding="utf-8")

    for framework, runtime_version in app_frameworks.items():
        package_root = nuget / f"{framework.lower()}.runtime.{rid}" / runtime_version
        notices = app / "third-party" / framework
        notices.mkdir(parents=True)
        for filename in ("license.txt", "third-party-notices.txt"):
            source = next(path for path in package_root.iterdir() if path.name.lower() == filename)
            shutil.copy2(source, notices)
    dependencies = json.loads((app / "BotTest.deps.json").read_text())["libraries"]
    newtonsoft = next(key.lower() for key in dependencies if key.startswith("Newtonsoft.Json/"))
    shutil.copy2(nuget / newtonsoft / "LICENSE.md", app / "third-party/Newtonsoft.Json-LICENSE.md")

    assert (app / "wwwroot/index.html").is_file()
    assert (app / f"BotTest{suffix}").is_file()
    archive = output / f"{name}.zip"
    with ZipFile(archive, "w", ZIP_DEFLATED) as zipped:
        for path in sorted(app.rglob("*")):
            if path.is_file():
                zipped.write(path, path.relative_to(output))
    with ZipFile(archive) as zipped:
        if zipped.testzip() is not None:
            raise OSError(f"ZIP verification failed for {archive}.")
    print(f"{archive} ({archive.stat().st_size:,} bytes)", flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("version", help="Release version without the v prefix")
    parser.add_argument("--output", type=Path, default=ROOT / "dist")
    parser.add_argument("--rid", action="append", choices=RIDS)
    args = parser.parse_args()
    if re.fullmatch(r"(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)", args.version, re.ASCII) is None:
        parser.error("Use a three-part version such as 0.2.0.")

    packages = subprocess.check_output(
        ["dotnet", "nuget", "locals", "global-packages", "--list"], text=True,
    ).strip().split(": ", 1)[1]
    for rid in args.rid or RIDS:
        package(rid, args.version, args.output.resolve(), Path(packages))


if __name__ == "__main__":
    main()
