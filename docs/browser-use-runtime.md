# Browser Use runtime

MyCodex packages the reviewed external-browser runtime. The previous desktop Computer Use integration has been removed. The browser access host belongs to MyCodex; the browser service and its website, history, upload and download permission checks remain the original runtime files.

Three files under `tools/runtime` define the current Windows x64 release.

- `browser-source.json` records the official package version, full MSIX SHA-256 and compact ZIP SHA-256.
- `browser-use-bundle.json` records the runtime ID, component versions, reviewed `retainedPaths` and the inventory SHA-256.
- `browser-extension-host.json` records the native host ID, Chrome plugin version, filename, size and SHA-256.

The preparation script verifies the original Node and Node REPL Authenticode signatures when preparing the inventory. At application startup, `BrowserUseRuntimeBundle` verifies the pinned inventory, file sizes, every file hash, required entry points, package metadata, that every file is covered by `retainedPaths`, and the absence of extra files or filesystem links.

The payload uses the compact directory `runtime/browser/<bundleId>/`, with `bin/` directly below it. The bundle ID identifies a reviewed layout; component versions are in the pin and manifest. Keeping a long version directory plus an extra `cua_node/` layer caused functional JavaScript and LevelDB source paths to exceed Windows MAX_PATH in the default test build output. This layout retains only the allowlisted browser files, unchanged: Node, Node REPL and its license, `@oai/browser-desktop`, `@oai/cua-repl`, `@oai/cua` without `bin/`, and the `classic-level` dependency chain. The Sky desktop package, `@oai/cua/bin/`, image processing (`sharp`, `@img/*`), Playwright, Statsig, Corepack and the Node distribution's helper scripts are not copied. Application builds copy the prepared payloads; test project references omit them. Installer preparation computes the permitted installation-root length from the actual packaged paths and rejects longer roots before maintenance.

## Restore on a build machine

