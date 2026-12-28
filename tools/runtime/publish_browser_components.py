"""Publish only the tested ZIP and three data files from this run's read-only job."""
import os
from pathlib import Path
import re
import shutil
import subprocess
import tempfile

from update_browser_components import BROWSER, HOST, PINS, ROOT, SOURCE, TOOLS, digest, next_id, read

REPO = "accessaicode/MyCodex"
ASSET = "browser-components.zip"


def run(*cmd):
    return subprocess.check_output(cmd, cwd=ROOT, encoding="utf-8").strip()


def validate_artifact(folder):
    if {file.name for file in folder.iterdir()} != {*PINS, ASSET}:
        raise ValueError("Unexpected browser artifact contents")
    for name in (*PINS, ASSET):
        path = folder / name
        if path.resolve() != path or not path.is_file() or (name != ASSET and path.stat().st_size > 65536):
            raise ValueError("Invalid browser artifact path or size")
    info = read(folder / SOURCE)
    version = info["packageVersion"]
    if set(info) != {"packageVersion", "msixSha256", "archiveSha256"} or not re.fullmatch(r"[0-9]+(?:\.[0-9]+){3}", version):
        raise ValueError("Invalid browser source")
    current = read(ROOT / TOOLS / SOURCE)
    if tuple(map(int, version.split("."))) < tuple(map(int, current["packageVersion"].split("."))):
        raise ValueError("Browser version went backwards")
    if version == current["packageVersion"] and info["msixSha256"] != current["msixSha256"]:
        raise ValueError("Existing MSIX identity changed")
    if not re.fullmatch("[A-F0-9]{64}", info["msixSha256"]) or digest(folder / ASSET) != info["archiveSha256"]:
        raise ValueError("Invalid browser archive hash")
    for name, prefix, key in [(BROWSER, "b", "manifestSha256"), (HOST, "h", "sha256")]:
        old, new = read(ROOT / TOOLS / name), read(folder / name)
        expected = old["bundleId"] if old[key] == new[key] else next_id(old["bundleId"], prefix)
        if set(old) != set(new) or new["bundleId"] != expected or not re.fullmatch("[A-F0-9]{64}", new[key]):
            raise ValueError("Unexpected component pin change")
        if new.get("retainedPaths") != old.get("retainedPaths") or new.get("fileName") != old.get("fileName"):
            raise ValueError("The updater cannot change the allowlist or executable name")
    return version, info["archiveSha256"]


def publish(folder):
    version, sha = validate_artifact(folder)
    tag = f"browser-components-{version}-{sha[:12]}"
    branch = f"automation/{tag}"
    # A retried job must never overwrite assets that another build may already be using.
    if subprocess.run(["gh", "release", "view", tag], cwd=ROOT, stdout=subprocess.DEVNULL).returncode:
        run("gh", "release", "create", tag, str(folder / ASSET), "--target", os.environ["GITHUB_SHA"],
            "--prerelease", "--latest=false", "--title", f"Browser components {version}",
            "--notes", f"Windows x64 build dependency. SHA-256: {sha}")
    elif ASSET not in run("gh", "release", "view", tag, "--json", "assets", "--jq", ".assets[].name").splitlines():
        run("gh", "release", "upload", tag, str(folder / ASSET))
    with tempfile.TemporaryDirectory() as temp:
        run("gh", "release", "download", tag, "--pattern", ASSET, "--dir", temp)
        if digest(Path(temp) / ASSET) != sha:
            raise ValueError("The published asset did not match the tested ZIP")
    paths = [str(TOOLS / name) for name in PINS]
    for name in PINS:
        shutil.copyfile(folder / name, ROOT / TOOLS / name)
    if not run("git", "diff", "--name-only", "--", *paths):
        return
    if run("gh", "pr", "list", "--head", branch, "--state", "all", "--json", "number", "--jq", ".[].number"):
        print("A pull request already exists for this package.")
        return
    title = f"更新 Windows 浏览器组件至 {version}"
    if not run("git", "ls-remote", "--heads", "origin", f"refs/heads/{branch}"):
        run("git", "add", "--", *paths)
        run("git", "-c", "user.name=github-actions[bot]", "-c", "user.email=41898282+github-actions[bot]@users.noreply.github.com",
            "commit", "-m", title, "--", *paths)
        run("git", "push", "origin", f"HEAD:refs/heads/{branch}")
    else:
        run("git", "fetch", "origin", f"refs/heads/{branch}")
        if run("git", "diff", "--name-only", "FETCH_HEAD", "--"):
            raise ValueError("Existing automation branch differs from the verified candidate")
    body = f"""## 变更说明

从官方 Windows x64 安装包 {version} 提取浏览器运行库与扩展宿主。保留清单未变。
[精简包](https://github.com/{REPO}/releases/tag/{tag}) SHA-256 为 `{sha}`。

## 变更类型

- [x] 其他（浏览器依赖更新）

## 验证情况

- [x] 独立目录 Release 构建及精简包还原
- [x] 签名、文件哈希、浏览器授权、插件、模拟 Chrome 和 Edge 通信及安装路径测试
- [ ] 手动验证主要流程和读屏体验

## 风险与影响面

影响 Windows 浏览器控制。合并前请实际连接浏览器验证网页操作和权限提示。
"""
    try:
        print(run("gh", "pr", "create", "--base", "main", "--head", branch, "--title", title, "--body", body))
    except subprocess.CalledProcessError:
        url = f"https://github.com/{REPO}/compare/main...{branch}?expand=1"
        print(f"Could not create the pull request. Review the verified branch: {url}")
        if os.getenv("GITHUB_STEP_SUMMARY"):
            with open(os.environ["GITHUB_STEP_SUMMARY"], "a", encoding="utf-8") as summary:
                print(f"自动创建 PR 失败。[检查分支并手动创建 PR]({url})\n\n# {title}\n\n{body}", file=summary)
        raise


if __name__ == "__main__":
    if os.getenv("GITHUB_REPOSITORY") != REPO or os.getenv("GITHUB_REF") != "refs/heads/main":
        raise SystemExit("Publication is restricted to the upstream main workflow")
    publish(ROOT / "artifacts/browser-components")
