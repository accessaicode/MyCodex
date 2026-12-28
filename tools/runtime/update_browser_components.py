"""Review a new signed x64 package in a disposable checkout. Never publish from here."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import uuid
import zipfile

ROOT = Path(__file__).resolve().parents[2]
TOOLS = Path("tools/runtime")
SOURCE, BROWSER, HOST = "browser-source.json", "browser-use-bundle.json", "browser-extension-host.json"
PINS = (BROWSER, HOST, SOURCE)
FEED = "https://persistent.oaistatic.com/codex-app-prod"
TEST_PROJECT = "tests/MyCodex.Application.Tests/MyCodex.Application.Tests.csproj"


def read(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def write(path, data):
    path.write_bytes((json.dumps(data, indent=2) + "\n").encode())


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest().upper()


def download(url, *options):
    # Only exact official URLs. curl does not follow redirects.
    return subprocess.check_output(["curl.exe", "-q", "--fail", "--silent", "--show-error", "--retry", "2",
                                    "--proto", "=https", "--connect-timeout", "20", "--max-time", "900", *options, url])


def select_release(feed, current):
    version = feed["packageVersion"]
    if feed["schemaVersion"] != 1 or not re.fullmatch(r"[0-9]+(?:\.[0-9]+){3}", version):
        raise ValueError("Unexpected official release feed")
    urls = [item["downloadUrl"] for item in feed["packages"] if item["architecture"] == "x64"]
    if urls != [f"{FEED}/releases/{version}/ChatGPT-x64.msix"]:
        raise ValueError("Expected one official Windows x64 package")
    if tuple(map(int, version.split("."))) < tuple(map(int, current.split("."))):
        raise ValueError("Refusing to downgrade the official package")
    return version, urls[0]


def latest_release(current):
    return select_release(json.loads(download(FEED + "/windows-release.json")), current)


def scheduled_update_needed():
    current = read(ROOT / TOOLS / SOURCE)["packageVersion"]
    version, _ = latest_release(current)
    if version == current:
        print(f"Already reviewed {version}.")
        return False
    endpoint = "repos/{owner}/{repo}/pulls?base=main&state=open&per_page=100"
    pages = subprocess.check_output(["gh", "api", "--paginate", "--slurp", endpoint], cwd=ROOT)
    branch = rf"automation/browser-components-{re.escape(version)}-[0-9A-F]{{12}}"
    for page in json.loads(pages):
        for pr in page:
            head = pr["head"]
            if not head["repo"] or head["repo"]["id"] != pr["base"]["repo"]["id"]:
                continue
            if re.fullmatch(branch, head["ref"]):
                print(f"Already reviewing {version} in PR #{pr['number']}.")
                return False
    print(f"Checking browser components in {version} (current package {current}).")
    return True


def windows_build_env():
    # Windows PowerShell must rebuild its module path when pwsh launches Python, including through build.bat.
    return {key: value for key, value in os.environ.items() if key.upper() != "PSMODULEPATH"}


def powershell(root, script, *args):
    subprocess.run(["powershell.exe", "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script, *args],
                   cwd=root, env=windows_build_env(), check=True)


def snapshot(work):
    names = subprocess.check_output(["git", "ls-files", "-z"], cwd=ROOT).decode("utf-8").split("\0")
    # Include newly added preparation scripts during local development before the first commit.
    names.extend(p.relative_to(ROOT).as_posix() for p in (ROOT / TOOLS).glob("*.ps1"))
    for name in sorted(set(filter(None, names))):
        src = ROOT / name
        if Path(name).anchor or src.resolve() != src or not src.is_file():
            raise ValueError(f"Unsafe or missing source file: {name}")
        dest = work / name
        dest.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(src, dest)


def next_id(value, prefix):
    if not re.fullmatch(prefix + "[0-9]+", value):
        raise ValueError("Invalid component generation")
    return prefix + str(int(value[1:]) + 1)


def inventory(work, payload):
    tools = work / TOOLS
    runtime = payload / "browser"
    modules = runtime / "bin/node_modules/@oai"
    manifest = read(runtime / "manifest.json")
    plugin = read(payload / "plugin.json")
    browser, host = read(tools / BROWSER), read(tools / HOST)
    old_hash = browser["manifestSha256"]
    browser.update(runtimeVersion=manifest["runtime_archive_version"], nodeVersion=manifest["node_version"],
                   browserVersion=read(modules / "browser-desktop/package.json")["version"],
                   cuaReplVersion=read(modules / "cua-repl/package.json")["version"])
    if plugin["name"] != "chrome" or not re.fullmatch(r"[0-9]+(?:\.[0-9]+)+", plugin["version"]):
        raise ValueError("Unexpected Chrome plugin")
    for name in ("runtimeVersion", "nodeVersion", "browserVersion", "cuaReplVersion"):
        if not re.fullmatch(r"[0-9A-Za-z._+-]{1,80}", browser[name]):
            raise ValueError(f"Unexpected {name}")
    # Compare with the old ID first. The ID itself is part of the inventory hash.
    def calculate():
        write(tools / BROWSER, browser)
        powershell(work, TOOLS / "prepare-browser-use-runtime.ps1", "-InventoryRoot", runtime, "-UpdatePin")
        return read(tools / BROWSER)
    browser = calculate()
    if browser["manifestSha256"] != old_hash:
        browser["bundleId"] = next_id(browser["bundleId"], "b")
        browser = calculate()
    native = payload / "host/extension-host.exe"
    sha = digest(native)
    if sha != host["sha256"]:
        host["bundleId"] = next_id(host["bundleId"], "h")
    host.update(pluginVersion=plugin["version"], size=native.stat().st_size, sha256=sha)
    write(tools / HOST, host)
    powershell(work, TOOLS / "prepare-browser-extension-host.ps1", "-VerifyRoot", native.parent)
    return browser, host


def pack(payload, output):
    with zipfile.ZipFile(output, "x") as archive:
        for folder in ("browser", "host"):
            for path in sorted((payload / folder).rglob("*")):
                if not path.is_file():
                    continue
                # Keep timestamps and checkout paths out of the release hash.
                entry = zipfile.ZipInfo(path.relative_to(payload).as_posix())
                entry.compress_type = zipfile.ZIP_DEFLATED
                with path.open("rb") as src, archive.open(entry, "w") as dest:
                    shutil.copyfileobj(src, dest)
    return digest(output)


def validate(work, browser, host):
    def run(*cmd):
        subprocess.run(cmd, cwd=work, env=windows_build_env(), check=True)

    powershell(work, "tests/tools/BrowserUsePayload.Tests.ps1")
    run("dotnet", "restore", TEST_PROJECT, "-p:Platform=x64")
    # There are no expanded components in this checkout. Exercise the real build's ZIP restore.
    run(work / "build.bat")
    release = work / "Release/runtime"
    native = release / "browser-host" / host["bundleId"]
    powershell(work, TOOLS / "prepare-browser-use-runtime.ps1", "-VerifyRoot", release / "browser" / browser["bundleId"])
    powershell(work, TOOLS / "prepare-browser-extension-host.ps1", "-VerifyRoot", native)
    cli, = (release / "codex").rglob("codex.exe")
    for name in ["Test-BrowserAccessHost", "Test-BrowserUseControl"]:
        run("node.exe", f"tools/diagnostics/{name}.mjs")
    run("node.exe", "tools/diagnostics/Test-BrowserRuntime.mjs", "--codex", cli, "--check-tool-routing")
    run(sys.executable, "-B", "tools/diagnostics/Test-BrowserExtensionHost.py", "--host", native / "extension-host.exe")
    run(sys.executable, "-B", "tools/diagnostics/Test-BrowserThreadBinding.py", "--codex", cli)
    run(sys.executable, "-B", "tools/diagnostics/Test-BrowserPluginSetup.py", "--codex", cli, "--marketplace", "Release/browser-use")
    tests = ("dotnet", "test", TEST_PROJECT, "-c", "Debug", "-p:Platform=x64", "--no-restore", "-v:minimal")
    run(*tests, "--filter", "FullyQualifiedName~BrowserUse|FullyQualifiedName~BrowserControl|FullyQualifiedName~BrowserExtension|"
        "FullyQualifiedName~RetiredDesktopIntegration|FullyQualifiedName~McpToolApproval|FullyQualifiedName~ProtocolCapabilities")
    run(*tests, "--no-build", "--filter", "FullyQualifiedName~BrowserControlFreshSetupIntegrationTests|"
        "FullyQualifiedName~BrowserUseHostProcessIntegrationTests")
    powershell(work, "tests/tools/BrowserUseInstaller.Tests.ps1", "-SourceDir", work / "Release", "-FullBundle")


def apply_update(work, original, archive, sha):
    tools = ROOT / TOOLS
    if any((tools / name).read_bytes() != data for name, data in original.items()):
        raise RuntimeError("Component pins changed during validation")
    cache = ROOT / "temp/browser-components"
    if cache.resolve() != cache:
        raise ValueError("Linked component cache")
    cache.mkdir(exist_ok=True)
    archive.replace(cache / f"{sha}.zip")
    replaced = []
    try:
        for name in PINS:
            if (work / TOOLS / name).read_bytes() != original[name]:
                (work / TOOLS / name).replace(tools / name)
                replaced.append(name)
        powershell(ROOT, TOOLS / "prepare-browser-components.ps1")
    except BaseException:
        for name in replaced:
            backup = work / name
            backup.write_bytes(original[name])
            backup.replace(tools / name)
        raise


def update(msix, rebuild):
    tools = ROOT / TOOLS
    old = read(tools / SOURCE)
    version, url = latest_release(old["packageVersion"])
    if old["packageVersion"] == version and not rebuild:
        print(f"Already reviewed {version}.")
        return
    original = {name: (tools / name).read_bytes() for name in PINS}
    temp = ROOT / "temp"
    if temp.resolve() != temp:
        raise ValueError("Linked temporary root")
    temp.mkdir(exist_ok=True)
    # Windows' owner-only tempfile ACL prevents the sandboxed Node kernel from reading its modules.
    work = temp / ("bc-" + uuid.uuid4().hex[:12])
    work.mkdir()
    try:
        snapshot(work)
        if msix is None:
            msix = work / "ChatGPT-x64.msix"
            print(f"Downloading official x64 package {version}...", flush=True)
            download(url, "--output", msix)
        msix_sha = digest(msix)
        if version == old["packageVersion"] and msix_sha != old["msixSha256"]:
            raise ValueError("Official package changed under an existing version")
        payload = work / "payload"
        powershell(work, TOOLS / "expand-browser-package.ps1", "-ArchivePath", msix, "-Destination", payload,
                   "-Sha256", msix_sha, "-PackageVersion", version)
        browser, host = inventory(work, payload)
        if browser == read(tools / BROWSER) and host == read(tools / HOST) and not rebuild:
            print("No browser component changes.")
            return
        manifest = read(payload / "browser/bundle.json")
        print(f"{version}: {browser['bundleId']} / {host['bundleId']}, {len(manifest['files'])} retained files", flush=True)
        cache = work / "temp/browser-components"
        cache.mkdir(parents=True)
        package = cache / "browser-components.zip"
        sha = pack(payload, package)
        archive = package.rename(cache / f"{sha}.zip")
        write(work / TOOLS / SOURCE, dict(packageVersion=version, msixSha256=msix_sha, archiveSha256=sha))
        validate(work, browser, host)
        apply_update(work, original, archive, sha)
        print(f"Verified {version}. Compact archive: temp/browser-components/{sha}.zip")
    finally:
        if work.resolve() != work or work.parent != ROOT / "temp":
            raise ValueError("Unsafe browser validation cleanup path")
        shutil.rmtree(work)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--msix", type=Path, help="Use an already downloaded copy of the current official MSIX")
    parser.add_argument("--rebuild", action="store_true", help="Rebuild a missing release even if the feed version matches")
    parser.add_argument("--check-schedule", action="store_true", help="Only check whether the daily review is needed")
    args = parser.parse_args()
    if args.check_schedule:
        if not scheduled_update_needed() and os.getenv("GITHUB_OUTPUT"):
            with open(os.environ["GITHUB_OUTPUT"], "a", encoding="utf-8") as output:
                print("skip=true", file=output)
    else:
        update(args.msix.absolute() if args.msix else None, args.rebuild)
