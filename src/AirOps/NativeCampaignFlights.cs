using System;
using System.Collections.Generic;
using UnityEngine;
using WorldMapStrategyKit;
namespace WotsAirOps {
public static partial class AirOpsCampaignBridge {
    static partial void ResetNativeLinks(){NativeCampaignFlights.Reset();}
    static partial void RestoreNativeLinks(CampaignManager cm){NativeCampaignFlights.Restore(cm);}
    static partial void IncludeUnmanaged(MobileMapObject m,ref bool include){include=NativeCampaignFlights.TaskFor(m)==null;}
}
public sealed partial class CampaignAirWorld : ICampaignNativeWorld, ICampaignSingleDeck {
    public bool MergeLaunch(CampaignAirTask wave,CampaignAirTask existing,CampaignPoint at){return NativeCampaignFlights.MergeLaunch(wave,existing,at);}
    public bool RecoverOne(CampaignAirTask t,string serviceId){return NativeCampaignFlights.RecoverOne(t,serviceId);}
    public AirOpsDecision Permit(CampaignAirTask t){return NativeCampaignFlights.Permit(manager,t);}
    public float PrepareTime(CampaignAirTask t){return NativeCampaignFlights.Preparation(t);}
    public AirOpsDecision Spawn(CampaignAirTask t,CampaignPoint p){return NativeCampaignFlights.Spawn(manager,t,p);}
    public bool Home(CampaignAirTask t,string id){return NativeCampaignFlights.ChangeHome(manager,t,id);}
    public void Observe(CampaignAirQueue q){NativeCampaignFlights.Observe(manager);}
}
// Strategy-map object identity; no overlay sprites or simulated arrival.
public static partial class NativeCampaignFlights {
    [Serializable] sealed class Tag {public string wotsAirOpsFlightId="";}
    static readonly Dictionary<MobileMapObject,CampaignAirTask> links=new Dictionary<MobileMapObject,CampaignAirTask>();
    static readonly Dictionary<string,MobileMapObject> groups=new Dictionary<string,MobileMapObject>(StringComparer.Ordinal);
    public static CampaignAirTask TaskFor(MobileMapObject m){CampaignAirTask t;return m!=null&&links.TryGetValue(m,out t)?t:null;}
    static void Bind(MobileMapObject m,CampaignAirTask t){links.Add(m,t);groups.Add(t.taskId,m);t.nativeBound=true;}
    public static void Reset(){links.Clear();groups.Clear();}
    public static string TagRow(string json,GameObjectAnimator go){
        var t=go==null?null:TaskFor(go.mobileMapObject);
        if(t==null||!(CampaignAirQueue.Flying(t)||t.Phase==AirTaskPhase.Recovering)||string.IsNullOrEmpty(json))return json;
        string tag=JsonUtility.ToJson(new Tag{wotsAirOpsFlightId=t.taskId});
        int last=json.LastIndexOf('}');int first=json.IndexOf('{');if(first<0||last<=first)return json;
        return json.Substring(0,last)+(json.Substring(first+1,last-first-1).Trim().Length>0?",":"")+tag.Substring(1)+json.Substring(last+1);
    }
    public static void Restore(CampaignManager cm){
        if(cm==null||cm.campaignData==null||cm.campaignData.playerMobileObjectSaveData==null||cm.playerMobile==null)return;
        var rows=cm.campaignData.playerMobileObjectSaveData;if(rows.Count!=cm.playerMobile.Count)return;
        var tasks=new Dictionary<string,CampaignAirTask>(StringComparer.Ordinal);
        foreach(var t in AirOpsCampaignBridge.Ledger.ActiveTasks)if(CampaignAirQueue.Ours(t)&&t.nativeBound&&(CampaignAirQueue.Flying(t)||t.Phase==AirTaskPhase.Recovering))tasks[t.taskId]=t;
        if(tasks.Count==0)return;
        var found=new Dictionary<string,MobileMapObject>(StringComparer.Ordinal);
        for(int i=0;i<rows.Count;i++){
            if(string.IsNullOrEmpty(rows[i])||rows[i].IndexOf("\"wotsAirOpsFlightId\"",StringComparison.Ordinal)<0||cm.playerMobile[i]==null)continue;
            Tag tag;try{tag=JsonUtility.FromJson<Tag>(rows[i]);}catch(Exception){continue;}string id=tag==null?null:tag.wotsAirOpsFlightId;CampaignAirTask t;
            if(string.IsNullOrEmpty(id)||!tasks.TryGetValue(id,out t))continue;
            var m=cm.playerMobile[i].mobileMapObject;
            if(found.ContainsKey(id)){found[id]=null;continue;}
            found[id]=m!=null&&m.currentFaction==0&&m.type==1&&m.unitPrefabs!=null&&m.unitPrefabs.Count>0&&m.unitPrefabs[0]==t.aircraftPrefab?m:null;
        }
        foreach(var x in found)if(x.Value!=null)Bind(x.Value,tasks[x.Key]);
    }
    static GameObjectAnimator Platform(CampaignManager cm,string id,out List<string> token,out string label){
        token=new List<string>();label="";string key;int slot;
        if(AirPlatformId.TryParseAirfield(id,out key)&&cm.landMapLocations!=null){
            foreach(var l in cm.landMapLocations)if(l!=null&&l.currentFaction==0&&l.airfieldLevel>0&&l.locationID==key){token.Add(key);label=l.locationName;return l.gameObjectAnimator;}
        }else if(AirPlatformId.TryParseShip(id,out key,out slot)&&cm.playerMobile!=null){
            foreach(var o in cm.playerMobile){var m=o==null?null:o.mobileMapObject;
                if(m==null||m.currentFaction!=0||m.type!=0||m.unitPrefabs==null||m.unitInstances==null)continue;
                for(int i=0;i<m.unitPrefabs.Count&&i<m.unitInstances.Count;i++)if(m.unitPrefabs[i]==key&&m.unitInstances[i]==slot){
                    token.Add(key);token.Add(slot.ToString(System.Globalization.CultureInfo.InvariantCulture));label=m.unitDisplayNames!=null&&i<m.unitDisplayNames.Count?m.unitDisplayNames[i]:key;return o;}
            }
        }
        return null;
    }
    public static AirOpsDecision Permit(CampaignManager cm,CampaignAirTask t){
        var ui=CampaignInterface.instance;if(cm==null||ui==null||cm.campaignData==null||cm.campaignData.airOpHours==null||cm.campaignData.airOpHours.Count<=ui.dateTime.Hour)return AirOpsDecision.Deny("NATIVE_GATE");
        // Early silent check of the host flag avoids raising its error dialog every tick.
        
        List<string> token;string label;var o=Platform(cm,t.homePlatformId,out token,out label);
        if(o==null)return AirOpsDecision.Deny("NATIVE_GATE");
        string hull;int slot;bool exempt=WotsExtendedTrainer.CarrierWeather.Enabled&&AirPlatformId.TryParseShip(t.homePlatformId,out hull,out slot)&&Utilities.IsCarrier(hull);
        if(!exempt&&!cm.campaignData.airOpHours[ui.dateTime.Hour])return AirOpsDecision.Deny("AIR_HOURS");
        return AirOpsDecision.Ok();
    }
    public static float Preparation(CampaignAirTask t){return SteamAirTimings.Seconds(CampaignOperation.Preparation,t.count,WotsExtendedTrainer.LegacyTools.FastLaunch,t.payloadIndexes!=null&&t.payloadIndexes.Count>0);}
}}
