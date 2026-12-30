# Packaging and Release

Read this before running a full build, packaging, installer, update, or GitCode
script, before changing the authentication backend, Relay, or runtime pins, and
before adding packaged assets. Ordinary development uses the direct `dotnet`
commands in `AGENTS.md` instead.

Keep the version in `Version.props` for local builds and installers. Change it only when the maintainer requests a new version.

## Full build and packaging scripts

These scripts have side effects. Run them only when that side effect is the task.

- `build-dev.bat` and `build.bat` invoke `tools\build\Build-MyCodex.ps1`. They
  prepare the pinned authentication backend, may download the bundled Codex
  runtime, build the app and clean obsolete output. Phone access uses the official
  Cloud and Relay services. Release builds use the official HTTPS origin by
  default. Dev builds use a loopback endpoint.
- Without `-AuthenticationPackageRoot`, the build fetches the pinned GitCode
  release into `runtime\auth-core`. WSL and SSH targets download their pinned
  Unix package on demand, so bundling Unix archives is optional: pass
  `-AuthenticationUnixPackageRoot` with the three Unix archives and their target
  JSON files from the same clean source revision as the Windows package. The build
  then embeds those pins, checks archive hashes against them and checks the staged
  assembly again. Keep generated packages out of Git.
- `package.bat` builds an unsigned local installer with Inno Setup 6. It needs
  no signing access. `-SkipBuild` checks the staged payload and any bundled
  Unix pins. The installer excludes legacy Relay payloads from reused builds.
- `tools\update\Build-MyCodexRelease.ps1` builds the signed Windows installer
  and a local update manifest. See the signing instructions below.
- `tools\gitcode\Publish-GitCodeRelease.ps1` publishes to GitCode. Run it only for
  an explicitly authorized release.

## Local builds and signature verification

Run `package.bat` with Windows PowerShell 5.1 and Inno Setup 6. The selected
installation needs `Languages\ChineseSimplified.isl`. Local builds are unsigned.
No credentials or signing service are required for local packaging.

Signing requires an explicitly configured, trusted PowerShell script at the
absolute path in `MYCODEX_SIGN_TOOL`. Keep the signing tool and its credentials
outside the repository. The release checks verify that signing preserves the
payload and adds the expected publisher signature and timestamp.

Official updates require a signed installer. The client verifies the product,
publisher, certificate and version after download and immediately before
launching Setup. Before a certificate rotation, distribute the new verified
DER SHA-256 pin in `WindowsReleaseSignature.TrustedSigners` in a release
signed with the current certificate.

## Windows installation and repair

The packager writes a temporary SHA-256 inventory after payload signing and
embeds it in Setup. Use the normal packaging entry point to generate it.
Before cleaning or updating the staging tree, the packager rejects installation
markers, recovery files, links and output paths inside the source. `-SkipBuild`
requires installer maintenance protocol 2. Rebuild older staging directories.
The inventory and path-length limit use the same file selection. Signed Setup
bundles Windows x64 Codex regardless of the build machine. On ARM64 the x64
client uses the newer compatible runtime, preferring native ARM64 on a tie.

Setup holds the installation gate during maintenance. For an existing MyCodex
installation, Setup uses the client's version ordering to find the newest
directory under `runtime\codex` with `codex.exe` for the target architecture.
If it is newer than the bundled version, Setup leaves the entire Codex tree
and any existing receipt untouched, even after a manual upgrade. Setup checks
only that a newer runtime is still present before committing the update.

After an uninstall, a completed installation record for that directory lets
Setup keep a newer runtime or reuse an exact copy of the bundled one. Setup
stops before replacing files in a modified same-version directory that no
longer belongs to an installed client.

If Codex is missing or older, Setup installs the bundled version. For the same
version, Setup checks the installed files against the embedded inventory and
repairs any differences. Browser, browser host and Git checks run independently.
Matching components skip their entire compression streams. A missing, extra or
changed file in a managed component requires replacing that component. The
authentication backend follows its own stop and restart protocol every time.

After the user confirms exit and installation, the client passes the UI language,
the current installation path and `/MYCODEXUPDATE=1`. For a matching existing
installation, interactive Setup skips task selection and advances once from the
Ready page. Manual launches keep the wizard. Setup owns the startup lock and
requests a coordinated exit. A save refusal stops the update. When some
targets respond and others cannot be inspected, or an older client reports
an ambiguous failure, Setup stops if files remain in use. After normal exit
or when all targets are blocked, Setup asks before forcing this installation's
remaining clients and runtimes to close. The in-app command never requests
forced closure.

After checking the files, the installer or the verified in-app Codex updater
records the package digest, version and architecture in a Windows user-protected
receipt under `runtime\codex`. The receipt can identify local changes.
Setup never issues a receipt for a newer runtime it skipped. No runtime download
is required during installation.

The installer moves components being replaced into `.mc-backup` on the same
volume, backs up existing application files, and verifies the installed payload
before writing the exit marker, shortcuts and uninstall registration.
Running Codex versions are kept until they can be safely retired. If copying
or verification fails or Setup is cancelled,
Setup attempts to restore the originals before resuming authentication.
Preserve a leftover backup and the Setup log after an interrupted rollback.
The next installation stops when it finds a pending backup. A verified commit
renames the transaction ID to `.mc-backup\cleanup.id`. If cleanup is interrupted,
phone wake can resume and the next installation retries cleanup before staging.

