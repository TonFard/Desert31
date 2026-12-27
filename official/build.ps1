# SPDX-License-Identifier: MIT
param([string]$Model)
$ErrorActionPreference='Stop'
if ($Model) {
    $weight=Get-Item -LiteralPath $Model
    if ($weight.PSIsContainer -or ($weight.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
        $weight.Length -ne 5252488 -or
        (Get-FileHash -LiteralPath $weight.FullName -Algorithm SHA256).Hash -ne '451e2fd1711df012b44674b9998dc944ba09319124bfbc1a9669b06d8f250a2b') {
        throw 'Expected the verified model'
    }
}
Push-Location -LiteralPath $PSScriptRoot
try {
    $csc=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
    $null=New-Item -ItemType Directory -Force -Path 'bin'
    $src=if(Test-Path -LiteralPath '.\src\RoomPolicy.cs'){'.\src'}else{'..\src'}
    $sources=@('OfficialClient.cs','Installer.cs','Inspection.cs','Lobby.cs','Gear.cs','Hall.cs','Assistant.cs','Start.cs',(Join-Path $src 'DesertActors.cs'),(Join-Path $src 'RoomPolicy.cs'))
    $content=@('/resource:Armory.txt,Armory.txt','/resource:Rules.txt,Rules.txt','/resource:RoomAdapter.py,RoomAdapter.py')
    $content+=@('/resource:玩家说明.txt,PlayerGuide.txt','/resource:LICENSE,LICENSE')
    if ($Model) {
        $content+=@('/define:EMBED_MODEL',('/resource:'+$weight.FullName+',desert31.fp16.dgr'))
    }
    & $csc @content /nologo /optimize+ /codepage:65001 /platform:x64 /target:winexe /out:bin\Desert31.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll @sources
    if ($LASTEXITCODE -ne 0) {throw 'Build failed'}
    & $csc @content /nologo /optimize+ /codepage:65001 /platform:x64 /define:TEST /target:exe /out:bin\Checks.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll @sources Checks.cs
    if ($LASTEXITCODE -ne 0) {throw 'Check build failed'}
    & .\bin\Checks.exe --check
    if ($LASTEXITCODE -ne 0) {throw 'Test failed'}
} finally { Pop-Location }
