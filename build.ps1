# SPDX-License-Identifier: MIT
param([string]$OutputDirectory = (Join-Path $PSScriptRoot 'bin'), [string]$Model)
$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$null = New-Item -Path $OutputDirectory -ItemType Directory -Force
$dll = Join-Path $OutputDirectory 'Desert31.dll'
$check = Join-Path $OutputDirectory 'Check.exe'
$example = Join-Path $OutputDirectory 'LocalRoom.exe'
& $compiler /nologo /optimize+ /platform:x64 /codepage:65001 /target:library "/out:$dll" (Join-Path $PSScriptRoot 'src\DesertActors.cs') (Join-Path $PSScriptRoot 'src\RoomPolicy.cs')
if ($LASTEXITCODE -ne 0) { throw 'Runtime build failed' }
& $compiler /nologo /optimize+ /platform:x64 /codepage:65001 /target:exe "/out:$check" "/reference:$dll" (Join-Path $PSScriptRoot 'tests\Check.cs')
if ($LASTEXITCODE -ne 0) { throw 'Check build failed' }
& $compiler /nologo /optimize+ /platform:x64 /codepage:65001 /target:exe "/out:$example" "/reference:$dll" (Join-Path $PSScriptRoot 'examples\LocalRoom.cs')
if ($LASTEXITCODE -ne 0) { throw 'Example build failed' }
& $check --no-model
if ($LASTEXITCODE -ne 0) { throw 'Basic self-test failed' }
if ($Model) {
    & $check $Model
    if ($LASTEXITCODE -ne 0) { throw 'Inference self-test failed' }
}
