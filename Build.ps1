#Requires -Version 5.1
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$GameRoot,
    [string]$BepInExRoot
)

$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($GameRoot)) {
    throw 'Specify -GameRoot pointing to the War on the Sea installation.'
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

# Harmony targets depend on the verified Steam release assembly.
$expectedHash = 'A51D4F345EF4EB6CA49D5C1DA489B963E50C7BD8D0196F20755B562F4D46BC9C'
$actual = (Get-FileHash -LiteralPath (Join-Path $managed 'Assembly-CSharp.dll') -Algorithm SHA256).Hash
if ($actual -ne $expectedHash) { throw "Unsupported Assembly-CSharp.dll ($actual). Expected $expectedHash." }

$sdk = dotnet --list-sdks | Select-Object -Last 1
if ($sdk -notmatch '^(\S+) \[(.+)\]$') { throw 'Install a .NET SDK with Roslyn.' }
$compiler = Join-Path $Matches[2] "$($Matches[1])\Roslyn\bincore\csc.dll"
if (!(Test-Path -LiteralPath $compiler -PathType Leaf)) { throw "Missing compiler: $compiler" }

$src = Join-Path $PSScriptRoot 'src'
$sources = (Get-ChildItem -LiteralPath $src -File -Recurse -Filter '*.cs' | Sort-Object Name).FullName
if (!$sources) { throw "No C# sources in $src" }
$localeFiles = Get-ChildItem (Join-Path $PSScriptRoot 'locales') -File -Filter '*.lang' | Sort-Object Name
if (!$localeFiles) { throw 'No language files in locales' }
$resArgs = @($localeFiles | ForEach-Object { "/resource:$($_.FullName),WotsExtendedTrainer.locales.$($_.Name)" })
$legalFiles = @('LICENSE', 'LICENSE.zh-CN.md', 'LICENSE-EXCEPTION.md', 'THIRD-PARTY-NOTICES.md') | ForEach-Object { Join-Path $PSScriptRoot $_ }
foreach ($lf in $legalFiles) {
    if (!(Test-Path -LiteralPath $lf -PathType Leaf)) { throw "Missing legal file: $lf" }
}
$resArgs += @($legalFiles | ForEach-Object { "/resource:$_,WotsExtendedTrainer.legal.$([System.IO.Path]::GetFileName($_))" })

$refs = @($references | ForEach-Object { "/r:$_" })
$out = Join-Path $PSScriptRoot 'dist'
$null = New-Item -ItemType Directory -Force -Path $out
$dll = Join-Path $out 'WarOnTheSeaTrainer.dll'
& dotnet $compiler /nologo /langversion:7.3 /optimize+ /deterministic+ /warnaserror+ /nostdlib+ /target:library @refs @resArgs "/out:$dll" @sources
if ($LASTEXITCODE -ne 0) { throw "Compilation failed (exit $LASTEXITCODE)." }
$localeOut = Join-Path $out 'locales'
$null = New-Item -ItemType Directory -Force -Path $localeOut
Copy-Item -LiteralPath $localeFiles.FullName -Destination $localeOut -Force
Write-Host "Built Steam Vanilla ($($sources.Count) sources) using $sdk"
Get-FileHash -LiteralPath $dll -Algorithm SHA256 | Format-List Path, Hash
