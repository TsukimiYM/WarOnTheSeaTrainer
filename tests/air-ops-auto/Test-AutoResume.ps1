$ErrorActionPreference='Stop'
$root=(Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
Add-Type -Path @((Join-Path $root 'src/AirOps/SteamAutoResume.cs'), (Join-Path $PSScriptRoot 'AutoResumeTests.cs')) -ReferencedAssemblies @('System.dll','System.Core.dll','System.Web.Extensions.dll')
[AutoResumeTests]::Run()
