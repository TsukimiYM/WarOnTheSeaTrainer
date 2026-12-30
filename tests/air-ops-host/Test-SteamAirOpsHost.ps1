[CmdletBinding()]
param(
    [Parameter(Mandatory=$true)][string]$GameRoot,
    [string]$CandidateDll
)
$ErrorActionPreference='Stop'
$repo=(Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
if(!$CandidateDll){$CandidateDll=Join-Path $repo 'dist\WarOnTheSeaTrainer.dll'}
$managed=Join-Path $GameRoot 'WarOnTheSea_Data\Managed'
$core=Join-Path $GameRoot 'BepInEx\core'
$hostDll=Join-Path $managed 'Assembly-CSharp.dll'
$expected='A51D4F345EF4EB6CA49D5C1DA489B963E50C7BD8D0196F20755B562F4D46BC9C'
if((Get-FileHash -LiteralPath $hostDll).Hash -ne $expected){throw 'Host build does not match the baseline'}
Add-Type -Path (Join-Path $core 'Mono.Cecil.dll')
$resolver=New-Object Mono.Cecil.DefaultAssemblyResolver
foreach($d in @($managed,$core,(Split-Path $CandidateDll))){$resolver.AddSearchDirectory($d)}
$params=New-Object Mono.Cecil.ReaderParameters
$params.AssemblyResolver=$resolver
$game=[Mono.Cecil.AssemblyDefinition]::ReadAssembly($hostDll,$params)
$plugin=[Mono.Cecil.AssemblyDefinition]::ReadAssembly($CandidateDll,$params)
$script:passed=0
$script:failed=0
function Assert([bool]$condition,[string]$name){
    if($condition){$script:passed++;Write-Host "PASS $name"}
    else{$script:failed++;Write-Host "FAIL $name"}
}
function Method($module,[string]$declaring,[string]$method){
    $type=$module.GetType($declaring)
    if(!$type){throw "Type absent: $declaring"}
    $found=@($type.Methods|Where-Object Name -CEQ $method)
    if($found.Count -ne 1){throw "Expected unique method $declaring::$method, got $($found.Count)"}
    return $found[0]
}
function Assert-IL([string]$declaring,[string]$method,[string[]]$operands){
    $m=Method $plugin.MainModule $declaring $method
    $body=@($m.Body.Instructions|ForEach-Object {if($_.Operand -is [Mono.Cecil.MemberReference]){$_.Operand.DeclaringType.Name+'::'+$_.Operand.Name}elseif($_.Operand -is [string]){$_.Operand}})
    foreach($operand in $operands){Assert ($body -ccontains $operand) "$method IL -> $operand"}
}
try {
    # Detect actual source registrations, and ensure both the host signature and
    # compiled callback signature support Harmony's special parameters.
    $hooks=$plugin.MainModule.GetType('WotsAirOps.SteamAirHooks')
    $install=Method $plugin.MainModule $hooks.FullName 'Install'
    $source=Get-Content -LiteralPath (Join-Path $repo 'src\AirOps\SteamAirHooks.cs') -Raw
    $calls=[regex]::Matches($source,'Hook\s*\(\s*typeof\((?<host>\w+)\)\s*,\s*"(?<name>\w+)"\s*,\s*(?<prefix>null|"\w+")\s*,\s*(?<postfix>null|"\w+")(?<args>[^;]*?)\)\s*;')
    $aliases=@{string='System.String';int='System.Int32';bool='System.Boolean';GameObjectAnimator='WorldMapStrategyKit.GameObjectAnimator';MobileMapObject='MobileMapObject';Vector2='UnityEngine.Vector2'}
    Assert ($calls.Count -ge 17) "At least 17 campaign hook targets loaded from source, actual $($calls.Count)"
    foreach($targetName in 'CampaignInterface.QuitCampaign','Utilities.ReloadMain'){
        $resetHooks=@($calls|Where-Object {
            ($_.Groups['host'].Value+'.'+$_.Groups['name'].Value) -ceq $targetName -and
            $_.Groups['prefix'].Value -ceq '"ResetSession"' -and $_.Groups['postfix'].Value -ceq 'null'
        })
        Assert ($resetHooks.Count -eq 1) "$targetName has one ResetSession prefix"
    }
    Assert-IL 'WotsAirOps.SteamAirHooks' 'ResetSession' @('SteamAirHooks::loaded','AirOpsCampaignBridge::Reset')
    $compiledCalls=@($install.Body.Instructions|Where-Object {$_.Operand -is [Mono.Cecil.MethodReference] -and $_.Operand.Name -eq 'Hook' -and $_.Operand.DeclaringType.FullName -eq $hooks.FullName})
    Assert ($compiledCalls.Count -eq $calls.Count) "Compiled registration calls match source count $($calls.Count)"
    $installStrings=@($install.Body.Instructions|Where-Object {$_.Operand -is [string]}|ForEach-Object Operand)
    foreach($match in $calls){
        $hostName=$match.Groups['host'].Value
        $name=$match.Groups['name'].Value
        $argMatches=[regex]::Matches($match.Groups['args'].Value,'typeof\((\w+)\)')
        $expectedTypes=@(foreach($am in $argMatches){$n=$am.Groups[1].Value;if($aliases.ContainsKey($n)){$aliases[$n]}else{$n}})
        $targets=@($game.MainModule.GetType($hostName).Methods|Where-Object {$_.Name -ceq $name -and ((@($_.Parameters|ForEach-Object {$_.ParameterType.FullName}) -join ',') -ceq ($expectedTypes -join ','))})
        Assert ($targets.Count -eq 1) "$hostName.$name($($expectedTypes -join ',')) unique real target"
        Assert ($installStrings -ccontains $name) "$hostName.$name compiled target name"
        if($targets.Count -ne 1){continue}
        $target=$targets[0]
        foreach($slot in 'prefix','postfix'){
            $callback=$match.Groups[$slot].Value.Trim('"')
            if($callback -eq 'null'){continue}
            Assert ($installStrings -ccontains $callback) "$callback compiled registration name"
            $patch=Method $plugin.MainModule $hooks.FullName $callback
            $ok=$patch.IsStatic -and (($patch.ReturnType.FullName -eq 'System.Void') -or ($slot -eq 'prefix' -and $patch.ReturnType.FullName -eq 'System.Boolean'))
            foreach($parameter in $patch.Parameters){
                $kind=$parameter.Name
                $type=$parameter.ParameterType.FullName
                if($kind -eq '__instance'){$ok=$ok -and !$target.IsStatic -and ($type -eq $hostName)}
                elseif($kind -eq '__result'){$ok=$ok -and ($target.ReturnType.FullName -ne 'System.Void') -and ($type -eq ($target.ReturnType.FullName+'&'))}
                elseif($kind -match '^__(\d+)$'){
                    $ix=[int]$Matches[1]
                    $ok=$ok -and ($ix -lt $target.Parameters.Count)
                    if($ix -lt $target.Parameters.Count){$ok=$ok -and ($type -eq $target.Parameters[$ix].ParameterType.FullName)}
                }
                else{$ok=$false}
            }
            Assert $ok "$callback Harmony $slot signature"
        }
    }

    # Auto-resume adapter has its own pair of explicit installations.
    $auto=Method $plugin.MainModule 'WotsAirOps.SteamAutoResume' 'Install'
    $autoStrings=@($auto.Body.Instructions|Where-Object {$_.Operand -is [string]}|ForEach-Object Operand)
    Assert-IL 'WotsAirOps.SteamAirHooks' 'Install' @('SteamAutoResume::Install')
    $nightGate=@('CarrierWeather::get_Enabled','AirPlatformId::TryParseShip','Utilities::IsCarrier')
    Assert-IL 'WotsAirOps.SteamAutoResume' 'Tick' $nightGate
    Assert-IL 'WotsAirOps.SteamAirHooks' 'Arrived' ($nightGate + @('CampaignManager::GetMobileEndurance','AutoPlayerManager::MoveGoaToEscorted'))
    foreach($row in @(@('LaunchAutoScouts','DeferAll',''),@('LaunchAutoScout','DeferOne','System.String'))){
        ${nativeMethod}=Method $game.MainModule 'AutoPlayerManager' $row[0]
        $patch=Method $plugin.MainModule 'WotsAirOps.SteamAutoResume' $row[1]
        Assert (((@(${nativeMethod}.Parameters|ForEach-Object {$_.ParameterType.FullName}) -join ',') -ceq $row[2]) -and ${nativeMethod}.ReturnType.FullName -ceq 'System.Void') "$($row[0]) real target"
        Assert (($autoStrings -contains $row[0]) -and ($autoStrings -contains $row[1])) "$($row[0]) / $($row[1]) compiled name pair"
        Assert ($patch.IsStatic -and $patch.ReturnType.FullName -ceq 'System.Boolean' -and ((@($patch.Parameters|ForEach-Object {$_.ParameterType.FullName}) -join ',') -ceq $row[2])) "$($row[1]) Harmony prefix signature"
    }
    Assert-IL 'WotsExtendedTrainer.CarrierTools' 'Transpile' @('ReadPortCapacity')
    Assert-IL 'WotsExtendedTrainer.CarrierTools' 'ReadPortCapacity' @('AirOpsCampaignBridge::get_IsInitialized','CampaignManager::GetShipAircraftAlreadyInAir','SteamAirTimings::PortTargets')

    # Resolve every unique external member and type reference from the *actual*
    # compiled AirOps namespace against the real installed managed assemblies.
    $refs=@{}
    function Add-Refs($type){
        foreach($n in $type.NestedTypes){Add-Refs $n}
        foreach($m in $type.Methods){
            if(!$m.HasBody){continue}
            foreach($i in $m.Body.Instructions){
                if($i.Operand -isnot [Mono.Cecil.MemberReference]){continue}
                $r=$i.Operand
                if($r -is [Mono.Cecil.TypeReference]){$t=$r}else{$t=$r.DeclaringType}
                if(!$t){continue}
                $scope=$t.Scope
                if($scope.Name -notin @('Assembly-CSharp','UnityEngine','UnityEngine.UI','BepInEx','0Harmony')){continue}
                $refs[$scope.Name+':'+$r.FullName]=$r
            }
        }
    }
    foreach($t in $plugin.MainModule.Types|Where-Object Namespace -CEQ 'WotsAirOps'){Add-Refs $t}
    Assert ($refs.Count -gt 100) "Substantial external operand set $($refs.Count)"
    $unresolved=@(foreach($key in ($refs.Keys | Sort-Object)){
        try {if($null -eq $refs[$key].Resolve()){Write-Output $key}}
        catch{Write-Output ($key+': '+$_.Exception.Message)}
    })
    Assert ($unresolved.Count -eq 0) "$($refs.Count) referenced real external metadata operands resolved"
    foreach($line in $unresolved){Write-Host "UNRESOLVED $line"}

    # Structural checks of compiled navigation and UI binding (not scene tests).
    Assert-IL 'WotsAirOps.SteamAirHooks' 'Open' @('CampaignAirOpsEntry::OpenNative')
    Assert-IL 'WotsAirOps.CampaignAirOpsEntry' 'Pump' @('CampaignInterface::dataPanelText','CampaignInterface::mobileMapText','CampaignAirWorld::StartingPlatform','CampaignAirOpsEntry::SelectedGroup','CampaignAirOpsEntry::MakeButton','GameObject::get_activeInHierarchy','Canvas::get_rootCanvas','CampaignAirOpsEntry::PlaceOutsideCard')
    Assert-IL 'WotsAirOps.CampaignAirOpsEntry' 'PlaceOutsideCard' @('RectTransform::GetWorldCorners','Transform::InverseTransformPoint','RectTransform::set_anchoredPosition')
    Assert-IL 'WotsAirOps.CampaignAirWorld' 'StartingPlatform' @('CampaignInterface::dataPanelText','CampaignInterface::mobileMapSeaToolbars','MapLocation::locationID','AirPlatformId::ForAirfield','AirPlatformId::ForShip')
    Assert-IL 'WotsAirOps.CampaignAirOpsEntry' 'SelectedGroup' @('CampaignInterface::mobileMapAirToolbars','NativeCampaignFlights::AdoptOrFind')
    Assert-IL 'WotsAirOps.CampaignAirOpsEntry' 'OpenFromSelection' @('CampaignAirOpsEntry::OpenGroup','CampaignAirWorld::StartingPlatform','CampaignAirViewModel::Open')
    Assert-IL 'WotsAirOps.CampaignAirOpsEntry' 'OpenGroup' @('CampaignAirViewModel::OpenTask','CampaignAirOpsEntry::Show')
    Assert-IL 'WotsAirOps.CampaignAirOpsEntry' 'Hide' @('CampaignAirViewModel::Close')
    Assert-IL 'WotsAirOps.CampaignAirOpsEntry' 'ReleaseInput' @('WMSK::set_allowUserDrag','WMSK::set_allowUserZoom','WMSK::set_allowUserKeys','WMSK::set_respectOtherUI','EventSystem::SetSelectedGameObject')
    Assert-IL 'WotsAirOps.NativeCampaignFlights' 'Spawn' @('CampaignInterface::CreateNewMobileObject','CampaignManager::playerMobile')
    Assert-IL 'WotsExtendedTrainer.TrainerPlugin' 'Update' @('CampaignAirOpsEntry::get_CapturesInput','TrainerHotkey::IsTriggeredThisFrame')
    Assert-IL 'WotsAirOps.CampaignAirOpsWindow' 'Draw' @('Event::get_keyCode','Event::Use','CampaignAirOpsWindow::CloseDropdown')
    Assert-IL 'WotsAirOps.CampaignAirOpsWindow' 'DrawTitleBar' @('English','AirOpsStrings::English','AirOpsTheme::DrawComboButton')
    Assert-IL 'WotsAirOps.CampaignAirOpsWindow' 'SelectSpeed' @('CampaignInterface::SetTimeCompression')
    Assert-IL 'WotsAirOps.SteamAirHooks' 'Language' @('en','zh-CN','AirOpsStrings::English')
    Assert (($source -match '["]Language["]\s*,\s*["]en["]') -and ($source -match 'English\s*=\s*!\s*string\.Equals\([^;]+"zh-CN"')) 'English default and other language values fall back to English'
    Assert-IL 'WotsAirOps.SteamAirHooks' 'QuickLaunch' @('SteamAirHooks::QueueNative','AirOpsCampaignBridge::ReconcilePlatformsWithCampaign')
    Assert-IL 'WotsAirOps.SteamAirHooks' 'SubmitNative' @('SteamAirHooks::QueueNative')
    Assert-IL 'WotsAirOps.SteamAirHooks' 'QueueNative' @('CampaignAirWorld::ReadPreset','SteamAirCommands::QueueLaunch')
    Assert-IL 'WotsAirOps.SteamAirCommands' 'QueueLaunch' @('CampaignAirQueue::Dispatch','CampaignAirQueue::SetLaunch','CampaignAirQueue::Cancel')
    Assert-IL 'WotsAirOps.SteamAirHooks' 'AllowMove' @('NativeCampaignFlights::AllowNativeMove')
    Assert-IL 'WotsAirOps.NativeCampaignFlights' 'AllowNativeMove' @('NativeCampaignFlights::ReadyForReceipt')
    Assert-IL 'WotsAirOps.NativeCampaignFlights' 'ReadyForReceipt' @('NativeCampaignFlights::RecoveryPair','NativeCampaignFlights::AtReceiver')
    Assert-IL 'WotsAirOps.NativeCampaignFlights' 'Observe' @('NativeCampaignFlights::RecheckRecovery')
    Assert-IL 'WotsAirOps.NativeCampaignFlights' 'RecoverOne' @('NativeCampaignFlights::ReadyForReceipt','SteamAutoResume::Recovered')
    Assert-IL 'WotsAirOps.NativeCampaignFlights' 'RecheckRecovery' @('SteamRecovery::Release','CampaignManager::AirReturnToBase')
    Assert-IL 'WotsAirOps.CampaignAirWorld' 'ReadPreset' @('UnitListData::payloadDisplayNames','UnitListData::payloadIndexes')
    $preset=Method $plugin.MainModule 'WotsAirOps.CampaignAirWorld' 'ReadPreset'
    $instructions=@($preset.Body.Instructions)
    $labels=@($instructions|Where-Object {$_.Operand -is [Mono.Cecil.FieldReference] -and $_.Operand.Name -eq 'payloadDisplayNames'})
    $indices=@($instructions|Where-Object {$_.Operand -is [Mono.Cecil.FieldReference] -and $_.Operand.Name -eq 'payloadIndexes'})
    Assert ($labels.Count -ge 2 -and $indices.Count -ge 1 -and $labels[-1].Offset -lt $indices[0].Offset) 'Preset last-option gate precedes optional payload read'
    Write-Host ('Candidate SHA256: '+(Get-FileHash -LiteralPath $CandidateDll).Hash)
    Write-Host "Host integration metadata/structural checks: $passed/$($passed+$failed) passed."
    Write-Host 'LIMIT: no Harmony detour execution, Unity scene, actual game launch, or visual/UI behavior simulated or verified.'
    if($failed -ne 0){exit 1}
} finally {$plugin.Dispose();$game.Dispose();$resolver.Dispose()}

