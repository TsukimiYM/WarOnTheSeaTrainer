using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;
using WorldMapStrategyKit;
using WotsTrainer109A;

namespace WotsAirOps {
    // Runtime equivalents of the RC5 integration sites. No setup DLL is written.
    internal static class ExtendedAirHooks {
        static readonly Type Bridge = typeof(AirOpsCampaignBridge), Flights = typeof(NativeCampaignFlights);
        static MethodInfo Get(Type t,string n){return AccessTools.Method(t,n)??throw new MissingMethodException(t.Name,n);}
        static HarmonyMethod H(string n){return n==null?null:new HarmonyMethod(typeof(ExtendedAirHooks),n);}
        static void Hook(Harmony h,Type t,string name,string pre,string post,string transform,params Type[] args){
            var target=AccessTools.Method(t,name,args);if(target==null)throw new MissingMethodException(t.Name,name);
            h.Patch(target,H(pre),H(post),H(transform));
        }
        internal static void Install(Harmony h) {
            if(typeof(CampaignManager).Assembly.GetType("WotsAirOps.AirOpsCampaignBridge",false)!=null)
                throw new InvalidOperationException("Air Operations already exists inside this game assembly; refusing duplicate hooks.");
            var p=typeof(CampaignManager);var ui=typeof(CampaignInterface);
            Hook(h,typeof(Utilities),"ReloadMain","Reset",null,null);
            Hook(h,ui,"QuitCampaign","Reset",null,null);
            Hook(h,typeof(CampaignData),"InitialiseCampaignData",null,null,"LoadJson",typeof(string));
            Hook(h,typeof(Utilities),"LoadUnitData",null,null,"UnitJson",typeof(string),typeof(UnitType),typeof(bool));
            Hook(h,typeof(Unit),"InitialiseUnit",null,null,"UnitJson",typeof(UnitType));
            var factory=AccessTools.Method(p,"SetupCampaign",new[]{typeof(string)});
            var step=AccessTools.EnumeratorMoveNext(factory);
            if(step==null)throw new MissingMethodException("SetupCampaign.MoveNext");
            h.Patch(step,transpiler:H("Setup"));
            Hook(h,p,"GetCampaignDataString",null,"Save",null);
            Hook(h,p,"GetGOADataForMobileMapObject",null,"Tag",null,typeof(GameObjectAnimator),typeof(List<GameObjectAnimator>));
            Hook(h,ui,"CheckCampaignInput","Input",null,null);
            Hook(h,ui,"DestroyMapMobileObject","Remove",null,null,typeof(GameObjectAnimator));
            Hook(h,p,"CheckAirWeatherReturn",null,null,"Weather",typeof(MobileMapObject));
            Hook(h,p,"AirAttemptLand",null,null,"Land",typeof(GameObjectAnimator));
            Hook(h,typeof(ResupplyShips),"ResetAircraft","BeforePortRefill","AfterPortRefill","Port",typeof(MobileMapObject));
            Hook(h,typeof(ResupplyShips),"GetShipAircraftCost",null,null,"Port",typeof(int),typeof(MobileMapObject));
            Hook(h,typeof(ResupplyShips),"NumberOfMissingAircraftOnShip",null,null,"Port",typeof(MobileMapObject),typeof(int));
            Hook(h,typeof(ResupplyShips),"GetShipAircraftRemainPercent",null,null,"Port",typeof(int),typeof(MobileMapObject));
        }
        static void Reset(){AirOpsCampaignBridge.Reset();}
        static void Save(CampaignManager __instance,ref string __result){
            __result=AirOpsCampaignBridge.AugmentSaveLine(__result,__instance);
        }
        static bool Input(CampaignInterface __instance){return !CampaignAirOpsEntry.Frame(__instance);}
        static void Tag(GameObjectAnimator __0,ref string __result){__result=NativeCampaignFlights.TagRow(__result,__0);}
        static void Remove(GameObjectAnimator __0){NativeCampaignFlights.Removing(__0);}
        // A transferred aircraft can exceed one native type slot while fitting the overall
        // hangar. Replenishment may add missing stock, never discard that existing aircraft.
        static void BeforePortRefill(MobileMapObject __0,out List<string> __state){
            __state=AirOpsCampaignBridge.IsInitialized&&FleetTools.IsPlayerSea(__0)&&__0.currentAircraft!=null?
                new List<string>(__0.currentAircraft):null;
        }
        static void AfterPortRefill(MobileMapObject __0,List<string> __state){
            if(__state==null||__0.currentAircraft==null)return;var cm=CampaignManager.instance;
            for(int i=0;i<Math.Min(__state.Count,__0.currentAircraft.Count);i++){
                if(string.IsNullOrEmpty(__state[i])||string.IsNullOrEmpty(__0.currentAircraft[i])||__state[i]==__0.currentAircraft[i])continue;
                var old=cm.GetIntListFromString(__state[i]);var next=cm.GetIntListFromString(__0.currentAircraft[i]);bool changed=false;
                for(int j=0;j<Math.Min(old.Count,next.Count);j++)if(next[j]<old[j]){next[j]=old[j];changed=true;}
                if(changed)__0.currentAircraft[i]=cm.SetIntListToString(next);
            }
        }
        static IEnumerable<CodeInstruction> Port(IEnumerable<CodeInstruction> instructions){
            var native=Get(typeof(CampaignManager),"GetShipAircraftAlreadyInAir");int count=0;
            foreach(var i in instructions){
                if(i.Calls(native)){count++;i.opcode=OpCodes.Call;i.operand=Get(typeof(ExtendedAirAdapter),"PortUnavailable");}
                yield return i;
            }
            Need(count==1,"port stock read");
        }
        static void Need(bool ok,string name){if(!ok)throw new InvalidOperationException("AirOps host layout: "+name);}
        static MethodInfo Json {get{return AccessTools.Method(typeof(JsonUtility),"FromJsonOverwrite",new[]{typeof(string),typeof(object)});}}
        static bool F(CodeInstruction c,Type t,string name){var f=c.operand as FieldInfo;return f!=null&&f.DeclaringType==t&&f.Name==name;}
        static IEnumerable<CodeInstruction> LoadJson(IEnumerable<CodeInstruction> instructions){
            var code=new List<CodeInstruction>(instructions);int count=0,changed=0;
            for(int i=0;i<code.Count;i++)if(code[i].Calls(Json)){
                if(++count==2&&i>=4&&code[i-1].opcode==OpCodes.Ldarg_0&&code[i-2].opcode==OpCodes.Ldelem_Ref
                    &&code[i-4].Calls(AccessTools.Method(typeof(System.IO.File),"ReadAllLines",new[]{typeof(string)}))){
                    code[i].operand=Get(Bridge,"OverwriteCampaignSaveLine");changed++;
                }
            }
            Need(count==2&&changed==1,"save JSON");return code;
        }
        static IEnumerable<CodeInstruction> UnitJson(IEnumerable<CodeInstruction> instructions,MethodBase original){
            var code=new List<CodeInstruction>(instructions);int changed=0;
            for(int i=1;i<code.Count;i++)if(code[i].Calls(Json)&&
                (original.DeclaringType==typeof(Utilities)?code[i-1].opcode==OpCodes.Ldloc_0:
                code[i-1].opcode==OpCodes.Ldfld&&F(code[i-1],typeof(Unit),"unitData"))){
                code[i].operand=Get(Bridge,"OverwriteUnitData");changed++;
            }
            Need(changed==2,original.Name+" optional unit metadata");return code;
        }
        static IEnumerable<CodeInstruction> Setup(IEnumerable<CodeInstruction> instructions,MethodBase original){
            var state=original.DeclaringType;var manager=AccessTools.Field(state,"<>4__this");var path=AccessTools.Field(state,"filepath");
            Need(manager!=null&&manager.FieldType==typeof(CampaignManager)&&path!=null&&path.FieldType==typeof(string),"coroutine context");
            int starts=0,ends=0;
            foreach(var i in instructions){
                yield return i;
                if(i.opcode==OpCodes.Stfld&&F(i,typeof(CampaignData),"commandPointSpent")){
                    starts++;yield return new CodeInstruction(OpCodes.Call,Get(Bridge,"Reset"));
                }
                if(i.Calls(AccessTools.Method(typeof(CampaignManager),"CheckMapLandLoctionsAircraft",new[]{typeof(bool)}))){
                    ends++;yield return new CodeInstruction(OpCodes.Ldarg_0);yield return new CodeInstruction(OpCodes.Ldfld,manager);
                    yield return new CodeInstruction(OpCodes.Ldarg_0);yield return new CodeInstruction(OpCodes.Ldfld,path);
                    yield return new CodeInstruction(OpCodes.Call,Get(typeof(ExtendedAirHooks),"Initialize"));
                }
            }
            Need(starts==1&&ends==1,"setup anchors");
        }
        static void Initialize(CampaignManager cm,string path){
            AirOpsCampaignBridge.OnCampaignInitialized(cm,!string.IsNullOrEmpty(path));
            var prefabs=new HashSet<string>(StringComparer.Ordinal);
            foreach(var r in AirOpsCampaignBridge.Ledger.GetAllPlatforms())foreach(var e in r.entries)prefabs.Add(e.aircraftPrefab);
            AircraftRegistry.Supply(new List<string>(prefabs));
        }
        static IEnumerable<CodeInstruction> Weather(IEnumerable<CodeInstruction> instructions){
            var code=new List<CodeInstruction>(instructions);int n=0;
            for(int i=0;i<code.Count;i++){
                if(i>=1&&i+1<code.Count&&code[i].opcode==OpCodes.Ldnull&&F(code[i-1],typeof(MobileMapObject),"escortingGOAIndex")&&
                    code[i+1].opcode==OpCodes.Stfld&&F(code[i+1],typeof(MobileMapObject),"escortingThisGOA")){
                    n++;yield return new CodeInstruction(OpCodes.Dup);yield return code[i];yield return code[++i];
                    yield return new CodeInstruction(OpCodes.Ldarg_1);yield return new CodeInstruction(OpCodes.Call,Get(Flights,"SplitReceipt"));
                }else yield return code[i];
            }
            Need(n==1,"native weather receipt");
        }
        static IEnumerable<CodeInstruction> Land(IEnumerable<CodeInstruction> instructions){
            var field=AccessTools.Method(typeof(CampaignManager),"SetAircraftReturnedToLocation",new[]{typeof(MobileMapObject),typeof(int),typeof(bool)});
            var ship=AccessTools.Method(typeof(CampaignManager),"SetAircraftReturnedToShip",new[]{typeof(MobileMapObject),typeof(MobileMapObject)});
            int a=0,b=0;
            foreach(var i in instructions){
                if(i.Calls(field)){a++;i.opcode=OpCodes.Call;i.operand=Get(Flights,"ReturnField");}
                else if(i.Calls(ship)){b++;i.opcode=OpCodes.Call;i.operand=Get(Flights,"ReturnShip");}
                yield return i;
            }
            Need(a==1&&b==1,"native arrival receipts");
        }
    }
}
