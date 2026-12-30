#Requires -Version 5.1
param([Parameter(Mandatory=$true)][string]$GameRoot)
$ErrorActionPreference='Stop'
$repo=(Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$core=Join-Path $GameRoot 'BepInEx\core'
$managed=Join-Path $GameRoot 'WarOnTheSea_Data\Managed'
$dll=Join-Path $repo 'dist\WarOnTheSeaTrainer.dll'
$framework=[Runtime.InteropServices.RuntimeEnvironment]::GetRuntimeDirectory()
$sdk=dotnet --list-sdks | Select-Object -Last 1
if($sdk -notmatch '^(\S+) \[(.+)\]$'){throw 'Missing Roslyn compiler'}
$csc=Join-Path $Matches[2] "$($Matches[1])\Roslyn\bincore\csc.dll"
$refs=@('mscorlib','System','System.Core' | ForEach-Object {"/r:$(Join-Path $framework "$_.dll")"})
$refs+="/r:$(Join-Path $core '0Harmony.dll')"
$resources=@(Get-ChildItem (Join-Path $repo 'locales') -Filter '*.lang' | ForEach-Object {
    "/resource:$($_.FullName),WotsExtendedTrainer.locales.$($_.Name)"
})
$sources=@('src\DirectCargo.cs','src\TrainerLocale.cs','tests\direct-cargo\Host.cs','tests\direct-cargo\Fixture.cs' |
    ForEach-Object {Join-Path $repo $_})
$exe=Join-Path $PSScriptRoot ('.fixture-'+[Guid]::NewGuid().ToString('N')+'.exe')
try {
    & dotnet $csc /nologo /langversion:7.3 /warnaserror+ /optimize+ /nostdlib+ /target:exe @refs @resources "/out:$exe" @sources
    if($LASTEXITCODE){throw 'Failed to compile cargo regression fixture'}
    & $exe $core
    if($LASTEXITCODE){throw "Cargo regression failed ($LASTEXITCODE)"}
} finally {
    if(Test-Path -LiteralPath $exe){Remove-Item -LiteralPath $exe -Force}
}

# Check the shipping assembly and the real Steam host without running game code.
Add-Type -Path (Join-Path $core 'Mono.Cecil.dll')
$resolver=New-Object Mono.Cecil.DefaultAssemblyResolver
$resolver.AddSearchDirectory($core)
$resolver.AddSearchDirectory($managed)
$params=New-Object Mono.Cecil.ReaderParameters
$params.AssemblyResolver=$resolver
$game=[Mono.Cecil.AssemblyDefinition]::ReadAssembly((Join-Path $managed 'Assembly-CSharp.dll'),$params)
$trainer=[Mono.Cecil.AssemblyDefinition]::ReadAssembly($dll,$params)
function Require-Method($type,[string]$name,[string]$signature){
    $methods=@($type.Methods | Where-Object {
        $_.Name -ceq $name -and (($_.Parameters | ForEach-Object {$_.ParameterType.FullName}) -join ',') -ceq $signature
    })
    if($methods.Count -ne 1){throw "Expected one $($type.Name).$name($signature)"}
    return $methods[0]
}
function Get-Calls($method){
    $method.Body.Instructions | Where-Object {$_.Operand -is [Mono.Cecil.MethodReference]} |
        ForEach-Object {$_.Operand.DeclaringType.Name+'::'+$_.Operand.Name}
}
try {
    $cargo=$trainer.MainModule.GetType('WotsExtendedTrainer.DirectCargo')
    $plugin=$trainer.MainModule.GetType('WotsExtendedTrainer.TrainerPlugin')
    $install=Require-Method $cargo 'Install' 'System.String'
    $targets=@(
        @('CampaignManager','StartCampaign','System.String','ResetMode',''),
        @('CampaignManager','LoadCampaign','System.String','ResetMode',''),
        @('CampaignInterface','QuitCampaign','','ResetMode',''),
        @('Utilities','ReloadMain','','ResetMode',''),
        @('CargoInterface','SetCargoInterface','MobileMapObject,System.Int32,MapLocation','Remember','CargoInterface,MobileMapObject,System.Int32'),
        @('CargoInterface','LoadCargo','System.Int32','Full','CargoInterface,System.Int32'),
        @('CargoInterface','LoadPartialCargo','System.Int32','Partial','CargoInterface,System.Int32')
    )
    $bindings=@($install.Body.Instructions | Where-Object {
        $_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.Name -ceq 'Attach'
    })
    if($bindings.Count -ne $targets.Count){throw 'Incorrect cargo hook count'}
    foreach($row in $targets){
        $owner,$name,$argsText,$callback,$patchArgs=$row
        $target=Require-Method ($game.MainModule.GetType($owner)) $name $argsText
        $patch=Require-Method $cargo $callback $patchArgs
        if($target.ReturnType.FullName -ne 'System.Void' -or $target.IsStatic -ne ($owner -eq 'Utilities')){
            throw "Host signature mismatch for $owner.$name"
        }
        $boolPrefix=$callback -in 'Full','Partial'
        $parameters=($patch.Parameters | ForEach-Object Name) -join ','
        $expected=if($boolPrefix){'__instance,__0'}elseif($callback -eq 'Remember'){'__instance,__0,__1'}else{''}
        $returns=if($boolPrefix){'System.Boolean'}else{'System.Void'}
        if(!$patch.IsStatic -or $patch.ReturnType.FullName -ne $returns -or $parameters -cne $expected){
            throw "Invalid patch signature for $callback"
        }
        # Attach receives the callback name and postfix flag as its last two arguments.
        $flag=if($callback -eq 'Remember'){'ldc.i4.1'}else{'ldc.i4.0'}
        $matched=@(foreach($call in $bindings){
            if($call.Previous.OpCode.Name -ne $flag -or $call.Previous.Previous.Operand -cne $callback){continue}
            $ins=$call.Previous.Previous.Previous
            while($ins -and $ins.OpCode.Name -ne 'ldstr'){$ins=$ins.Previous}
            if($ins -and $ins.Operand -ceq $name -and $ins.Previous.Previous.Operand.FullName -ceq $owner){$call}
        })
        if($matched.Count -ne 1){throw "Missing registration $owner.$name -> $callback"}
    }
    $draw=@(Get-Calls (Require-Method $plugin 'DrawCampaignTools' ''))
    $position=[Array]::IndexOf($draw,'DirectCargo::DrawToggle')
    if($position -lt 1 -or $draw[$position+1] -ne 'GUILayout::EndScrollView' -or $draw -notcontains 'DirectCargo::get_Ready'){
        throw 'Missing direct cargo toggle inside campaign scroll view'
    }
    if((Get-Calls (Require-Method $plugin 'Awake' '')) -notcontains 'DirectCargo::Install' -or
       (Get-Calls (Require-Method $plugin 'OnDestroy' '')) -notcontains 'DirectCargo::Uninstall'){
        throw 'Missing cargo lifecycle integration'
    }
    $imports=@($cargo.Methods | ForEach-Object {$_.Body.Instructions} | ForEach-Object {$_.Operand} |
        Where-Object {$_ -is [Mono.Cecil.MemberReference] -and $_.DeclaringType.Scope.Name -in 'Assembly-CSharp','UnityEngine','0Harmony'})
    foreach($member in $imports){
        if(!$member.Resolve()){throw "Unresolved cargo import $member"}
        if($member.FullName -match 'MapLocation::|SetCargoChange\(|UnloadAllCargo\(|CheckLocationTakeover\(|SetFireToLocation\(|::SaveCampaign\('){
            throw "Forbidden shore or save API $member"
        }
    }
    $native=$game.MainModule.GetType('CargoInterface')
    if((Get-Calls (Require-Method $native 'CheckCargo' '')) -notcontains 'CargoInterface::SetCargoInterface'){
        throw 'Native cargo refresh no longer updates the selection snapshot'
    }
    Write-Host "PASS DirectCargo Steam bindings 7/7, campaign UI/lifecycle, $($imports.Count) host references resolved."
} finally {
    $trainer.Dispose()
    $game.Dispose()
    $resolver.Dispose()
}
