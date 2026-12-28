# Dot-sourced by the installer and release tools. Signing requires an explicitly configured tool.
function Import-MyCodexSignatureVerifier {
    if (-not ('MyCodex.Infrastructure.Updates.WindowsReleaseSignature' -as [type])) {
        Add-Type -Path (Join-Path $PSScriptRoot '..\..\src\MyCodex.Infrastructure\Updates\WindowsReleaseSignature.cs') -ErrorAction Stop
    }
}

function Assert-MyCodexInstallerSignature([string]$Path, [string]$Version) {
    Import-MyCodexSignatureVerifier
    if (-not [MyCodex.Infrastructure.Updates.WindowsReleaseSignature]::IsInstaller($Path, $Version)) {
        throw "安装包的公司签名、时间戳、产品或版本校验失败，已停止发布。$Path"
    }
}

function Get-MyCodexSigningTool {
    $tool = $env:MYCODEX_SIGN_TOOL
    if ([string]::IsNullOrWhiteSpace($tool) -or $tool -notmatch '^(?:[a-z]:[\\/]|\\\\[^\\/]+\\[^\\/]+\\)' -or
        [IO.Path]::GetExtension($tool) -ine '.ps1' -or -not (Test-Path -LiteralPath $tool -PathType Leaf)) {
        throw '请将 MYCODEX_SIGN_TOOL 设为可信签名脚本的完整路径。'
    }
    return (Resolve-Path -LiteralPath $tool).ProviderPath
}

function Invoke-MyCodexSigningTool([string[]]$Arguments) {
    $tool = Get-MyCodexSigningTool
    # Do not expose diagnostics from the signing tool.
    $runner = Join-Path ([Environment]::GetFolderPath('Windows')) 'System32\WindowsPowerShell\v1.0\powershell.exe'
    try {
        $answer = & $runner -NoProfile -NonInteractive -ExecutionPolicy Bypass -File $tool @Arguments 2>$null
    } catch { throw '签名工具调用失败，请检查签名配置。' }
    if ($LASTEXITCODE -ne 0) { throw "签名工具执行失败，退出码 $LASTEXITCODE。请检查签名配置。" }
    return $answer
}

function Test-MyCodexSigningEnvironment {
    Import-MyCodexSignatureVerifier
    $answer = Invoke-MyCodexSigningTool -Arguments @('-Ping')
    if ($answer -notcontains 'ok') {
        throw '签名工具检查失败，请检查签名配置。'
    }
    Write-Host '签名服务连接成功。'
}

# Signing changes the PE checksum, security directory and trailing certificate. Compare
# all other bytes, including the compressed Inno payload, before accepting the returned file.
function Get-MyCodexPayloadHash([string]$Path, [long]$OriginalLength, [switch]$Signed) {
    $stream = [IO.File]::OpenRead($Path)
    $reader = [IO.BinaryReader]::new($stream)
    $hash = [Security.Cryptography.SHA256]::Create()
    try {
        $stream.Position = 0x3c
        $stream.Position = $reader.ReadUInt32()
        if ($reader.ReadUInt32() -ne 0x4550) { throw "无效的 PE 文件。$Path" }
        $optional = [int]$stream.Position + 20
        $stream.Position = $optional
        $directory = switch ($reader.ReadUInt16()) {
            0x10b { $optional + 128 }
            0x20b { $optional + 144 }
            default { throw "未知的 PE 格式。$Path" }
        }
        $stream.Position = $directory
        $offset = $reader.ReadUInt32()
        $size = $reader.ReadUInt32()
        if ($Signed) {
            if ($offset -lt $OriginalLength -or $offset -gt $OriginalLength + 7 -or $size -eq 0 -or
                [long]$offset + $size -ne $stream.Length) { throw "签名文件长度校验失败。$Path" }
        } elseif ($offset -or $size) {
            throw "拒绝替换已有签名。$Path"
        }

        $stream.Position = 0
        $buffer = [byte[]]::new(1MB)
        while ($stream.Position -lt $OriginalLength) {
            $count = $stream.Read($buffer, 0, [int][math]::Min([long]$buffer.Length, $OriginalLength - $stream.Position))
            if ($count -eq 0) { throw "文件不完整。$Path" }
            if ($stream.Position -eq $count) {
                if ($directory + 8 -gt $count) { throw "文件头不完整。$Path" }
                [Array]::Clear($buffer, $optional + 64, 4)
                [Array]::Clear($buffer, $directory, 8)
            }
            [void]$hash.TransformBlock($buffer, 0, $count, $buffer, 0)
        }
        if ($Signed) {
            while ($stream.Position -lt $offset) {
                if ($reader.ReadByte() -ne 0) { throw "签名填充校验失败。$Path" }
            }
        }
        [void]$hash.TransformFinalBlock($buffer, 0, 0)
        return [BitConverter]::ToString($hash.Hash)
    } finally {
        $hash.Dispose()
        $reader.Dispose()
    }
}

function Invoke-MyCodexFileSigning([string]$Path) {
    Import-MyCodexSignatureVerifier
    $length = (Get-Item -LiteralPath $Path).Length
    $before = Get-MyCodexPayloadHash $Path $length
    $signed = "$Path.$([guid]::NewGuid().ToString('N')).exe"
    try {
        Write-Host "正在签名 $([IO.Path]::GetFileName($Path))"
        Invoke-MyCodexSigningTool -Arguments @('-Out', $signed, $Path) | Out-Null
        if (-not [MyCodex.Infrastructure.Updates.WindowsReleaseSignature]::IsSigned($signed)) {
            throw "公司数字签名或时间戳验证失败。$Path"
        }
        if ($before -cne (Get-MyCodexPayloadHash $signed $length -Signed)) {
            throw "签名返回的程序内容与本地构建不符。$Path"
        }
        $backup = "$signed.unsigned"
        try { [IO.File]::Replace($signed, $Path, $backup) }
        catch {
            if (-not [IO.File]::Exists($Path) -and [IO.File]::Exists($backup)) { [IO.File]::Move($backup, $Path) }
            throw
        }
        [IO.File]::Delete($backup)
    } finally {
        if (Test-Path -LiteralPath $signed) { [IO.File]::Delete($signed) }
    }
}

function Invoke-MyCodexPayloadSigning([string]$Root, [string]$Version, $Locks) {
    $files = @('MyCodex.exe','Application.dll','Domain.dll','Infrastructure.dll','Shared.dll',
        'zh-CN\MyCodex.resources.dll','zh-CN\Shared.resources.dll')
    foreach ($name in $files) {
        $file = Get-Item -LiteralPath (Join-Path $Root $name) -ErrorAction Stop
        $assembly = [Reflection.AssemblyName]::GetAssemblyName($file.FullName)
        if ($assembly.Name -cne $file.BaseName -or $assembly.Version.ToString(3) -cne $Version -or
            ($file.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "构建文件身份不符。$name"
        }
    }
    foreach ($name in $files) {
        $path = Join-Path $Root $name
        Invoke-MyCodexFileSigning $path
        $Locks.Add([IO.File]::OpenRead($path))
        if (-not [MyCodex.Infrastructure.Updates.WindowsReleaseSignature]::IsSigned($path)) {
            throw "签名后的构建文件校验失败。$name"
        }
    }
}
