using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using WorldMapStrategyKit;
using WotsExtendedTrainer;
namespace WotsAirOps {
    internal static class SteamAirHooks {
        static Harmony patches;
        static ConfigEntry<string> locale;
        static bool loaded;
        static MethodInfo strikeIndex;
        static bool CampaignActive { get { return loaded && CampaignManager.instance!=null && CampaignManager.instance.isActiveAndEnabled && (SkirmishManager.instance==null||!SkirmishManager.instance.gameObject.activeSelf); } }
        internal static void Language(bool english){AirOpsStrings.English=english;if(locale!=null)locale.Value=english?"en":"zh-CN";}
        internal static void Install(ConfigFile config){
            locale=config.Bind("AirOperations","Language","en","Air Operations panel language: en or zh-CN. Other values use English.");
            AirOpsStrings.English=!string.Equals(locale.Value,"zh-CN",StringComparison.OrdinalIgnoreCase);
            patches=new Harmony("TrainerDev.steamAirOps");try{
                strikeIndex=AccessTools.Method(typeof(CampaignInterface),"GetAirStrikeIndex",Type.EmptyTypes);
                if(strikeIndex==null)throw new MissingMethodException("CampaignInterface.GetAirStrikeIndex");
                Hook(typeof(CampaignManager),"StartCampaign","Start",null,typeof(string));
                Hook(typeof(CampaignInterface),"QuitCampaign","ResetSession",null);
                Hook(typeof(Utilities),"ReloadMain","ResetSession",null);
                Hook(typeof(CampaignManager),"SetupCampaign",null,"WrapSetup",typeof(string));
                Hook(typeof(CampaignManager),"GetCampaignDataString",null,"Saved");
                Hook(typeof(CampaignManager),"GetGOADataForMobileMapObject",null,"Tag",typeof(GameObjectAnimator));
                Hook(typeof(CampaignInterface),"Update",null,"Frame");
                Hook(typeof(CampaignInterface),"CheckCampaignInput","AllowInput",null);
                Hook(typeof(CampaignInterface),"OpenCreateAirStrike","Open",null);
                Hook(typeof(CampaignInterface),"LaunchFirstIndexFound","QuickLaunch",null,typeof(MobileMapObject));
                Hook(typeof(CampaignInterface),"PlayerDoneNewAirStrike","SubmitNative",null);
                Hook(typeof(CampaignInterface),"MoveMobileToDestination","AllowMove",null,typeof(GameObjectAnimator),typeof(Vector2),typeof(bool),typeof(bool));
                Hook(typeof(CampaignInterface),"DestroyMapMobileObject","Removing",null,typeof(GameObjectAnimator));
                Hook(typeof(CampaignManager),"AirAttemptLand","Arrived",null,typeof(GameObjectAnimator));
                Hook(typeof(CampaignManager),"GetShipAircraftAlreadyInAir","InAir",null,typeof(string),typeof(int),typeof(int));
                Hook(typeof(CampaignManager),"SetAircraftReturnedToLocation","NativeField",null,typeof(MobileMapObject),typeof(int),typeof(bool));
                Hook(typeof(CampaignManager),"SetAircraftReturnedToShip","NativeShip",null,typeof(MobileMapObject),typeof(MobileMapObject),typeof(bool));
                SteamAutoResume.Install(patches);
            }catch(Exception ex){Uninstall();TrainerPlugin.Report(ex);}
        }
        static void Hook(Type type,string name,string before,string after,params Type[] args){
            var target=AccessTools.Method(type,name,args);if(target==null)throw new MissingMethodException(type.Name,name);
            patches.Patch(target,before==null?null:new HarmonyMethod(typeof(SteamAirHooks),before),after==null?null:new HarmonyMethod(typeof(SteamAirHooks),after));
        }
        internal static void Uninstall(){if(patches!=null){patches.UnpatchSelf();patches=null;}ResetSession();}
        static void ResetSession(){loaded=false;AirOpsCampaignBridge.Reset();}
        static void Start(string __0){
            ResetSession();if(!string.IsNullOrEmpty(__0)){
                using(var sr=File.OpenText(__0))AirOpsCampaignBridge.ReadCampaignLine(sr.ReadLine());
            }
        }
        static void WrapSetup(CampaignManager __instance,string __0,ref IEnumerator __result){__result=Complete(__result,__instance,!string.IsNullOrEmpty(__0));}
        static IEnumerator Complete(IEnumerator source,CampaignManager cm,bool save){
            try{while(source.MoveNext())yield return source.Current;}finally{var disp=source as IDisposable;if(disp!=null)disp.Dispose();}
            AirOpsCampaignBridge.OnCampaignInitialized(cm,save);
            foreach(var r in AirOpsCampaignBridge.Ledger.GetAllPlatforms()){var ids=new List<string>();foreach(var e in r.entries)ids.Add(e.aircraftPrefab);AircraftRegistry.Supply(ids);}
            loaded=true;
        }
        static void Saved(CampaignManager __instance,ref string __result){if(loaded)__result=AirOpsCampaignBridge.AugmentSaveLine(__result,__instance);}
        static void Tag(GameObjectAnimator __0,ref string __result){if(loaded)__result=NativeCampaignFlights.TagRow(__result,__0);}
        static void Frame(CampaignInterface __instance){if(CampaignActive&&LoadScreen.loadComplete){CampaignAirOpsEntry.Frame(__instance);SteamAutoResume.Tick(CampaignManager.instance);}}
        static bool AllowInput(){return !CampaignActive||!CampaignAirOpsEntry.CapturesInput;}
        static bool Open(CampaignInterface __instance){return !CampaignActive||!CampaignAirOpsEntry.OpenNative(__instance);}
        static bool AllowMove(GameObjectAnimator __0){return !loaded||NativeCampaignFlights.AllowNativeMove(__0);}
        static string PlatformForShip(MobileMapObject fleet,int index){
            return fleet==null||fleet.currentFaction!=0||fleet.type!=0||fleet.unitPrefabs==null||fleet.unitInstances==null||
                index<0||index>=fleet.unitPrefabs.Count||index>=fleet.unitInstances.Count?"":AirPlatformId.ForShip(fleet.unitPrefabs[index],fleet.unitInstances[index]);
        }
        static string LaunchPlatform(CampaignInterface ui){
            var go=ui.currentMapObject;if(go==null)return "";
            if(go.type==3){var l=go.GetComponent<MapLocation>();return l!=null&&l.currentFaction==0?AirPlatformId.ForAirfield(l.locationID):"";}
            return PlatformForShip(go.mobileMapObject,ui.GetShipHighlightedIndex());
        }
        static void NotifyDenied(AirOpsDecision d,string platform){
            AirPlatformRoster r;AirOpsCampaignBridge.Ledger.TryGetPlatform(platform,out r);
            Debug.LogWarning("[WotsAirOps] Native takeoff request: "+AirOpsStrings.Reason(d.reasonCode));
            if(ErrorPanel.instance!=null)ErrorPanel.instance.SetErrorMessage((d.blockReasons&AirOpsBlockReason.DeckDamaged)!=0?"DamagedAircraft":"NoAircraft",
                r!=null?r.displayName:platform,"","");
        }
        static AirOpsDecision QueueNative(CampaignInterface ui,string platform,string plane,int count){
            var world=new CampaignAirWorld(CampaignManager.instance);
            int p=ui.payloadDropdown==null?0:ui.payloadDropdown.value;int n=world.Presets(plane);string label="";
            var payload=new List<int>();string id;
            if(n>0 && !world.ReadPreset(plane,p>=0&&p<n?p:0,out label,out payload))return AirOpsDecision.Deny("INVALID_PRESET");
            return SteamAirCommands.QueueLaunch(new CampaignAirQueue(AirOpsCampaignBridge.Ledger,world),platform,plane,count,label,payload,out id);
        }
        // Native one-click scout calls this method before legacy stock/debit/cooldown.
        // Do not run its old immediate factory or impose its obsolete platform CD.
        static bool QuickLaunch(CampaignInterface __instance,MobileMapObject __0){
            if(!CampaignActive||__0==null||__0.currentFaction!=0||__0.type!=0)return true;
            var book=AirOpsCampaignBridge.Ledger;AirOpsCampaignBridge.ReconcilePlatformsWithCampaign(CampaignManager.instance);
            int i=__instance.GetShipHighlightedIndex();
            if(i<0&&__0.unitPrefabs!=null)for(int j=0;j<__0.unitPrefabs.Count;j++){
                AirPlatformRoster candidate;if(book.TryGetPlatform(PlatformForShip(__0,j),out candidate)&&candidate.isOperational)i=j;
            }
            var id=PlatformForShip(__0,i);AirPlatformRoster r;string plane=null;
            if(book.TryGetPlatform(id,out r)){
                // Preserve the existing effective native slot ordering; the unified
                // ledger decides availability, not the old stock string/CD.
                foreach(var model in CarrierTools.CurrentTypes(__0,i)){var stock=r.GetEntry(model);if(stock!=null&&stock.readyCount>0){plane=model;break;}}
                if(plane==null)foreach(var stock in r.entries)if(stock.readyCount>0){plane=stock.aircraftPrefab;break;}
            }
            if(plane==null){NotifyDenied(AirOpsDecision.Deny("INSUFFICIENT_READY_AIRCRAFT"),id);return false;}
            if(i>=0&&__instance.shipRosters!=null&&i<__instance.shipRosters.Count)__instance.shipRosters[i].highlightToggle.isOn=true;
            var decision=QueueNative(__instance,id,plane,1);if(!decision.allowed)NotifyDenied(decision,id);
            return false;
        }
        // Safety net for the stock submit button. The ordinary native opener is
        // still as in Dev.1; if a stock selector exists, its commit cannot bypass.
        static bool SubmitNative(CampaignInterface __instance){
            if(!CampaignActive||__instance.currentMapObject==null)return true;
            var id=LaunchPlatform(__instance);if(string.IsNullOrEmpty(id))return false;
            int i=(int)strikeIndex.Invoke(__instance,null);
            var models=__instance.prefabsToLaunch;var amounts=__instance.numberToLaunch;
            if(i<0||models==null||amounts==null||i>=models.Count||i>=amounts.Count||amounts[i]<=0)return false;
            AirOpsCampaignBridge.ReconcilePlatformsWithCampaign(CampaignManager.instance);
            var decision=QueueNative(__instance,id,models[i],amounts[i]);
            if(decision.allowed){__instance.isSelectingAircraftType=false;__instance.SelectMapObject(__instance.currentMapObject);}
            else NotifyDenied(decision,id);
            return false;
        }
        static void Removing(GameObjectAnimator __0){if(loaded)NativeCampaignFlights.Removing(__0);}
        static bool NativeField(CampaignManager __instance,MobileMapObject __0,int __1,bool __2){
            var t=loaded?NativeCampaignFlights.TaskFor(__0):null;if(t==null)return true;
            if(__2&&__1>0){
                string key;if(AirPlatformId.TryParseAirfield(t.homePlatformId,out key)){
                    var field=__instance.GetMapLocationObject(key);
                    if(field!=null&&field.currentFaction==0){var types=__instance.GetAirTypesAtLocation(field);int i=types==null?-1:types.IndexOf(t.aircraftPrefab);
                        if(i>=0){if(field.destroyedAir==null)field.destroyedAir=new List<int>();while(field.destroyedAir.Count<types.Count)field.destroyedAir.Add(0);
                            field.destroyedAir[i]+=Math.Min(__1,t.count);}
                    }
                }
                NativeCampaignFlights.RecordLoss(__instance,t,__1);
            }
            return false;
        }
        static bool NativeShip(MobileMapObject __0){return !loaded||NativeCampaignFlights.TaskFor(__0)==null;}
        static bool InAir(CampaignManager __instance,string __0,int __1,int __2,ref int[] __result){
            if(!loaded||__2!=0)return true;
            AirPlatformRoster r;if(!AirOpsCampaignBridge.Ledger.TryGetPlatform(AirPlatformId.ForShip(__0,__1),out r))return true;
            var fleet=__instance.GetGameObjectAnimatorContainingShip(__instance.playerMobile,__0,__1);
            if(fleet==null)return true;var m=fleet.mobileMapObject;int ix=__instance.GetIndexOfShipInMobileMapObject(m,__0,__1);
            var types=CarrierTools.CurrentTypes(m,ix);var arr=new int[types.Count];
            foreach(var go in __instance.playerMobile){
                var a=go==null?null:go.mobileMapObject;
                if(a==null||a.type!=1||a.createdBy==null||a.createdBy.Count!=2||a.createdBy[0]!=__0||a.createdBy[1]!=__1.ToString()||a.unitPrefabs==null||a.unitPrefabs.Count==0)continue;
                int slot=types.IndexOf(a.unitPrefabs[0]);if(slot>=0)arr[slot]+=a.unitPrefabs.Count;
            }
            // Port replenishment uses capacity - ready - unavailable. The native list
            // sees airborne/recovering planes; also reserve those already being serviced.
            for(int k=0;k<types.Count;k++){var e=r.GetEntry(types[k]);if(e!=null)arr[k]+=e.launchingCount+e.rearmingCount;}
            __result=arr;return false;
        }
        static bool Arrived(CampaignManager __instance,GameObjectAnimator __0,ref bool __result){
            if(!loaded||__0==null||__0.mobileMapObject==null)return true;
            var m=__0.mobileMapObject;
            if(m.type!=1||m.currentFaction!=0)return true;
            var t=NativeCampaignFlights.AdoptOrFind(__instance,m);if(t==null)return true;
            if(t.Phase==AirTaskPhase.Recovering){__result=true;return false;}
            if(!NativeCampaignFlights.CanBeginRecovery(__instance,t)){__result=false;return false;}
            if(CampaignInterface.instance!=null&&m.escortingThisGOA!=null){
                var hours=__instance.campaignData.airOpHours;
                int hour=CampaignInterface.instance.dateTime.Hour;
                bool dayOps=hours!=null&&hour>=0&&hour<hours.Count&&hours[hour];
                if(dayOps)return true;
                string hull;int slot;
                if(WotsExtendedTrainer.CarrierWeather.Enabled&&AirPlatformId.TryParseShip(t.homePlatformId,out hull,out slot)&&Utilities.IsCarrier(hull)){
                    // Native landing rechecks flight hours and would destroy the escort at night.
                    m.currentCampaignAction=0;
                    m.endurance=__instance.GetMobileEndurance(m);
                    if(m.ammunitionRemaining!=null)m.ammunitionRemaining.Clear();
                    if(AutoPlayerManager.instance!=null)AutoPlayerManager.instance.MoveGoaToEscorted(__0);
                    __result=true;return false;
                }
            }
            __0.Stop();m.isMoving=false;__0.isMoving=false;
            new CampaignAirQueue(AirOpsCampaignBridge.Ledger,new CampaignAirWorld(__instance)).ConfirmNativeLanding(t);__result=true;return false;
        }
    }
}
