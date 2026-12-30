$ErrorActionPreference='Stop'
$here=Split-Path -Parent $MyInvocation.MyCommand.Path
$root=Split-Path -Parent (Split-Path -Parent $here)
$csc=Join-Path ([Runtime.InteropServices.RuntimeEnvironment]::GetRuntimeDirectory()) 'csc.exe'
$exe=Join-Path $here 'Bridge.tmp.exe'
$files=@('AirOpsTypes','AirOpsLedger','AirOpsRules','CampaignAirQueue','AirOpsCampaignBridge','NativeCampaignFlights','SteamAirTimings') | ForEach-Object {Join-Path $root ('src/AirOps/'+$_+'.cs')}
try{
& $csc /nologo /target:exe "/out:$exe" /r:System.Core.dll /r:System.Runtime.Serialization.dll (Join-Path $here 'HostStub.cs') (Join-Path $here 'BridgeTests.cs') $files
if($LASTEXITCODE -ne 0){throw 'Bridge build failed'}
& $exe
if($LASTEXITCODE -ne 0){throw 'Bridge tests failed'}
}finally{if(Test-Path -LiteralPath $exe){Remove-Item -LiteralPath $exe -Force}}
