# SPDX-License-Identifier: MIT
# Build the launcher against the two matching files from the public player update.
param(
    [Parameter(Mandatory=$true)][string]$PackageDirectory,
    [string]$OutputDirectory = (Join-Path $PSScriptRoot 'bin'),
    [switch]$ExportModel
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$official = Join-Path $root 'official'
$release = (Resolve-Path -LiteralPath $PackageDirectory).Path
$dest = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
if (Test-Path -LiteralPath $dest) { throw 'Choose a new output directory.' }
$pins = Get-Content -LiteralPath (Join-Path $PSScriptRoot 'RoomPins.cs') -Raw -Encoding UTF8
function Read-ReleasePin([string]$Name) {
    $entry = [regex]::Match($pins, ('\b' + $Name + '\s*=\s*"([a-f0-9]{64})"'))
    if (-not $entry.Success) { throw "Missing release digest for $Name" }
    return $entry.Groups[1].Value
}
function Test-ReleasePart([string]$File, [string]$Pin) {
    $item = Get-Item -LiteralPath $File
    if ($item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
        (Get-FileHash -LiteralPath $File -Algorithm SHA256).Hash -ne (Read-ReleasePin $Pin)) {
        throw "Release file does not match $Pin"
    }
}
$parts = [ordered]@{'RoomHost.exe'='Host'; 'bio.ini'='Rules'}
foreach ($file in $parts.Keys) {
    Test-ReleasePart (Join-Path $release $file) $parts[$file]
}
$null = New-Item -ItemType Directory -Path $dest
foreach ($file in $parts.Keys) {
    Copy-Item -LiteralPath (Join-Path $release $file) -Destination $dest
    Test-ReleasePart (Join-Path $dest $file) $parts[$file]
}
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$launcher = Join-Path $dest 'Desert31.exe'
$files = @('OfficialClient.cs','Installer.cs','Gear.cs') | ForEach-Object {Join-Path $official $_}
$files += @('Inspection.cs','Lobby.cs','Hall.cs','Assistant.cs','Start.cs','RoomPins.cs') | ForEach-Object {Join-Path $PSScriptRoot $_}
$files += @('src\DesertActors.cs','src\RoomPolicy.cs') | ForEach-Object {Join-Path $root $_}
$resources = @(
    "/resource:$official\Armory.txt,Armory.txt"
    "/resource:$official\LICENSE,LICENSE"
    "/resource:$PSScriptRoot\Rules.txt,Rules.txt"
    "/resource:$PSScriptRoot\玩家说明.txt,PlayerGuide.txt"
    "/resource:$PSScriptRoot\RoomAdapter.py,RoomAdapter.py"
)
& $compiler /nologo /platform:x64 /target:winexe /define:LOCAL_UPDATE /optimize+ /codepage:65001 /r:System.Windows.Forms.dll /r:System.Drawing.dll "/out:$launcher" @resources @files
if ($LASTEXITCODE -ne 0) { throw 'Compilation failed' }
$check = Start-Process -FilePath $launcher -ArgumentList '--model-check' -WorkingDirectory $dest -WindowStyle Hidden -Wait -PassThru
if ($check.ExitCode -ne 0) { throw 'Embedded model check failed' }
Copy-Item -LiteralPath (Join-Path $root 'LICENSE') -Destination (Join-Path $dest 'LICENSE.txt')
Copy-Item -LiteralPath (Join-Path $PSScriptRoot '使用说明.txt') -Destination $dest
if ($ExportModel) {
    $assembly = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Join-Path $dest 'RoomHost.exe')))
    $inputStream = $assembly.GetManifestResourceStream('desert31.fp16.dgr')
    if (-not $inputStream) { throw 'Missing embedded model' }
    try {
        if ($inputStream.Length -ne 5252488 -or (Get-FileHash -InputStream $inputStream -Algorithm SHA256).Hash -ne (Read-ReleasePin 'Model')) {
            throw 'Unexpected model'
        }
        $inputStream.Position = 0
        $outputStream = [IO.File]::Open((Join-Path $dest 'desert31.fp16.dgr'), 'CreateNew', 'Write')
        try { $inputStream.CopyTo($outputStream) } finally { $outputStream.Dispose() }
    } finally { $inputStream.Dispose() }
}
Write-Output "Local launcher and embedded model verified. $dest"
