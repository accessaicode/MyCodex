param(
    [ValidateSet("Release", "Debug")]
    [string]$Configuration = "Release",
    [string]$SourceDir,
    [string]$OutputDir,
    [string]$BundledCodexVersion,
    [switch]$SkipBuild,
    [switch]$Sign,
    [switch]$CheckSigning,
    [switch]$UseInstalledBundledCodexRuntime,
    [switch]$AllowDevelopmentAuthenticationHost,
    [string]$AuthenticationPackageRoot,
    [string]$AuthenticationUnixPackageRoot
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..\..")).Path
. (Join-Path $repoRoot 'tools\authentication-center\Test-AuthenticationHostPackage.ps1')
. (Join-Path $repoRoot 'tools\build\ScriptHelpers.ps1')
if ($CheckSigning -or $Sign) {
    if ($Sign -and $CheckSigning) { throw 'Use -CheckSigning or -Sign separately.' }
    if ($Sign -and ($Configuration -ne 'Release' -or $SkipBuild -or $AllowDevelopmentAuthenticationHost)) {
        throw 'Signing requires a fresh Release build. To publish an existing signed installer use -SkipInstallerBuild.'
    }
    . (Join-Path $PSScriptRoot 'WindowsSigning.ps1')
    Test-MyCodexSigningEnvironment
    if ($CheckSigning) { return }
}
if ($AllowDevelopmentAuthenticationHost -and $Configuration -ne 'Debug') { throw 'Development authentication packages require an explicit Debug installer build.' }
if ([string]::IsNullOrWhiteSpace($AuthenticationPackageRoot)) { $AuthenticationPackageRoot = Join-Path $repoRoot 'runtime\auth-core' }
$authenticationPackageRoot = [IO.Path]::GetFullPath($AuthenticationPackageRoot)
$versionPropsPath = Join-Path $repoRoot "Version.props"
$issPath = Join-Path $PSScriptRoot "MyCodex.iss"
# The single signed Setup must also run on x64, regardless of the build host.
$codexTargetTriple = if (-not $Sign -and ($env:PROCESSOR_ARCHITEW6432 -eq 'ARM64' -or $env:PROCESSOR_ARCHITECTURE -eq 'ARM64')) { 'aarch64-pc-windows-msvc' } else { 'x86_64-pc-windows-msvc' }
$excludedCodexTarget = if ($codexTargetTriple -eq 'aarch64-pc-windows-msvc') { 'x86_64-pc-windows-msvc' } else { 'aarch64-pc-windows-msvc' }

function ConvertTo-CodexRuntimeVersion {
    param([string]$VersionName)

    if ([string]::IsNullOrWhiteSpace($VersionName)) {
        return $null
    }

    $normalized = $VersionName.Trim()
    $suffixIndex = $normalized.IndexOf("-")
    if ($suffixIndex -gt 0) {
        $normalized = $normalized.Substring(0, $suffixIndex)
    }

    $parsed = $null
    if ([System.Version]::TryParse($normalized, [ref]$parsed)) {
        return $parsed
    }

    return $null
}

function Compare-CodexRuntimeVersion {
    param(
        [string]$LeftName,
        [System.Version]$LeftVersion,
        [string]$RightName,
        [System.Version]$RightVersion
    )

    if ($null -ne $LeftVersion -and $null -ne $RightVersion) {
        $parsedComparison = $LeftVersion.CompareTo($RightVersion)
        if ($parsedComparison -ne 0) {
            return $parsedComparison
        }
    } elseif ($null -ne $LeftVersion) {
        return 1
    } elseif ($null -ne $RightVersion) {
        return -1
    }

    return [string]::Compare($LeftName, $RightName, [System.StringComparison]::OrdinalIgnoreCase)
}

function Get-IsccPath {
    $command = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    if ($command -and -not [string]::IsNullOrWhiteSpace($command.Source)) {
        return $command.Source
    }

    $candidates = @(
        "C:\Program Files (x86)\Inno Setup 6\ISCC.exe",
        "C:\Program Files\Inno Setup 6\ISCC.exe",
        (Join-Path ([Environment]::GetFolderPath('LocalApplicationData')) 'Programs\Inno Setup 6\ISCC.exe')
    )

    foreach ($candidate in $candidates) {
        if (Test-Path -LiteralPath $candidate -PathType Leaf) {
            return $candidate
        }
    }

    throw "ISCC.exe was not found. Please verify that Inno Setup 6 is installed."
}

function Get-MaximumInstallRootLength {
    param([string]$PackageSourceDir, [string]$ExcludedTarget = 'aarch64-pc-windows-msvc')

    $files = & (Join-Path $repoRoot 'tools\installer\Write-InstallerInventory.ps1') -SourceDir $PackageSourceDir -ListPaths -ExcludedCodexTarget $ExcludedTarget
    $limit = 259
    # Inno Setup 6 creates an is-XXXXXXXXXX.tmp (17 characters) beside each file.
    foreach ($relative in $files) {
        $relativeLength = 1 + $relative.Length
        $temporaryLength = 1 + ($relative.LastIndexOf('\') + 1) + 17
        $limit = [Math]::Min($limit, 259 - [Math]::Max($relativeLength, $temporaryLength))
    }
    if ($limit -lt 60) { throw 'Package paths are too deep for the default per-user installation. Shorten the packaged directory layout.' }
    return $limit
}

function Test-BundledCodexRuntimeExists {
    param(
        [string]$Version,
        [string]$TargetTriple,
        [string]$Root = $repoRoot
    )

    $runtimeRoot = Join-Path $Root ("runtime\codex\" + $Version + "\" + $TargetTriple + "\vendor\" + $TargetTriple)
    $candidateBin = Join-Path $runtimeRoot "bin\codex.exe"
    $candidateNested = Join-Path $runtimeRoot "codex\codex.exe"
    return (Test-Path -LiteralPath $candidateBin -PathType Leaf) -or (Test-Path -LiteralPath $candidateNested -PathType Leaf)
}

function Get-LatestInstalledBundledCodexVersion {
    param(
        [string]$TargetTriple,
        [string]$Root = $repoRoot
    )

    $runtimeRoot = Join-Path $Root "runtime\codex"
    if (-not (Test-Path -LiteralPath $runtimeRoot)) {
        return $null
    }

    $bestVersionName = $null
    $bestVersion = $null
    foreach ($runtimeDirectory in Get-ChildItem -LiteralPath $runtimeRoot -Directory) {
        $versionName = $runtimeDirectory.Name
        if ([string]::IsNullOrWhiteSpace($versionName) -or
            $versionName.IndexOfAny([System.IO.Path]::GetInvalidFileNameChars()) -ge 0) {
            continue
        }

        if (-not (Test-BundledCodexRuntimeExists -Version $versionName -TargetTriple $TargetTriple -Root $Root)) {
            continue
        }

        $parsedVersion = ConvertTo-CodexRuntimeVersion -VersionName $versionName
        if ([string]::IsNullOrWhiteSpace($bestVersionName) -or
            (Compare-CodexRuntimeVersion `
                -LeftName $versionName `
                -LeftVersion $parsedVersion `
                -RightName $bestVersionName `
                -RightVersion $bestVersion) -gt 0) {
            $bestVersionName = $versionName
            $bestVersion = $parsedVersion
        }
    }

    return $bestVersionName
}

function Resolve-BundledCodexPackageVersion {
    param(
        [string]$RequestedVersion,
        [string]$TargetTriple,
        [switch]$UseInstalledRuntime
    )

    if (-not [string]::IsNullOrWhiteSpace($RequestedVersion)) {
        Write-Host "Using requested bundled Codex runtime $($RequestedVersion.Trim()) $TargetTriple for installer package."
        return $RequestedVersion.Trim()
    }

    if ($UseInstalledRuntime.IsPresent) {
        $installedVersion = Get-LatestInstalledBundledCodexVersion -TargetTriple $TargetTriple
        if (-not [string]::IsNullOrWhiteSpace($installedVersion)) {
            Write-Host "Using installed bundled Codex runtime $installedVersion $TargetTriple for installer package."
            return $installedVersion
        }

        Write-Host "No installed bundled Codex runtime found for $TargetTriple."
    }

    Write-Host "Preparing official latest bundled Codex runtime for $TargetTriple."
    return "latest"
}

function Remove-NonPinnedBundledCodexRuntimes {
    param(
        [string]$PackageSourceDir,
        [string]$RequiredVersion
    )

    if ([string]::IsNullOrWhiteSpace($PackageSourceDir) -or [string]::IsNullOrWhiteSpace($RequiredVersion)) {
        return
    }

    $packageRuntimeRoot = Join-Path $PackageSourceDir "runtime\codex"
    if (-not (Test-Path -LiteralPath $packageRuntimeRoot)) {
        return
    }

    foreach ($runtimeDirectory in Get-ChildItem -LiteralPath $packageRuntimeRoot -Directory) {
        if ([string]::Equals($runtimeDirectory.Name, $RequiredVersion, [StringComparison]::OrdinalIgnoreCase)) {
            continue
        }

        Write-Host "Removing non-pinned bundled Codex runtime from package source: $($runtimeDirectory.FullName)"
        Remove-DirectorySafely -Path $runtimeDirectory.FullName -AllowedRoot $packageRuntimeRoot
    }
}

function Remove-RetiredBundledNodeRuntime {
    param([string]$PackageSourceDir)

    if ([string]::IsNullOrWhiteSpace($PackageSourceDir)) {
        return
    }

    $retiredRuntimeDirectory = Join-Path $PackageSourceDir "runtime\node"
    if (Test-Path -LiteralPath $retiredRuntimeDirectory) {
        Write-Host "Removing retired bundled Node runtime from package source: $retiredRuntimeDirectory"
        Remove-DirectorySafely -Path $retiredRuntimeDirectory -AllowedRoot $PackageSourceDir
    }
}

$version = Get-AppVersion -Path $versionPropsPath
$bundledCodexVersion = Resolve-BundledCodexPackageVersion `
    -RequestedVersion $BundledCodexVersion `
    -TargetTriple $codexTargetTriple `
    -UseInstalledRuntime:$UseInstalledBundledCodexRuntime

if ($Sign) {
    $signedRoot = Join-Path $repoRoot "artifacts\signed\$version"
    if (-not $SourceDir) { $SourceDir = Join-Path $signedRoot 'Windows' }
    if (-not $OutputDir) { $OutputDir = $signedRoot }
}
if ([string]::IsNullOrWhiteSpace($SourceDir)) {
    $SourceDir = Join-Path $repoRoot ("artifacts\package\MyCodex_v" + $version)
}

if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $OutputDir = Join-Path $repoRoot "artifacts\installer"
}

$sourceDirFull = [IO.Path]::GetFullPath($SourceDir)
$outputDirFull = [IO.Path]::GetFullPath($OutputDir)
$artifactRoot = Join-Path $repoRoot "artifacts"
$inventoryScript = Join-Path $PSScriptRoot 'Write-InstallerInventory.ps1'
& $inventoryScript -SourceDir $sourceDirFull -CheckOutputDir $outputDirFull

$authenticationPackage = Test-AuthenticationHostPackage -PackageRoot $authenticationPackageRoot -AllowDevelopment:$AllowDevelopmentAuthenticationHost
# Unix packages are bundled only when supplied; otherwise WSL and SSH targets fetch the pinned release on demand.
if (-not $SkipBuild -and $AuthenticationUnixPackageRoot) {
    $AuthenticationUnixPackageRoot = (Resolve-Path -LiteralPath $AuthenticationUnixPackageRoot).Path
    Assert-AuthenticationUnixPackages -Root $AuthenticationUnixPackageRoot -Windows $authenticationPackage
}
$isccPath = Get-IsccPath

if (-not $SkipBuild) {
    New-Item -ItemType Directory -Path $artifactRoot -Force | Out-Null
    Remove-DirectorySafely -Path $sourceDirFull -AllowedRoot $artifactRoot
    New-Item -ItemType Directory -Path $sourceDirFull -Force | Out-Null

    $isLatestBundledCodexRequest = [string]::Equals($bundledCodexVersion, "latest", [System.StringComparison]::OrdinalIgnoreCase)
    # For signed builds, extract only the freshly verified package into the empty staging directory.
    $runtimeDestination = if ($Sign) { $sourceDirFull } else { $repoRoot }
    if (-not $Sign -and -not $isLatestBundledCodexRequest -and
        (Test-BundledCodexRuntimeExists -Version $bundledCodexVersion -TargetTriple $codexTargetTriple)) {
        Write-Host "Bundled Codex runtime $bundledCodexVersion $codexTargetTriple already exists."
    } else {
        Write-Host "Preparing bundled Codex runtime $bundledCodexVersion $codexTargetTriple"
        & (Join-Path $repoRoot "tools\runtime\prepare-bundled-codex-runtime.ps1") `
            -Version $bundledCodexVersion `
            -TargetTriple $codexTargetTriple `
            -DestinationRoot $runtimeDestination -RequireOfficialMetadata:$Sign
        if ($LASTEXITCODE -ne 0) {
            throw "Bundled Codex runtime preparation failed."
        }
    }

    if ($isLatestBundledCodexRequest) {
        $resolvedBundledCodexVersion = Get-LatestInstalledBundledCodexVersion -TargetTriple $codexTargetTriple -Root $runtimeDestination
        if ([string]::IsNullOrWhiteSpace($resolvedBundledCodexVersion)) {
            throw "Bundled Codex runtime could not be resolved after preparing official latest runtime."
        }

        $bundledCodexVersion = $resolvedBundledCodexVersion
        Write-Host "Resolved official latest bundled Codex runtime to $bundledCodexVersion $codexTargetTriple."
    }

    if (-not (Test-BundledCodexRuntimeExists -Version $bundledCodexVersion -TargetTriple $codexTargetTriple -Root $runtimeDestination)) {
        throw "Bundled Codex runtime was not found under runtime\codex after preparation."
    }

    & (Join-Path $repoRoot 'tools\runtime\prepare-browser-components.ps1')
    Write-Host "Building MyCodex $version to $sourceDirFull"
    dotnet build (Join-Path $repoRoot "src\MyCodex.WinForms\MyCodex.WinForms.csproj") `
        -c $Configuration `
        -p:Platform=x64 `
        "-p:MyCodexRuntimeStaged=$Sign" `
        "-p:MyCodexAuthPackageRoot=$authenticationPackageRoot" `
        "-p:MyCodexAuthUnixPackageRoot=$AuthenticationUnixPackageRoot" `
        -o $sourceDirFull

    if ($LASTEXITCODE -ne 0) {
        throw "dotnet build failed."
    }
    & $inventoryScript -SourceDir $sourceDirFull -CheckOutputDir $outputDirFull
}

$mainExecutablePath = Join-Path $sourceDirFull "MyCodex.exe"
if (-not (Test-Path -LiteralPath $mainExecutablePath)) {
    throw "MyCodex.exe was not found in package source directory: $sourceDirFull"
}

$maintenanceAssembly = [Reflection.Assembly]::ReflectionOnlyLoad([IO.File]::ReadAllBytes((Join-Path $sourceDirFull 'Infrastructure.dll')))
$maintenance = $maintenanceAssembly.GetType('MyCodex.Infrastructure.Updates.InstallerMaintenance')
$protocol = if ($maintenance) { $maintenance.GetField('ProtocolVersion') }
if (-not $maintenanceAssembly.GetType('MyCodex.Infrastructure.AuthenticationCenter.AuthenticationInstallationMaintenance') -or
    -not $protocol -or -not $protocol.IsLiteral -or -not [object]::Equals($protocol.GetRawConstantValue(), 2)) {
    throw 'The application output lacks compatible installer maintenance. Rebuild before packaging.'
}
$cloudApiOrigin = Get-InstallerCloudOrigin $mainExecutablePath -AllowDevelopment:$AllowDevelopmentAuthenticationHost

& (Join-Path $repoRoot 'tools\runtime\prepare-git-runtime.ps1') -DestinationRoot (Join-Path $sourceDirFull 'runtime\git')
$authenticationDestination = Join-Path $sourceDirFull 'runtime\auth-core'
[IO.Directory]::CreateDirectory($authenticationDestination) | Out-Null
foreach ($name in @('mycodex-auth-host.exe', 'mycodex-auth-host.manifest.json', 'LICENSE')) {
    $source = Join-Path $authenticationPackageRoot $name
    $destination = Join-Path $authenticationDestination $name
    if ([IO.Path]::GetFullPath($source) -ine [IO.Path]::GetFullPath($destination)) { Copy-Item -LiteralPath $source -Destination $destination -Force }
}
$authenticationPackage = Test-AuthenticationHostPackage -PackageRoot $authenticationDestination -AllowDevelopment:$AllowDevelopmentAuthenticationHost
if ($AuthenticationUnixPackageRoot -or (Test-Path -LiteralPath (Join-Path $sourceDirFull 'runtime\auth-core-unix'))) {
    Assert-AuthenticationUnixPackages -StagedRoot $sourceDirFull -Windows $authenticationPackage
}
Remove-DirectorySafely -Path (Join-Path $sourceDirFull 'runtime\auth-center') -AllowedRoot $sourceDirFull
Remove-RetiredBundledNodeRuntime -PackageSourceDir $sourceDirFull
Remove-DirectorySafely -Path (Join-Path $sourceDirFull 'runtime\computer-use') -AllowedRoot $sourceDirFull
Remove-DirectorySafely -Path (Join-Path $sourceDirFull 'runtime\cua') -AllowedRoot $sourceDirFull
Remove-DirectorySafely -Path (Join-Path $sourceDirFull 'computer-use') -AllowedRoot $sourceDirFull
Remove-DirectorySafely -Path (Join-Path $sourceDirFull 'browser-use\host') -AllowedRoot $sourceDirFull
$browserPin = Get-Content -LiteralPath (Join-Path $repoRoot 'tools\runtime\browser-use-bundle.json') -Raw -Encoding UTF8 | ConvertFrom-Json
Remove-RetiredBrowserPayload -PackageSourceDir $sourceDirFull -BundleId $browserPin.bundleId
$extensionHostPin = Get-Content -LiteralPath (Join-Path $repoRoot 'tools\runtime\browser-extension-host.json') -Raw -Encoding UTF8 | ConvertFrom-Json
Remove-RetiredBrowserPayload -PackageSourceDir $sourceDirFull -BundleId $extensionHostPin.bundleId -Payload 'browser-host'
& (Join-Path $repoRoot 'tools\runtime\prepare-browser-use-runtime.ps1') `
    -VerifyRoot (Join-Path $sourceDirFull ('runtime\browser\' + $browserPin.bundleId))
& (Join-Path $repoRoot 'tools\runtime\prepare-browser-extension-host.ps1') `
    -VerifyRoot (Join-Path $sourceDirFull ('runtime\browser-host\' + $extensionHostPin.bundleId))
$browserPluginSource = Join-Path $repoRoot 'src\MyCodex.Infrastructure\BrowserUse\PluginAssets'
foreach ($relative in @('.agents\plugins\marketplace.json', 'plugins\browser-use\.codex-plugin\plugin.json', 'plugins\browser-use\skills\browser-use\SKILL.md')) {
    $packaged = Join-Path $sourceDirFull ('browser-use\' + $relative)
    if (-not (Test-Path -LiteralPath $packaged -PathType Leaf) -or
        (Get-FileHash -LiteralPath $packaged -Algorithm SHA256).Hash -ne (Get-FileHash -LiteralPath (Join-Path $browserPluginSource $relative) -Algorithm SHA256).Hash) {
        throw 'Packaged browser plugin is missing or stale. Rebuild before packaging.'
    }
}

if ([string]::Equals($bundledCodexVersion, "latest", [System.StringComparison]::OrdinalIgnoreCase)) {
    $resolvedBundledCodexVersion = Get-LatestInstalledBundledCodexVersion `
        -TargetTriple $codexTargetTriple `
        -Root $sourceDirFull
    if ([string]::IsNullOrWhiteSpace($resolvedBundledCodexVersion)) {
        throw "Bundled Codex runtime could not be resolved from package source directory."
    }

    $bundledCodexVersion = $resolvedBundledCodexVersion
    Write-Host "Resolved package source bundled Codex runtime to $bundledCodexVersion $codexTargetTriple."
}

# Check first: a mistyped version must fail before the other runtimes are pruned from the package source.
if (-not (Test-BundledCodexRuntimeExists -Version $bundledCodexVersion -TargetTriple $codexTargetTriple -Root $sourceDirFull)) {
    throw "Bundled Codex runtime $bundledCodexVersion $codexTargetTriple was not found in package source directory."
}

Remove-NonPinnedBundledCodexRuntimes `
    -PackageSourceDir $sourceDirFull `
    -RequiredVersion $bundledCodexVersion

New-Item -ItemType Directory -Path $outputDirFull -Force | Out-Null
$maximumInstallRootLength = Get-MaximumInstallRootLength -PackageSourceDir $sourceDirFull -ExcludedTarget $excludedCodexTarget
$signArguments = @()
if ($Sign) {
    $powerShell = Join-Path ([Environment]::GetFolderPath('Windows')) 'System32\WindowsPowerShell\v1.0\powershell.exe'
    $signScript = (Join-Path $PSScriptRoot 'Sign-InnoFile.ps1').Replace('$', '$$')
    $signArguments = @('/DMyCodexSign', ('/Swinsign=$q{0}$q -NoProfile -NonInteractive -ExecutionPolicy Bypass -File $q{1}$q -Path $f' -f $powerShell, $signScript))
}

$payloadLocks = [Collections.Generic.List[IO.FileStream]]::new()
$inventory = Join-Path $outputDirFull ('payload-' + [guid]::NewGuid().ToString('N') + '.sha256')
try {
    if ($Sign) { Invoke-MyCodexPayloadSigning $sourceDirFull $version $payloadLocks }
    & $inventoryScript -SourceDir $sourceDirFull -Destination $inventory -ExcludedCodexTarget $excludedCodexTarget
    Write-Host "Compiling installer with Inno Setup: $isccPath"
    & $isccPath `
        "/DMyCodexVersion=$version" `
        "/DSourceDir=$sourceDirFull" `
        "/DOutputDir=$outputDirFull" `
        "/DMaximumInstallRootLength=$maximumInstallRootLength" `
        "/DInstallerInventory=$inventory" `
        "/DExcludedCodexTarget=$excludedCodexTarget" `
        @signArguments `
        $issPath
    if ($LASTEXITCODE -ne 0) { throw "Inno Setup compilation failed." }
} finally {
    foreach ($file in $payloadLocks) { $file.Dispose() }
    if (Test-Path -LiteralPath $inventory) { Remove-Item -LiteralPath $inventory -Force }
}

$installerPath = Join-Path $outputDirFull ("MyCodex_v" + $version + "_Setup.exe")
if ($Sign) { Assert-MyCodexInstallerSignature $installerPath $version }
$receipt = [ordered]@{ schemaVersion = 2; development = [bool]$AllowDevelopmentAuthenticationHost; cloudApiOrigin = $cloudApiOrigin; installerSha256 = (Get-FileHash -LiteralPath $installerPath -Algorithm SHA256).Hash.ToLowerInvariant(); authenticationHost = $authenticationPackage }
[IO.File]::WriteAllText(($installerPath + '.auth.json'), (($receipt | ConvertTo-Json -Depth 5) + "`n"), [Text.UTF8Encoding]::new($false))
Write-Host "Installer created: $installerPath"
if ($AllowDevelopmentAuthenticationHost) { Write-Warning 'This installer is for isolated development acceptance only and cannot be published by the release entry point.' }
