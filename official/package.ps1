# SPDX-License-Identifier: MIT
param([Parameter(Mandatory=$true)][string]$Model)
$ErrorActionPreference='Stop'
$weight=Get-Item -LiteralPath $Model
Push-Location -LiteralPath $PSScriptRoot
try {
    & .\build.ps1 -Model $weight.FullName | Out-Host
    & .\bin\Checks.exe --preview | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'Hidden warehouse test failed' }
    & .\bin\Checks.exe --model $weight.FullName | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'Model test failed' }
    $player=Get-Item -LiteralPath '.\bin\Desert31.exe'
    if ($player.VersionInfo.FileVersion -ne '1.4.1.0') { throw 'Unexpected version' }
    $bundle=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($player.FullName))
    $resources=@{
        'Armory.txt'='Armory.txt'; 'Rules.txt'='Rules.txt'; 'RoomAdapter.py'='RoomAdapter.py'
        'desert31.fp16.dgr'=$weight.FullName; 'PlayerGuide.txt'='玩家说明.txt'; 'LICENSE'='LICENSE'
        'res_index.jsonl'='res_index.jsonl'
    }
    if ($bundle.GetManifestResourceNames().Length -ne $resources.Count) { throw 'Unexpected resources' }
    foreach ($name in $resources.Keys) {
        $stream=$bundle.GetManifestResourceStream($name)
        if (-not $stream) { throw "Missing resource $name" }
        try { $actual=(Get-FileHash -InputStream $stream -Algorithm SHA256).Hash } finally { $stream.Dispose() }
        if ($actual -ne (Get-FileHash -LiteralPath $resources[$name] -Algorithm SHA256).Hash) {
            throw "Hash mismatch for $name"
        }
    }
    $dist=Join-Path $PSScriptRoot ('bin\release-'+[DateTime]::Now.ToString('yyyyMMdd-HHmmss-fff'))
    $null=New-Item -ItemType Directory -Path $dist
    $target=Join-Path $dist 'Desert31-win-x64.exe'
    [IO.File]::Copy($player.FullName,$target,$false)
    $test=Start-Process -FilePath $target -WorkingDirectory $dist -ArgumentList '--model-check' -WindowStyle Hidden -Wait -PassThru
    if ($test.ExitCode -ne 0) { throw 'Standalone EXE model check failed' }
    Write-Output $dist
} finally { Pop-Location }
