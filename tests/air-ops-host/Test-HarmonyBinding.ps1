[CmdletBinding()]
param([Parameter(Mandatory=$true)][string]$GameRoot,[string]$CandidateDll)
$ErrorActionPreference='Stop'
$repo=(Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
if(!$CandidateDll){$CandidateDll=Join-Path $repo 'dist\WarOnTheSeaTrainer.dll'}
$hostDll=Join-Path $GameRoot 'WarOnTheSea_Data\Managed\Assembly-CSharp.dll'
if((Get-FileHash -LiteralPath $hostDll).Hash -ne 'A51D4F345EF4EB6CA49D5C1DA489B963E50C7BD8D0196F20755B562F4D46BC9C'){throw 'Unexpected host build'}
$compiler=Join-Path ([Runtime.InteropServices.RuntimeEnvironment]::GetRuntimeDirectory()) 'csc.exe'
if(!(Test-Path -LiteralPath $compiler)){ $compiler=Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe' }
if(!(Test-Path -LiteralPath $compiler)){throw '.NET Framework C# compiler unavailable'}
$testPath=Join-Path $PSScriptRoot ('.binding-test-'+[Guid]::NewGuid().ToString('N')+'.exe')
try {
    & $compiler /nologo /optimize+ /target:exe "/out:$testPath" (Join-Path $PSScriptRoot 'VerifyHarmonyBinding.cs')
    if($LASTEXITCODE -ne 0){throw 'Test compiler failed'}
    & $testPath $GameRoot $CandidateDll (Join-Path $repo 'src\AirOps\SteamAirHooks.cs')
    if($LASTEXITCODE -ne 0){ throw 'Harmony binding lookup failed' }
} finally {if(Test-Path -LiteralPath $testPath){ Remove-Item -LiteralPath $testPath -Force }}