Setup logs include maintenance and component timings and identify reused
components. Run `tests\tools\InstallerStaging.Tests.ps1` for packaging checks.
For isolated installation checks run `tests\tools\AuthenticationMaintenance.Tests.ps1`,
`InstallationTargets.Tests.ps1`, `UninstallTargets.Tests.ps1`,
`ResourceGuardDiagnostics.Tests.ps1` and `BrowserUseInstaller.Tests.ps1`.
The scripts that compile Setup accept `-IsccPath`.

## Authentication backend

Release preparation validates the pinned backend identity and runs its version
probe on the build machine. On the user's computer, Setup verifies the installed
backend files against its own payload hashes without running that probe.
Authentication prepare, recovery and uninstall use the compiled
`MyCodex.exe --authentication-maintenance` entry and the application's existing
backend transport. Uninstall keeps the registrations until the final resource
check passes. Cancelling a reinstall can restore a backup only from an
unfinished transaction.

Setup records the expected package before replacing files. Missing or damaged
files still fail installation. A backend restart failure after successful file
installation leaves a pending recovery record and a completed installation;
application startup retries the stopped targets and registered routes. A pending
post-copy recovery never restores an older backend beside the new application.
Logs remain under `%LOCALAPPDATA%\MyCodex\authentication-updates`.

During preparation, missing current and legacy backend executables let Setup
skip process discovery. Otherwise Setup checks Windows process paths first.
Only a possible local match needs WMI to verify the owner and arguments.
Preparation exit code 3 means the process could not be verified, and 4 means a
legacy backend is running. The Setup log names the maintenance log in
`diagnostics=`. Process query failures there include the exception type and
numeric error code without the command line.

After building the tests, verify the compiled path and the isolated production
installer with `powershell -NoProfile -ExecutionPolicy Bypass -File
tests\tools\AuthenticationMaintenance.Tests.ps1`. Its synthetic payload covers
interruption before the first Finalize log entry, without accessing real accounts.

For backend version changes, see the [authentication build guide](https://github.com/accessaicode/MyCodex-auth-host/blob/main/docs/mycodex-auth-release.md).
Use verified artifacts from a single release for all platforms.

## Distribution

- `updates\stable.json` is the app manifest distribution file and may lag
  `Version.props` between releases. New clients discover bundled runtime updates
  directly from stable npm metadata and prefer verified npmmirror downloads;
  the manifest's runtime entries remain for older clients. When the official
  registry is unreachable and the metadata itself comes from npmmirror, the
  client accepts its hash only with npm's registry signature over it. The npm
  public key is pinned in `CodexRuntimePackageClient`; add the new key there
  when npm rotates it. Runtime archives are
  no longer uploaded to GitCode.
- GitCode is only a public distribution repository for manifests and packages.
  The source repository never gets a `gitcode` remote.
- `.gitcode\workflows\update-verify.yml` validates the update JSON shape.
- Build the Windows installer on Windows. Hosted GitCode Linux runners suit
  manifest validation and other platform-neutral checks only.
- `.github\workflows\ci.yml` does not run on pushes to `main`. Run it by hand
  (`gh workflow run ci.yml --ref main`) and see it pass before releasing.

## Packaged assets

The WinForms project copies or embeds shipped assets (the donate image, `tts`
screen reader libraries, `sound` files, and the `help` manuals). When adding one,
update `src\MyCodex.WinForms\MyCodex.WinForms.csproj` on purpose and match the
existing `CopyToOutputDirectory` behavior.

## Browser-only control runtime

Full builds call `tools/runtime/prepare-browser-components.ps1` to verify or
restore the two pinned browser directories. Keep `browser-source.json`,
`browser-use-bundle.json` and `browser-extension-host.json` together when
reviewing or rolling back a dependency change. See
[Browser Use runtime](browser-use-runtime.md) for the offline checks,
official-package fallback, daily update checks and manual review.

Application builds ship `runtime/browser` and `runtime/browser-host`, with MyCodex's
authorization host at `browser-use-host`, separate from the strictly verified
`browser-use` plugin package. The retired desktop `runtime/cua` bundle
and `computer-use` host are neither prepared nor packaged. Full build/package
scripts remove their stale output directories; the installer also excludes them
and removes the previous installed host after the existing process-exit checks.
Browser bundles from `b7` on copy only the paths listed in `retainedPaths` of
`tools\runtime\browser-use-bundle.json`; everything else in the official runtime,
including `@oai/sky` and `@oai/cua/bin/`, stays out. Preparation, `-VerifyRoot` and
the application loader reject any file outside that list, and the desktop
directories even if the list names them. A list entry that matches no file fails
preparation, so review the upstream layout before changing the list. Retained files
keep their original bytes and inventory/signature validation. Full build and
installer preparation remove older browser bundles and stale desktop files from
output; project and installer copy rules also exclude both desktop binary directories.
Run `tests/tools/BrowserUseInstaller.Tests.ps1 -SourceDir <build-output>` for the
isolated browser-payload installation path fixture.
