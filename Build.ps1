#Requires -Version 5.1
[CmdletBinding()]
param(
    [string]$GameRoot,
    [string]$BepInExRoot
)

$ErrorActionPreference = 'Stop'
# Windows PowerShell 5.1 can leave $PSScriptRoot empty during -File parameter binding.
if (!$PSBoundParameters.ContainsKey('GameRoot')) {
    $GameRoot = (Join-Path $PSScriptRoot '..\..')
}
$managed = Join-Path $GameRoot 'WarOnTheSea_Data\Managed'
if (!$BepInExRoot) { $BepInExRoot = Join-Path $GameRoot 'BepInEx' }
$core = Join-Path $BepInExRoot 'core'
$references = @(
    foreach ($name in 'mscorlib', 'System', 'System.Core', 'UnityEngine', 'UnityEngine.UI', 'Assembly-CSharp') {
        Join-Path $managed "$name.dll"
    }
    Join-Path $core 'BepInEx.dll'
    Join-Path $core '0Harmony.dll'
)
foreach ($path in $references) {
    if (!(Test-Path -LiteralPath $path -PathType Leaf)) { throw "Missing reference: $path" }
}

# Warn about unverified game assemblies without blocking compilation.
$expected = 'FBF56B1F76811DC6D667AC25B12DA87AED1849C1DF97865A0ADAF98104B31A7D'
$actual = (Get-FileHash -LiteralPath (Join-Path $managed 'Assembly-CSharp.dll') -Algorithm SHA256).Hash
Write-Host "Assembly-CSharp.dll SHA-256: $actual"
if ($actual -ne $expected) { Write-Warning "Expected $expected. Game compatibility is unverified." }

$sdk = dotnet --list-sdks | Select-Object -Last 1
if ($sdk -notmatch '^(\S+) \[(.+)\]$') { throw 'Install a .NET SDK with Roslyn.' }
$compiler = Join-Path $Matches[2] "$($Matches[1])\Roslyn\bincore\csc.dll"
if (!(Test-Path -LiteralPath $compiler -PathType Leaf)) { throw "Missing compiler: $compiler" }

$src = Join-Path $PSScriptRoot 'src'
$sources = (Get-ChildItem -LiteralPath $src -File -Filter '*.cs' | Sort-Object Name).FullName
if (!$sources) { throw "No C# sources in $src" }
$localeFiles = Get-ChildItem (Join-Path $PSScriptRoot 'locales') -File -Filter '*.lang' | Sort-Object Name
if (!$localeFiles) { throw 'No language files in locales' }
$resArgs = @($localeFiles | ForEach-Object { "/resource:$($_.FullName),WotsTrainer109A.locales.$($_.Name)" })
$legalFiles = @('LICENSE', 'LICENSE.zh-CN.md', 'LICENSE-EXCEPTION.md', 'THIRD-PARTY-NOTICES.md') | ForEach-Object { Join-Path $PSScriptRoot $_ }
foreach ($lf in $legalFiles) {
    if (!(Test-Path -LiteralPath $lf -PathType Leaf)) { throw "Missing legal file: $lf" }
}
$resArgs += @($legalFiles | ForEach-Object { "/resource:$_,WotsTrainer109A.legal.$([System.IO.Path]::GetFileName($_))" })

$refs = @($references | ForEach-Object { "/r:$_" })
$out = Join-Path $PSScriptRoot 'dist'
$null = New-Item -ItemType Directory -Force -Path $out
$dll = Join-Path $out 'WarOnTheSeaTrainer-Extended.dll'
& dotnet $compiler /nologo /langversion:7.3 /optimize+ /deterministic+ /warnaserror+ /nostdlib+ /target:library @refs @resArgs "/out:$dll" @sources
if ($LASTEXITCODE -ne 0) { throw "Compilation failed (exit $LASTEXITCODE)." }
$localeOut = Join-Path $out 'locales'
$null = New-Item -ItemType Directory -Force -Path $localeOut
Copy-Item -LiteralPath $localeFiles.FullName -Destination $localeOut -Force
Write-Host "Built $($sources.Count) sources using $sdk"
Get-FileHash -LiteralPath $dll -Algorithm SHA256 | Format-List Path, Hash
