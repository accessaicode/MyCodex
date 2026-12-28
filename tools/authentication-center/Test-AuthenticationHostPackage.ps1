function Assert-VaultCapabilities($Identity) {
    if (-not $Identity.PSObject.Properties['vaultProtocolVersion'] -or -not $Identity.PSObject.Properties['supportsSyncAll'] -or
        -not $Identity.PSObject.Properties['guardedVaultWrites'] -or
        $Identity.vaultProtocolVersion -ne 1 -or $Identity.supportsSyncAll -isnot [bool] -or -not $Identity.supportsSyncAll -or
        $Identity.guardedVaultWrites -isnot [bool] -or -not $Identity.guardedVaultWrites) {
        throw 'This build requires guarded credential sync. Supply matching authentication packages for Windows and Unix.'
    }
}

function Test-AuthenticationHostPackage {
    [CmdletBinding()]
    param([Parameter(Mandatory=$true)][string]$PackageRoot, [switch]$AllowDevelopment)

    $executable = Join-Path $PackageRoot 'mycodex-auth-host.exe'
    $manifestPath = Join-Path $PackageRoot 'mycodex-auth-host.manifest.json'
    foreach ($path in @($executable, $manifestPath, (Join-Path $PackageRoot 'LICENSE'))) {
        if (-not (Test-Path -LiteralPath $path -PathType Leaf) -or (Get-Item -LiteralPath $path).Length -eq 0) {
            throw 'Authentication host package is incomplete. Prepare a pinned package before packaging MyCodex.'
        }
    }
    if ((Get-Item -LiteralPath $manifestPath).Length -gt 65536) { throw 'Authentication host manifest is too large.' }
    $manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
    if ($manifest.schemaVersion -ne 1 -or $manifest.executable -cne 'mycodex-auth-host.exe' -or
        $manifest.hostVersion -cne '0.6.2' -or $manifest.protocolVersion -ne 3 -or
        $manifest.upstreamRevision -cne '768eec9ca94db629f086e8c01ca91e2f63bb273d' -or
        $manifest.target -cne 'x86_64-pc-windows-msvc' -or $manifest.sourceDirty -isnot [bool] -or
        $manifest.sourceRevision -cnotmatch '^[0-9a-f]{40}$' -or $manifest.sha256 -cnotmatch '^[0-9a-f]{64}$') {
        throw 'Authentication host package is incompatible or has unknown provenance.'
    }
    Assert-VaultCapabilities $manifest
    if ($manifest.sourceDirty -and -not $AllowDevelopment) { throw 'Release packaging requires clean authentication host source.' }
    if ((Get-FileHash -LiteralPath $executable -Algorithm SHA256).Hash -ine $manifest.sha256) { throw 'Authentication host executable checksum mismatch.' }
    $start = New-Object Diagnostics.ProcessStartInfo
    $start.FileName = [IO.Path]::GetFullPath($executable)
    $start.Arguments = '--version-json'
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $process = [Diagnostics.Process]::Start($start)
    try {
        $output = $process.StandardOutput.ReadToEndAsync()
        $errorOutput = $process.StandardError.ReadToEndAsync()
        if (-not $process.WaitForExit(10000)) { $process.Kill(); throw 'Authentication host identity query timed out.' }
        if ($process.ExitCode -ne 0 -or -not [string]::IsNullOrWhiteSpace($errorOutput.Result)) { throw 'Authentication host identity query failed.' }
        $identity = $output.Result | ConvertFrom-Json
        Assert-VaultCapabilities $identity
        foreach ($field in @('hostVersion','protocolVersion','upstreamRevision','sourceRevision','sourceDirty','target','sha256')) {
            if ($identity.$field -cne $manifest.$field) { throw 'Authentication host identity does not match its manifest.' }
        }
    } finally { $process.Dispose() }
    return $manifest
}

