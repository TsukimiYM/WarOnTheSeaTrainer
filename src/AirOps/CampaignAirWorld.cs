using System;
using UnityEngine;
using WorldMapStrategyKit;
namespace WotsAirOps
{
    public sealed partial class CampaignAirWorld : ICampaignAirWorld, ICampaignPresetSource, ICampaignDisplaySource, ICampaignOpsTimingSource, ICampaignOperationsSource
    {
        readonly CampaignManager manager;
        readonly ICampaignOperationsSource operationsReader;
        // Integration point for the future game configuration reader. Capture it per
        // world; the default source is optional and no file format is presumed here.
        public static ICampaignOperationsSource OperationsReader {get;set;}
        public CampaignAirWorld(CampaignManager m):this(m,OperationsReader){}
        public CampaignAirWorld(CampaignManager m,ICampaignOperationsSource reader){manager=m;operationsReader=reader;}
        public bool TryReadDuration(CampaignOperation op,string id,string plane,int count,System.Collections.Generic.IList<int> loadout,out float seconds){
            if(operationsReader!=null && operationsReader.TryReadDuration(op,id,plane,count,loadout,out seconds))return true;
            seconds=SteamAirTimings.Seconds(op,count,WotsExtendedTrainer.LegacyTools.FastLaunch,loadout!=null&&loadout.Count>0);return true;
        }
        public bool TryReadCapacity(CampaignResource resource,string id,out int slots){
            slots=0;return operationsReader!=null&&operationsReader.TryReadCapacity(resource,id,out slots);
        }
        public AircraftSpec Aircraft(string id) {return AirOpsCampaignBridge.BuildAircraftSpec(id);}
        public string AircraftDisplayName(string plane) {
            if(string.IsNullOrEmpty(plane))return "";
            var em=EngagementManager.instance;UnitData data;
            if(em!=null&&em.unitDataDictionary!=null&&em.unitDataDictionary.TryGetValue(plane,out data)&&data!=null&&!string.IsNullOrEmpty(data.unitName))
                return data.unitName;
            return plane;
        }
        public PlatformSpec Platform(string id) {return AirOpsCampaignBridge.BuildPlatformSpec(manager,id);}
        public AirOpsContext Conditions(string id) {
            var c=AirOpsCampaignBridge.BuildCampaignContext(manager,id);string loc;
            if(AirPlatformId.TryParseAirfield(id,out loc) && manager.landMapLocations!=null)
                foreach(var l in manager.landMapLocations) if(l!=null&&l.locationID==loc&&l.currentFaction==0){c.airfieldBombarded=l.integrity<=0;break;}
            return c;
        }
        public int Presets(string plane) {
            UnitListData data;var em=EngagementManager.instance;
            return !string.IsNullOrEmpty(plane)&&em!=null&&em.unitAirDictionary!=null&&em.unitAirDictionary.TryGetValue(plane,out data)&&data!=null&&
                data.payloadDisplayNames!=null?data.payloadDisplayNames.Count:0;
        }
        public bool ReadPreset(string plane,int index,out string label,out System.Collections.Generic.List<int> slots) {
            label="";slots=new System.Collections.Generic.List<int>();if(index<0||index>=Presets(plane))return false;
            var db=EngagementManager.instance.unitAirDictionary[plane];label=db.payloadDisplayNames[index]??"";
            // Matches PlayerDoneNewAirStrike: the last dropdown option always
            // means no additional payload, independent of fixed aircraft equipment.
            if(index==db.payloadDisplayNames.Count-1)return true;
            if(db.payloadIndexes==null||index>=db.payloadIndexes.Count)return false;
            string raw=db.payloadIndexes[index];if(string.IsNullOrEmpty(raw))return true;
            foreach(string token in raw.Split('|')) {int n;if(!int.TryParse(token.Trim(),out n))return false;slots.Add(n);}
            return true;
        }
        public bool Position(string id,out CampaignPoint p) {
            p=new CampaignPoint();string key;int n;
            if(AirPlatformId.TryParseShip(id,out key,out n)&&manager.playerMobile!=null) {
                foreach(var o in manager.playerMobile) {
                    if(o==null) continue;var m=o.mobileMapObject;
                    if(m==null||m.currentFaction!=0||m.type!=0||m.unitPrefabs==null||m.unitInstances==null)continue;
                    for(int i=0;i<m.unitPrefabs.Count&&i<m.unitInstances.Count;i++)
                        if(m.unitPrefabs[i]==key&&m.unitInstances[i]==n){var pos=o.currentMap2DLocation;p=new CampaignPoint(pos.x,pos.y);return true;}
                }
            } else if(AirPlatformId.TryParseAirfield(id,out key)&&manager.landMapLocations!=null) {
                foreach(var l in manager.landMapLocations)
                    if(l!=null&&l.locationID==key&&l.currentFaction==0&&l.airfieldLevel>0){p=new CampaignPoint(l.locationPosition.x,l.locationPosition.y);return true;}
            }
            return false;
        }
        static Vector2 Vec(CampaignPoint p){return new Vector2(p.x,p.y);}
        public bool Near(CampaignPoint a,CampaignPoint b) {
            return manager.GetDistanceInMetresBetweenMapObjects(Vec(a),Vec(b))<=Math.Max(0,manager.campaignData.interactionDistanceMetres);
        }
        public float JourneySeconds(CampaignPoint a,CampaignPoint b) {
            // Campaign-map travel duration only, not native aircraft manoeuvres.
            float d=manager.GetDistanceInMetresBetweenMapObjects(Vec(a),Vec(b));
            return Math.Max(60,Math.Min(86400,d/75f));
        }
        public float PreparationSeconds(int count,bool preset) {return preset?160f:0f;}
        public float RearmSeconds(int count,bool preset) {return 210f;}
        public void Project(string id){AirOpsCampaignBridge.SyncRosterToNative(manager,id);}
        public static string StartingPlatform(CampaignInterface ui) {
            if(ui==null || ui.currentMapObject==null)return "";
            var o=ui.currentMapObject;AirPlatformRoster r;
            if(o.type==3) {
                if(ui.dataPanelText==null || !ui.dataPanelText.gameObject.activeInHierarchy)return "";
                var l=o.GetComponent<MapLocation>();if(l==null||l.currentFaction!=0||l.airfieldLevel<1)return "";
                string id=AirPlatformId.ForAirfield(l.locationID);
                return AirOpsCampaignBridge.Ledger.TryGetPlatform(id,out r)&&r.isOperational?id:"";
            }
            var m=o.mobileMapObject;
            if(ui.mobileMapText==null||!ui.mobileMapText.gameObject.activeInHierarchy||o.type!=0||m==null||m.currentFaction!=0||
               m.unitInstances==null||m.unitPrefabs==null||ui.mobileMapSeaToolbars==null||ui.mobileMapSeaToolbars.Length==0||ui.mobileMapSeaToolbars[0]==null||ui.IsCreatingNewMobileGroup())return "";
            string first="";
            for(int i=0;i<m.unitPrefabs.Count&&i<m.unitInstances.Count;i++) {
                string id=AirPlatformId.ForShip(m.unitPrefabs[i],m.unitInstances[i]);
                if(!AirOpsCampaignBridge.Ledger.TryGetPlatform(id,out r)||!r.isOperational)continue;
                if(first.Length==0)first=id;
                if(ui.shipRosters!=null&&i<ui.shipRosters.Count&&ui.shipRosters[i]!=null&&
                   ui.shipRosters[i].highlightToggle!=null&&ui.shipRosters[i].highlightToggle.isOn)return id;
            }
            return first;
        }
    }
}
