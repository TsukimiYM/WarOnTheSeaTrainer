using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Runtime.Serialization.Json;
using WotsAirOps;
namespace WorldMapStrategyKit {public class Stub{}}
namespace UnityEngine {
public static class Debug {public static void LogWarning(string s){Console.WriteLine("WARNING "+s);}}
public static class JsonUtility {
public static string ToJson<T>(T x){var s=new DataContractJsonSerializer(typeof(T));using(var m=new MemoryStream()){s.WriteObject(m,x);return System.Text.Encoding.UTF8.GetString(m.ToArray());}}
public static T FromJson<T>(string x){var s=new DataContractJsonSerializer(typeof(T));using(var m=new MemoryStream(System.Text.Encoding.UTF8.GetBytes(x)))return (T)s.ReadObject(m);}
public static void FromJsonOverwrite(string x,object target){throw new NotSupportedException("not used by harness");}
}}
public enum CellType{Aircraft}
public enum UnitSubType{None,Aircraft_Carrier,Light_Carrier}
public class UnitData{static int seq;int id=++seq;public int GetInstanceID(){return id;}public int nAir=1; public string unitName;public UnitSubType unitSubtype;public List<string> aircraftOnBoard=new List<string>();public List<int> aircraftTotal=new List<int>();}
public class EngagementManager{public static EngagementManager instance=new EngagementManager();public Dictionary<string,UnitData> unitDataDictionary=new Dictionary<string,UnitData>();}
public static class Utilities{public static bool GetSubsystemAvailable(string k,string s,CellType t){return true;} public static bool IsCarrier(string k){return true;}}
public class MobileMapObject{public int type,currentFaction; public List<string> unitPrefabs=new List<string>(),unitDisplayNames=new List<string>(),cellVariables=new List<string>(),currentAircraft=new List<string>(),aircraftCooldown=new List<string>(),createdBy=new List<string>();public List<int> unitInstances=new List<int>();public List<string> effectiveTypes;public List<int> effectiveCapacity;}
public class GameObjectAnimator{public MobileMapObject mobileMapObject;}
public class MapLocation{public int currentFaction,airfieldLevel; public string locationID,locationName;public List<string> types=new List<string>(); public List<int> raw=new List<int>(),aircraft0Numbers,inTheAir=new List<int>(),destroyedAir=new List<int>(); public GameObjectAnimator gameObjectAnimator;}
public class CampaignData{public List<string> playerMobileObjectSaveData=new List<string>(); public List<bool> airOpHours=Enumerable.Repeat(true,24).ToList();}
public class CampaignInterface{public static CampaignInterface instance=new CampaignInterface();public DateTime dateTime;}
public class CampaignManager{
public CampaignData campaignData=new CampaignData();public List<GameObjectAnimator> playerMobile=new List<GameObjectAnimator>();public List<MapLocation> landMapLocations=new List<MapLocation>(); public List<string> GetAirTypesAtLocation(MapLocation l){return l.types;}public List<int> GetAirNumbersAtLocation(MapLocation l){return l.aircraft0Numbers??l.raw;}
public List<int> GetIntListFromString(string s){return s.Split('|').Where(x=>x.Length>0).Select(int.Parse).ToList();}
public string SetIntListToString(List<int> l){return String.Join("|",l.Select(x=>x.ToString()).ToArray());}
}
namespace WotsExtendedTrainer {
public static class CarrierTools{public static List<string> SlotTypes(UnitData h,MobileMapObject m,int i){return m.effectiveTypes??h.aircraftOnBoard;}public static List<int> SlotCapacity(UnitData h,MobileMapObject m,int i){return m.effectiveCapacity??h.aircraftTotal;}}
public static class LegacyTools{public static bool FastLaunch=false;} public static class CarrierWeather{public static bool Enabled=false;}
}
namespace WotsAirOps {
public sealed partial class CampaignAirWorld{CampaignManager manager;public CampaignAirWorld(CampaignManager c){manager=c;}}
public static partial class NativeCampaignFlights{
public static bool MergeLaunch(CampaignAirTask w,CampaignAirTask e,CampaignPoint p){throw new NotSupportedException();}
public static bool RecoverOne(CampaignAirTask f,string serviceId){throw new NotSupportedException();}
public static AirOpsDecision Spawn(CampaignManager m,CampaignAirTask t,CampaignPoint p){throw new NotSupportedException();}
public static bool ChangeHome(CampaignManager m,CampaignAirTask t,string id){throw new NotSupportedException();}
public static void Observe(CampaignManager m){}
}
}