`build.bat`, `build-dev.bat` and a standalone installer build call the same Windows PowerShell 5.1 script. A new checkout can restore the pinned files without installing the official desktop app or its Chrome plugin. This command runs just the restore.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/runtime/prepare-browser-components.ps1
```

Each build verifies both pinned directories. Missing or damaged files are staged under `temp/browser-components` and repaired only after both components verify. A valid local bundle needs no browser download. On a cold build, the script uses a SHA-256-checked ZIP from the project's GitHub Releases. Its tag is `browser-components-<packageVersion>-<first 12 uppercase ZIP hash characters>` and the asset is `browser-components.zip`. If the download is unavailable, the script downloads that exact official x64 MSIX instead. A downloaded checksum mismatch stops the restore. The installer verifies its final output using each component script's read-only `-VerifyRoot` mode.

A failed Release restore stops the build. Dev keeps its existing warning behavior. Direct `dotnet build` skips dependency preparation. Generated runtime directories and cached packages stay out of Git. The low-level scripts still support explicit reviewed inputs through `-SourceRuntime` and `-SourceExecutable`.

## Review a new official release

For a manual update, use a Windows x64 development machine with Git, Python 3.11+, curl, Node, the normal build tools and Inno Setup 6. Run the updater from the repository root.

```powershell
python -B tools/runtime/update_browser_components.py
```

The updater checks the [official Windows release feed](https://persistent.oaistatic.com/codex-app-prod/windows-release.json), rejects downgrades and only accepts the exact x64 URL for that version. `--msix <file>` reuses a local copy of the latest official package. `--rebuild` also processes the current version, for example when bootstrapping a missing compact release. The same package version must retain its MSIX hash.

A disposable source copy under `temp` isolates the candidate from the working pins and build outputs. The updater checks the Microsoft Store signature, publisher, package identity, architecture, version, selected file blocks and OpenAI executable signatures. Only the reviewed paths are retained. The two generation numbers advance independently on content changes. Keep the allowlist under manual review. If an upstream layout change breaks a test, inspect the missing dependency and keep the previous pins until the new package passes. Never use `-UpdatePin` to silence an integrity error.

The updater builds from the compact ZIP, verifies the Release payload and runs the browser lifecycle, tool routing, plugin, native host, authorization, .NET and isolated installer tests. On success it applies the three pin files, caches the ZIP under `temp/browser-components/<archiveSha256>.zip` and prepares the working checkout. Run `build.bat` to refresh that checkout's Release output. Run the offline regressions with `powershell -NoProfile -ExecutionPolicy Bypass -File tests/tools/BrowserUsePayload.Tests.ps1` and `python -B tests/tools/test_browser_components.py`.

## Daily checks and manual review

[Review Windows browser components](https://github.com/accessaicode/MyCodex/actions/workflows/browser-components.yml) runs daily on `accessaicode/MyCodex` at 22:17 UTC (06:17 UTC+8) on `main`. It skips the package download and build when the official version matches the pinned version or a same-repository update PR for that version is already open against `main`. A manual run bypasses the pending review check and can rebuild a missing compact archive.

A read-only job verifies changed components. A separate job publishes the component prerelease, downloads and verifies it, then pushes the three pin files to an update branch. Only when a new PR is needed does a third job request a short-lived GitHub App token and open the PR. This job does not check out or run repository code. The workflow never approves or merges PRs.

The private `MyCodex Browser Updates` GitHub App is installed only on `accessaicode/MyCodex` with pull requests read/write and metadata read-only. Set the repository Actions variable `BROWSER_PR_APP_CLIENT_ID` to its client ID. Its [workload federation policy](https://docs.github.com/en/apps/creating-github-apps/registering-a-github-app/creating-a-workload-federation-policy-for-a-github-app) trusts only `.github/workflows/browser-components.yml` on `main` for `schedule` and `workflow_dispatch`. No private key is stored. Update the policy if the workflow path, branch, or triggers change.

If token issuance or PR creation fails, the run fails and its summary includes a link to open the PR manually, with the proposed title and description.

Before merging, review the version and hash changes, exercise real browser connection and website permissions, and check screen reader behavior. The automated probes use isolated homes and simulated browsers. To roll back a component update, restore the three pins together and rebuild.

## MyCodex integration

The `cua_repl` server uses the reviewed browser-only runtime and external-extension backend. It does not inherit the official app's desktop pipe. Explicit external-browser plugin/feature disables and managed denials are preserved. Disabling native desktop control does not itself disable an explicitly enabled external browser. The browser bundle retains only its allowlisted browser files and excludes the whole `@oai/sky` package and `@oai/cua/bin/`; the loader rejects a bundle that reintroduces either desktop payload or any file outside the allowlist. Dev, Release and installer builds omit the separate `runtime/cua` payload.

Origin, history, upload, download and full-CDP permission checks stay in the original browser service. Browser tool approvals follow the same per-thread policy as other MCP tools: Full Access (including the legacy auto-approve mode) responds with Allow once and records the automatic decision without opening a dialog or saving a site grant. Other permission modes retain the existing accessible MCP confirmation dialog. Requests that explicitly require user input, strict review, URL authentication or additional form fields remain on the existing manual path. A persistent origin decision is labelled “Always allow this site”. The signed feature gate does not grant access to all websites.

Enable the external-browser plugin in MyCodex's existing plugin management UI and install/enable its browser extension. Start this build and reconnect its runtime before resuming a previously loaded conversation; loaded threads do not accept new server configuration retroactively. If the authorization host itself restarts, reconnect to obtain a new binding and signing identity. No global configuration or official-client pipe is modified by this integration.

The official in-app browser (IAB) is not exposed by this external host. Browser internal pages, including the Edge favorites interface, cannot be claimed through the extension; a separately installed tool with the required capability may handle that interface. This is distinct from reading bookmarks data through an extension capability.

### Tool capabilities and retired desktop settings

The owned browser plugin is versioned separately from the official runtime. Browser setup refreshes the skill catalog and compares the active cached skill and plugin manifest with the verified shipped files, even when the installation source path is unchanged. App Server `plugin/installed` reports source metadata, so its version fields do not prove the installed cache is current. A stale cache is replaced through the normal plugin installation API and checked again; a matching cache is reused. This updates only `browser-use@mycodex-browser-use` and preserves independent MCP and official plugin configuration. After updating an already loaded session, reconnect when current work finishes to refresh its skill catalog.

MyCodex adds a short description of the browser tool's capabilities to prepared threads. It does not select an exclusive tool for desktop or website work. Independently installed tools and skills remain usable. The browser MCP registers only its browser service; a Sky request through that MCP fails because desktop control is outside its capabilities.

Windows App Server launch overrides disable the retired Computer Use feature and the two old desktop plugin IDs only for that process. `RetiredDesktopIntegration` suppresses thread configuration pointing at the old MyCodex desktop pipe and removes the exact former host routing block while preserving other instructions. It does not rewrite global configuration, uninstall user plugins or delete conversation history. Already loaded threads need a runtime reconnect and cold resume for changed configuration.

The browser lifecycle, signed authorization pipe, current-user pipe ACL and child-process job now live under `Infrastructure/BrowserUse`; the shipped host entry is `browser-use-host/main.mjs`, outside the strictly verified `browser-use` plugin package. The host has no Sky transport, desktop lease or desktop helper-policy home. Revoking browser access leaves conversation lifecycle handling available and does not revoke another session's authorization.

`node tools/diagnostics/Test-BrowserRuntime.mjs --codex <codex.exe> --check-tool-routing` checks the real browser runtime against a synthetic extension backend and confirms that its service does not expose Sky. It performs no real page, desktop or model actions.

### First-send component preparation

After connecting to the Windows App Server, browser background warmup verifies the browser bundle when browser control is enabled and requested by the effective configuration. This warmup verifies static package contents without starting the control host, installing plugins, writing execution policy or acquiring desktop/browser access.

Warmup and thread preparation share the same connection-owned browser component cache under the existing preparation semaphore. A failed warmup leaves the cache empty so first use can retry; cancellation discards the verification result. Actual execution still checks current settings, policy and turn ownership. Browser bundle validation uses `SHA256Cng`; complete file hashing, size checks, extra-file rejection and path/link validation remain in place for the selected bundle inventory.

## Verification

### Browser extension setup

**Options > Browser Control** owns browser configuration for all conversations on the current local Windows target (Codex 0.164 or newer). The master switch is saved with **OK**; **Cancel** does not install plugins or modify bridge registrations. Saving an enabled switch automatically verifies the packaged native host and plugin, installs/enables the local browser plugin if necessary and prepares missing/invalid bridges for installed Edge and Chrome browsers. MyCodex-managed bridges are compared with the shipped SHA-256 and updated when needed. Matching copies and valid registrations owned by other applications are reused; external bridges are never claimed merely because their bytes differ. No browser registry configuration is written for an absent browser. The owning target's setting does not enable WSL or remote targets.

While the page is visible it automatically detects the two browsers and refreshes every five seconds, with no overlapping checks. Its two fixed action buttons change between **Install extension**, **Manage extension** and **Check / install extension** for indeterminate states, keeping keyboard order and control identity stable. Standard `Default` / `Profile N` profiles are checked separately using Secure Preferences before ordinary Preferences. An authoritative secure extension table records removals as well as installed entries; stale ordinary registrations and leftover files do not override a removal. Inaccessible, malformed or incomplete settings remain indeterminate, with a store action available for recovery. Custom user-data locations require a separate check. Read-only detection never installs a component or opens a browser.

An explicitly enabled setting also resumes preparation at application startup, so exiting while configuration is deferred does not lose the request. Startup repair follows the same idle transition lease, checks managed bridge contents and reuses complete components. Browser-bundle IDs (`bN`) and host-bundle IDs (`hN`) are independent counters. Other modal dialogs defer the transition as well.

The independent Windows detector follows the installed official Chrome plugin's `check-extension-installed.js`, `check-native-host-manifest.js` and `extension-ids.json` metadata (26.1023.51421); running this detector does not require those scripts or the official desktop client. It displays only known extension states, profile directory names and bridge registration status; it does not log preference contents. Bridge registration checks the manifest, both expected extension origins and existence of its referenced executable. Managed generations also receive a SHA-256 check. The options page distinguishes MyCodex registration, another application's registration, an available update and a generation installed by a newer MyCodex. For managed registrations, bounded read-only process inspection checks host ancestry and creation times; an older executable still running under that browser produces a save-and-restart prompt. Unavailable process identity remains unknown. External application aliases are not compared with process paths. Registered does not mean the live page connection was verified.

**Install extension** opens that browser's official store page; **Manage extension** opens its extension management page. Both require an explicit click or keyboard activation. Users complete installation and permission confirmation in their browser; automatic detection updates the page afterward. Browser extension installation requires the store connection. The MyCodex plugin and native host are shipped locally and require no additional component download during setup.

Automatic setup installs and enables the self-contained `browser-use@mycodex-browser-use` plugin through the existing App Server marketplace/plugin/config APIs. Its three packaged files are compared with embedded resources before installation; unexpected files, including an injected MCP launch definition, are rejected. An enabled copy at the current installation path is reused. The plugin provides browser-selection guidance and routes Stop, Interrupt and SubagentStop cleanup to the runtime's original `cua_repl/turn_ended` hook. Existing per-thread preparation recognizes its enabled identity and supplies the scoped `cua_repl` server and authorization binding. No private pipe or identity is written into global configuration. Configuration changes automatically reconnect the owning runtime using the existing transition lease; active chats, commands, compactions, automations and auxiliary operations defer application until idle. Existing conversations are retained and cold-resume on subsequent use. Saving unchanged, complete configuration does not reconnect. Global MCP status does not necessarily include thread-scoped tools; configured state does not prove a live page connection.

Disabling saves a target-local host gate, suppresses `cua_repl` in subsequent thread configurations and revokes existing browser authorization pipes. The upstream service caches authorization within an active turn: `turn_ended` alone did not invalidate that cached access in the synthetic regression. MyCodex therefore calls the original thread-scoped `cua_repl/js_reset` after revocation. The real upstream fixture confirms reset succeeds and repeated calls from that same turn, as well as the next turn, no longer reach the browser backend. Independently configured MCP tools and ordinary conversation turns are retained. Failed stop confirmation is reported explicitly; reconnection waits for idle. Disabling retains extension installations, valid bridge files and plugin registrations for later reuse. Legacy settings without a saved master switch retain their existing plugin-based behavior until the user saves an explicit selection.

Automatic bridge preparation deploys a verified copy of the original standalone native host under `%LOCALAPPDATA%\MyCodex\browser-host\<host-bundle-id>\<generation>`, writes its Native Messaging manifest and registers it under HKCU for each installed browser requiring repair. Edge uses `Software\Microsoft\Edge\NativeMessagingHosts\com.openai.codexextension`; Chrome uses its corresponding Google/Chrome key. Each individual operation writes only its selected browser's registration and never HKLM. Each update records the old default value, its registry type and new manifest in `browser-host\backups`; failed publication restores the old value if this operation's registration is still current. A concurrent foreign update is preserved. Existing processes and their old binary files remain untouched. A browser already running when its bridge is configured may need to be fully exited and reopened once; MyCodex does not terminate it automatically. Ownership requires the exact MyCodex generation layout and its colocated executable, with linked paths rejected. Legacy `h1` deployment folders are identified by file content, not assumed to contain an h1 binary. New deployments use the actual `hN` bundle ID so older clients cannot downgrade newer generations, including damaged newer generations that need repair by a current client. The update decision is repeated under the shared installation lock; matching concurrent preparations publish only once, and a concurrent registration or repair by another client aborts publication.

The separate `runtime/browser-host/<bundleId>/extension-host.exe` is pinned by `tools/runtime/browser-extension-host.json`. Preparation verifies OpenAI's Authenticode signature and the exact content hash; the application verifies the embedded pin before deployment. `prepare-browser-extension-host.ps1` prepares it from the concrete reviewed Chrome plugin version or `-SourceExecutable`, and `-VerifyRoot` verifies a packaged copy. No official app or plugin cache is required on the user's machine.

### Local checks

```powershell
node tools/diagnostics/Test-BrowserAccessHost.mjs
node tools/diagnostics/Test-BrowserUseControl.mjs
$codex = "runtime/codex/<version>/x86_64-pc-windows-msvc/vendor/x86_64-pc-windows-msvc/bin/codex.exe"
node tools/diagnostics/Test-BrowserRuntime.mjs --codex $codex
python tools/diagnostics/Test-BrowserThreadBinding.py --codex $codex
dotnet test tests/MyCodex.Application.Tests/MyCodex.Application.Tests.csproj -c Debug -p:Platform=x64 --no-restore --filter "FullyQualifiedName~BrowserUse|FullyQualifiedName~RetiredDesktopIntegration|FullyQualifiedName~McpToolApproval|FullyQualifiedName~ProtocolCapabilities"
```

The browser runtime smoke check executes the actual pinned upstream MCP runtime with a temporary home and synthetic Edge pipe. It proves that the original missing-host error is reproduced, an owned signed host is accepted and an ended binding is rejected. It never reads a personal browser/profile or makes a model request. Actual browser connection and screen-reader acceptance remain separate manual checks.