function Assert-AuthenticationUnixPackages {
    param([string]$Root, $Windows, [string]$StagedRoot)
    $targets = @('x86_64-unknown-linux-gnu','aarch64-unknown-linux-gnu','aarch64-apple-darwin')
    if ($StagedRoot) {
        $assembly = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Join-Path $StagedRoot 'Infrastructure.dll')))
        $Root = Join-Path $StagedRoot 'runtime\auth-core-unix'
    }
    if (@(Get-ChildItem -LiteralPath $Root -Filter '*.tar.gz' -File).Count -ne $targets.Count) {
        throw 'Provide all three matching Unix archives in AuthenticationUnixPackageRoot.'
    }
    foreach ($target in $targets) {
        if ($StagedRoot) {
            $stream = $assembly.GetManifestResourceStream("MyCodex.UnixAuth.$target")
            if (-not $stream) { throw "Missing embedded Unix authentication pin for $target." }
            $reader = [IO.StreamReader]::new($stream)
            try { $pin = $reader.ReadToEnd() | ConvertFrom-Json } finally { $reader.Dispose() }
        } else {
            $pin = Get-Content -LiteralPath (Join-Path $Root "$target.json") -Raw | ConvertFrom-Json
        }
        $identity = $pin.manifest
        Assert-VaultCapabilities $identity
        $name = "mycodex-auth-host-$($Windows.hostVersion)-$target.tar.gz"
        if ($identity.target -cne $target -or $identity.executable -cne 'mycodex-auth-host' -or
            $identity.schemaVersion -ne 1 -or $identity.sourceDirty -isnot [bool] -or $identity.sourceDirty -or
            $identity.sourceRevision -cne $Windows.sourceRevision -or $identity.upstreamRevision -cne $Windows.upstreamRevision -or
            $identity.protocolVersion -ne $Windows.protocolVersion -or $identity.hostVersion -cne $Windows.hostVersion -or
            $pin.archive -cne $name -or $identity.sha256 -cnotmatch '^[0-9a-f]{64}$' -or $pin.sha256 -cnotmatch '^[0-9a-f]{64}$' -or
            (Get-FileHash -LiteralPath (Join-Path $Root $name) -Algorithm SHA256).Hash -ine $pin.sha256) {
            throw "Invalid archive or inconsistent authentication source for $target."
        }
    }
}

function Assert-ProductionCloudOrigin([string]$Origin) {
    $uri = $null
    if (-not [uri]::TryCreate($Origin, [UriKind]::Absolute, [ref]$uri) -or $uri.Scheme -ne 'https' -or
        $uri.IsLoopback -or $uri.UserInfo -or $uri.Query -or $uri.Fragment -or $uri.AbsolutePath -ne '/') {
        throw 'A production installer requires a public HTTPS MyCodexCloudApiOrigin embedded in MyCodex.exe.'
    }
}

function Get-InstallerCloudOrigin([string]$Executable, [switch]$AllowDevelopment) {
    $metadata = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes($Executable)).GetCustomAttributesData()
    $origins = @($metadata | Where-Object {
        $_.AttributeType.FullName -eq 'System.Reflection.AssemblyMetadataAttribute' -and
        $_.ConstructorArguments[0].Value -ceq 'MyCodexCloudApiOrigin'
    })
    if ($AllowDevelopment -and $origins.Count -eq 0) { return $null }
    if ($origins.Count -ne 1) { throw 'Missing or ambiguous MyCodexCloudApiOrigin in the staged executable.' }
    $origin = $origins[0].ConstructorArguments[1].Value
    if (-not $AllowDevelopment) { Assert-ProductionCloudOrigin $origin }
    return $origin
}

function Test-AuthenticationInstallerReceipt {
    param([Parameter(Mandatory=$true)][string]$InstallerPath)
    $receiptPath = $InstallerPath + '.auth.json'
    if (-not (Test-Path -LiteralPath $receiptPath -PathType Leaf)) { throw 'Installer authentication package receipt is missing. Rebuild the installer.' }
    $receipt = Get-Content -LiteralPath $receiptPath -Raw | ConvertFrom-Json
    if ($receipt.schemaVersion -ne 2 -or $receipt.development -isnot [bool] -or $receipt.development -or
        $receipt.authenticationHost.sourceDirty -isnot [bool] -or $receipt.authenticationHost.sourceDirty -or
        $receipt.authenticationHost.hostVersion -cne '0.6.2' -or $receipt.authenticationHost.protocolVersion -ne 3 -or
        $receipt.authenticationHost.target -cne 'x86_64-pc-windows-msvc' -or
        $receipt.authenticationHost.upstreamRevision -cne '768eec9ca94db629f086e8c01ca91e2f63bb273d' -or
        $receipt.authenticationHost.sourceRevision -cnotmatch '^[0-9a-f]{40}$' -or
        $receipt.authenticationHost.sha256 -cnotmatch '^[0-9a-f]{64}$' -or
        $receipt.installerSha256 -ine (Get-FileHash -LiteralPath $InstallerPath -Algorithm SHA256).Hash) {
        throw 'Installer authentication receipt is incompatible, development-only, or does not match the installer.'
    }
    Assert-VaultCapabilities $receipt.authenticationHost
    Assert-ProductionCloudOrigin $receipt.cloudApiOrigin
}
