$ErrorActionPreference='Stop'
$here=Split-Path -Parent $MyInvocation.MyCommand.Path
$root=Split-Path -Parent (Split-Path -Parent $here)
$framework=[Runtime.InteropServices.RuntimeEnvironment]::GetRuntimeDirectory()
$csc=Join-Path $framework 'csc.exe'
if (!(Test-Path -LiteralPath $csc)) {throw 'Run in Windows PowerShell with .NET Framework 4.x compiler.'}
$source=Join-Path $root 'src/AirOps'
$exe=Join-Path $here 'QueueTests.tmp.exe'
try {
 & $csc /nologo /target:exe "/out:$exe" /r:System.Core.dll /r:System.Runtime.Serialization.dll (Join-Path $here 'QueueTests.cs') (Join-Path $source 'AirOpsTypes.cs') (Join-Path $source 'AirOpsLedger.cs') (Join-Path $source 'AirOpsRules.cs') (Join-Path $source 'CampaignAirQueue.cs') (Join-Path $source 'SteamAirTimings.cs') (Join-Path $source 'CampaignAirViewModel.cs') (Join-Path $source 'SteamAirCommands.cs')
 if ($LASTEXITCODE -ne 0) {throw 'Compilation failed.'}
 & $exe
 if ($LASTEXITCODE -ne 0) {throw 'Regression failed.'}
} finally {if(Test-Path -LiteralPath $exe){Remove-Item -LiteralPath $exe -Force}}
