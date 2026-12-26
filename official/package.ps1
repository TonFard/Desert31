# SPDX-License-Identifier: MIT
$ErrorActionPreference='Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $license = if (Test-Path -LiteralPath '.\LICENSE' -PathType Leaf) { '.\LICENSE' } else { '..\LICENSE' }
    $source = @('Assistant.cs','Checks.cs','Inspection.cs','Installer.cs','OfficialClient.cs','Start.cs','build.ps1','package.ps1','README.md','玩家说明.txt',$license)
    $player = @('bin\Desert31-Setup.exe','玩家说明.txt',$license)
    $extras = @('bin\Desert31-Setup.exe','玩家说明.txt','bin\preview.png','bin\installed.png','bin\downloading.png')
    foreach ($file in ($source + $player + $extras)) {
        if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { throw "Missing $file" }
    }
    $exe=Get-Item -LiteralPath $player[0]
    foreach ($file in $source) {
        if ($file.EndsWith('.cs') -and (Get-Item -LiteralPath $file).LastWriteTimeUtc -gt $exe.LastWriteTimeUtc) {
            throw 'Rebuild and test the current sources before packaging.'
        }
    }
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
    New-DesertArchive 'Desert31-官方在线微端助手.zip' $player
    New-DesertArchive 'Desert31-微端助手-MIT源码.zip' $source
    foreach ($file in $extras) { Copy-Item -LiteralPath $file -Destination $dist }
    $sums=Get-ChildItem -LiteralPath $dist -File | Sort-Object -Property Name | ForEach-Object {
        (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()+'  '+$_.Name
    }
    [IO.File]::WriteAllLines((Join-Path $dist 'SHA256SUMS.txt'),[string[]]$sums,[Text.UTF8Encoding]::new($false))
    Write-Output $dist
} finally { Pop-Location }
