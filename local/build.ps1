# SPDX-License-Identifier: MIT
param(
    [Parameter(Mandatory=$true)][string]$Model,
    [string]$OutputDirectory = (Join-Path $PSScriptRoot 'bin')
)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$official=Join-Path $root 'official'
$dest=$ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
if(Test-Path -LiteralPath $dest){throw 'Choose a new output directory.'}
$weight=Get-Item -LiteralPath $Model
if($weight.PSIsContainer -or ($weight.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
   $weight.Length -ne 10504968 -or
   (Get-FileHash -LiteralPath $weight.FullName -Algorithm SHA256).Hash -ne '6325b6348c1e4707bc743a6adb7eb0083b37cfd4cb7434075f365d15372e5c78'){
    throw 'Expected the U5400 FP32 model.'
}
$null=New-Item -ItemType Directory -Path $dest
Copy-Item -LiteralPath $weight.FullName -Destination (Join-Path $dest 'desert31.fp32.dgr')
$compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$launcher=Join-Path $dest 'Desert31.exe'
$files=@('OfficialClient.cs','Installer.cs','Gear.cs') | ForEach-Object {Join-Path $official $_}
$files+=@('Inspection.cs','Lobby.cs','Hall.cs','Assistant.cs','Start.cs','RoomPins.cs') | ForEach-Object {Join-Path $PSScriptRoot $_}
$files+=@('src\DesertActors.cs','src\RoomPolicy.cs','examples\LocalRoom.cs') | ForEach-Object {Join-Path $root $_}
# Extend the local preview catalogue only. The older launcher keeps the 245-row catalogue.
$catalog=Get-Content -LiteralPath (Join-Path $official 'Armory.txt') -Encoding UTF8
if($catalog.Count -ne 245 -or ($catalog -match '^smoke\|')){throw 'Review the base catalogue first.'}
$armory=Join-Path $dest 'Armory.txt'
[IO.File]::WriteAllLines($armory, [string[]]($catalog + 'smoke|烟雾弹|8|2019'), [Text.UTF8Encoding]::new($false))
$resources=@(
    "/resource:$armory,Armory.txt"
    "/resource:$root\LICENSE,LICENSE"
    "/resource:$PSScriptRoot\Rules.txt,Rules.txt"
    "/resource:$PSScriptRoot\玩家说明.txt,PlayerGuide.txt"
    "/resource:$PSScriptRoot\RoomAdapter.py,RoomAdapter.py"
    "/resource:$PSScriptRoot\room.py,room.py"
    "/resource:$PSScriptRoot\project_hall.py,project_hall.py"
)
try{
    & $compiler /nologo /platform:x64 /target:winexe /main:Start '/define:LOCAL_UPDATE;PROJECT_HALL;DESERT_FP32' /optimize+ /codepage:65001 /r:System.Windows.Forms.dll /r:System.Drawing.dll "/out:$launcher" @resources @files
    if($LASTEXITCODE -ne 0){throw 'Compilation failed.'}
}finally{
    Remove-Item -LiteralPath $armory
}
$check=Start-Process -FilePath $launcher -ArgumentList '--model-check' -WorkingDirectory $dest -WindowStyle Hidden -Wait -PassThru
if($check.ExitCode -ne 0){throw 'U5400 inference failed.'}
Copy-Item -LiteralPath (Join-Path $root 'LICENSE') -Destination (Join-Path $dest 'LICENSE.txt')
foreach($name in @('使用说明.txt','Rules.txt')){
    $text=Get-Content -LiteralPath (Join-Path $PSScriptRoot $name) -Raw -Encoding UTF8
    [IO.File]::WriteAllText((Join-Path $dest $name),$text,[Text.UTF8Encoding]::new($true))
}
Write-Output "U5400 preview built. Model test passed for 15 seats and 60 decisions. $dest"