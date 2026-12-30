$ErrorActionPreference='Stop'
$here=$PSScriptRoot
$root=Split-Path -Parent (Split-Path -Parent $here)
$csc=Join-Path ([Runtime.InteropServices.RuntimeEnvironment]::GetRuntimeDirectory()) 'csc.exe'
$exe=Join-Path $here 'Recovery.tmp.exe'
try{
 $files=@('AirOpsTypes','AirOpsLedger','AirOpsRules','CampaignAirQueue','SteamRecovery')|ForEach-Object {Join-Path $root ('src/AirOps/'+$_+'.cs')}
 & $csc /nologo /target:exe "/out:$exe" /r:System.Core.dll (Join-Path $here 'RecoveryTests.cs') $files
 if($LASTEXITCODE){throw 'Recovery state build'}
 & $exe
 if($LASTEXITCODE){throw 'Recovery state tests'}
}finally{if(Test-Path -LiteralPath $exe){Remove-Item -LiteralPath $exe -Force}}