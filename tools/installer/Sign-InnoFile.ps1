param([Parameter(Mandatory = $true)][string]$Path)
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'WindowsSigning.ps1')
Invoke-MyCodexFileSigning -Path $Path
