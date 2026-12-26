# SPDX-License-Identifier: MIT
param([Parameter(Mandatory=$true)][string]$Model)
$ErrorActionPreference='Stop'
$weight=Get-Item -LiteralPath $Model
if ($weight.PSIsContainer -or $weight.Name -cne 'desert31.fp16.dgr' -or $weight.Length -ne 5252488 -or
    (Get-FileHash -LiteralPath $weight.FullName -Algorithm SHA256).Hash -ne '451e2fd1711df012b44674b9998dc944ba09319124bfbc1a9669b06d8f250a2b') {
    throw 'Expected the verified U4200 model named desert31.fp16.dgr'
}
Push-Location -LiteralPath $PSScriptRoot
try {
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    & .\build.ps1 | Out-Host
    & .\bin\Checks.exe --preview | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'Hidden warehouse test failed' }
    & .\bin\Checks.exe --model $weight.FullName | Out-Host
    if ($LASTEXITCODE -ne 0) { throw 'Model test failed' }
    $license=if (Test-Path -LiteralPath '.\LICENSE' -PathType Leaf) { '.\LICENSE' } else { '..\LICENSE' }
    $player=@('bin\Desert31.exe',$weight.FullName,'玩家说明.txt',$license)
    foreach ($file in $player) {
        $item=Get-Item -LiteralPath $file
        if ($item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
            throw "Expected a regular file for $file"
        }
    }
    if ((Get-Item -LiteralPath $player[0]).VersionInfo.FileVersion -ne '1.4.0.0') { throw 'Unexpected version' }
    $dist=Join-Path $PSScriptRoot ('bin\release-'+[DateTime]::Now.ToString('yyyyMMdd-HHmmss-fff'))
    $null=New-Item -ItemType Directory -Path $dist

    function New-DesertArchive([string]$name,[string[]]$files) {
        $target=Join-Path $dist $name
        $zip=[IO.Compression.ZipFile]::Open($target,[IO.Compression.ZipArchiveMode]::Create)
        try {
            foreach ($file in $files) {
                $item=Get-Item -LiteralPath $file
                $null=[IO.Compression.ZipFileExtensions]::CreateEntryFromFile($zip,$item.FullName,$item.Name,[IO.Compression.CompressionLevel]::Optimal)
            }
        } finally { $zip.Dispose() }
        $zip=[IO.Compression.ZipFile]::OpenRead($target)
        try {
            if ($zip.Entries.Count -ne $files.Length) { throw "Entry count mismatch in $name" }
            foreach ($file in $files) {
                $item=Get-Item -LiteralPath $file
                $stream=$zip.GetEntry($item.Name).Open()
                try { $actual=(Get-FileHash -InputStream $stream -Algorithm SHA256).Hash } finally { $stream.Dispose() }
                if ($actual -ne (Get-FileHash -LiteralPath $item.FullName -Algorithm SHA256).Hash) { throw "Hash mismatch for $file" }
            }
        } finally { $zip.Dispose() }
    }
    New-DesertArchive 'Desert31-win-x64-v1.4.0-rc.1.zip' $player
    Write-Output $dist
} finally { Pop-Location }
