// Isolated adapter contract tests. Fake game/Harmony/serialization plus fake queue;
// runs the actual production SteamAutoResume.cs without a Unity player.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Web.Script.Serialization;

namespace HarmonyLib {
  public class Harmony { public int Patches; public void Patch(MethodInfo m,HarmonyMethod prefix) { Patches++; } }
  public class HarmonyMethod { public HarmonyMethod(Type t,string n) {} }
  public static class AccessTools { public static MethodInfo Method(Type t,string n,Type[] a) { return t.GetMethod(n,a); } }
}
namespace UnityEngine {
  public class Object { public static void Destroy(Object o) {} }
  public class GameObject : Object { public GameObject(string name) {} public T AddComponent<T>() where T:new() { return new T(); } }
  public struct Vector2 { public float x,y; public Vector2(float x,float y){this.x=x;this.y=y;} }
  public static class Debug { public static int Warnings; public static void LogWarning(string s){Warnings++;} }
  public static class JsonUtility {
    static JavaScriptSerializer json=new JavaScriptSerializer();
    public static string ToJson(object x) {return json.Serialize(x);}
    public static T FromJson<T>(string s) {return (T)Read(typeof(T),json.DeserializeObject(s));}
    public static void FromJsonOverwrite(string s,object o) {Fill(o,(IDictionary<string,object>)json.DeserializeObject(s));}
    static void Fill(object o,IDictionary<string,object> map) {
       foreach(var f in o.GetType().GetFields(BindingFlags.Public|BindingFlags.Instance)) {
         object v;if(map.TryGetValue(f.Name,out v))f.SetValue(o,Read(f.FieldType,v));
       }
    }
    static object Read(Type t,object v) {
       if(v==null)return null;
       if(t==typeof(string)||t.IsPrimitive)return Convert.ChangeType(v,t);
       if(t.IsGenericType && t.GetGenericTypeDefinition()==typeof(List<>)) {
          var l=(IList)Activator.CreateInstance(t);foreach(var x in (IEnumerable)v)l.Add(Read(t.GetGenericArguments()[0],x));return l;
       }
       var o=Activator.CreateInstance(t,true);Fill(o,(IDictionary<string,object>)v);return o;
    }
  }
}
namespace WorldMapStrategyKit { }
public class MobileMapObject {
 public bool autoMove;
 public int currentFaction,currentCampaignAction;
 public List<string> createdBy=new List<string>(),unitPrefabs=new List<string>();
 public List<int> payload=new List<int>();
 public List<UnityEngine.Vector2> autoPath=new List<UnityEngine.Vector2>(),mapWaypoints=new List<UnityEngine.Vector2>();
 public object gameObjectAnimator=new object();
}
public class CampaignManager {
 public static CampaignManager instance=new CampaignManager();
 public CampaignData campaignData=new CampaignData();
}
public class CampaignData {public bool[] airOpHours=new bool[24];public List<string> playerAirScoutData=new List<string>();}
public class CampaignInterface {
 public static CampaignInterface instance=new CampaignInterface();
 public DateTime dateTime=new DateTime(1940,1,1,12,0,0);
 public int Continuations;
 public bool FailMove;
 public void CalculateAutoWaypoints(object go,int n) {}
 public void MoveMobileToDestination(object go,UnityEngine.Vector2 v,bool a,bool b) {
    if(FailMove)throw new InvalidOperationException("Mocked callback failure");
    Continuations++;
 }
}
public class AutoPlayerManager { public void LaunchAutoScouts(){} public void LaunchAutoScout(string row){} }
namespace WotsExtendedTrainer { public static class CarrierWeather { public static bool Enabled; } }
public static class Utilities {
 public static bool IsCarrier(string hull){
   if(hull!="carrier"&&hull!="cruiser")throw new KeyNotFoundException(hull);
   return hull=="carrier";
 }
}
namespace WotsAirOps {
 public static class AirPlatformId {
   public static string ForAirfield(string x){return "field:"+x;}
   public static string ForShip(string x,int n){return "ship:"+x+":"+n;}
   public static bool TryParseShip(string id,out string hull,out int slot){
      hull="";slot=-1;var parts=id.Split(':');
      if(parts.Length!=3||parts[0]!="ship"||!int.TryParse(parts[2],out slot))return false;
      hull=parts[1];return true;
   }
   public static bool IsAirfield(string x){return x.StartsWith("field:");}
 }
 public static class AirOpsCampaignBridge {
   public static bool IsInitialized=true;public static int SessionEpoch;
   public static Ledger Ledger=new Ledger();
 }
 public class Ledger {
   public List<CampaignAirTask> ActiveTasks=new List<CampaignAirTask>();
   public AirPlatformRoster R=new AirPlatformRoster();
   public bool TryGetPlatform(string id,out AirPlatformRoster r){r=R;return id=="field:base"||id=="ship:carrier:1"||id=="ship:cruiser:2";}
 }
 public class AirPlatformRoster {
   public bool isOperational=true;
   public Entry E=new Entry();
   public Entry GetEntry(string key){return key=="plane"?E:null;}
 }
 public class Entry {public int readyCount=5;}
 public class CampaignAirTask {
   public string taskId,waveId,homePlatformId;
   public int count=1;
   public bool armed,before=true;
 }
 public class CampaignAirWorld {public CampaignAirWorld(CampaignManager cm){}}
 public class Decision {public bool allowed;}
 public class CampaignAirQueue {
   static int serial;
   public static int DispatchCount;
   readonly Ledger l;
   public CampaignAirQueue(Ledger l,CampaignAirWorld world){this.l=l;}
   public static bool BeforeTakeoff(CampaignAirTask t){return t.before;}
   public Decision Dispatch(string home,string destination,string model,int count,string label,List<int> payload,out string wave){
      wave="wave-"+(++serial);
      if(l.R.E.readyCount<count)return new Decision{allowed=false};
      ++DispatchCount;l.R.E.readyCount-=count;l.ActiveTasks.Add(new CampaignAirTask{taskId=wave,waveId=wave,homePlatformId=home,count=count});
      return new Decision{allowed=true};
   }
   public void SetLaunch(string id,bool b){foreach(var t in l.ActiveTasks)if(t.taskId==id)t.armed=b;}
 }
}
public static class AutoResumeTests {
 static int pass;
 static void Check(bool ok,string s){if(!ok)throw new Exception("FAIL: "+s);pass++;Console.WriteLine("PASS "+s);}
 static CampaignManager cm {get{return CampaignManager.instance;}}
 static WotsAirOps.Ledger ledger {get{return WotsAirOps.AirOpsCampaignBridge.Ledger;}}
 static List<string> rows {get{return cm.campaignData.playerAirScoutData;}}
 static CampaignInterface ui {get{return CampaignInterface.instance;}}
 static void Step(){ui.dateTime=ui.dateTime.AddSeconds(1);WotsAirOps.SteamAutoResume.Tick(cm);}
 static MobileMapObject Native(){
    var m=new MobileMapObject{autoMove=true,createdBy=new List<string>{"base"},unitPrefabs=new List<string>{"plane"},payload=new List<int>{7},autoPath=new List<UnityEngine.Vector2>{new UnityEngine.Vector2(2,3)}};return m;
 }
 static WotsAirOps.CampaignAirTask Flight(){return new WotsAirOps.CampaignAirTask{homePlatformId="field:base"};}
 static void NightResume(){
   WotsAirOps.AirOpsCampaignBridge.Ledger=new WotsAirOps.Ledger();
   ui.dateTime=ui.dateTime.Date.AddHours(23);
   string carrier=WotsAirOps.AirPlatformId.ForShip("carrier",1);
   string cruiser=WotsAirOps.AirPlatformId.ForShip("cruiser",2);
   foreach(string home in new[]{"field:base",carrier,cruiser})
      WotsAirOps.SteamAutoResume.Recovered(new WotsAirOps.CampaignAirTask{homePlatformId=home},Native(),"");
   Step();
   Check(rows.Count==3&&ledger.ActiveTasks.Count==0,"night without override holds all ready receipts");
   WotsExtendedTrainer.CarrierWeather.Enabled=true;Step();
   Check(ledger.ActiveTasks.Count==1&&ledger.ActiveTasks[0].homePlatformId==carrier&&ledger.ActiveTasks[0].armed,
      "night override arms only the carrier in a mixed list");
   WotsExtendedTrainer.CarrierWeather.Enabled=false;Step();
   Check(rows.Count==3&&ledger.ActiveTasks.Count==1,"active night wave survives disabling override");
   ledger.ActiveTasks.Clear();ledger.R.E.readyCount++;Step();
   Check(rows.Count==2&&ledger.ActiveTasks.Count==0,"cancelled wave retires while night launches are blocked");
   string unknown=WotsAirOps.AirPlatformId.ForShip("unknown",3);
   WotsAirOps.SteamAutoResume.Recovered(new WotsAirOps.CampaignAirTask{homePlatformId=unknown},Native(),"");
   WotsExtendedTrainer.CarrierWeather.Enabled=true;Step();
   Check(rows.Count==3&&ledger.ActiveTasks.Count==0,"unregistered hull stays pending without a native carrier lookup at night");
   WotsExtendedTrainer.CarrierWeather.Enabled=false;
   cm.campaignData.airOpHours[23]=true;Step();
   Check(ledger.ActiveTasks.Count==2&&ledger.ActiveTasks.Exists(t=>t.homePlatformId=="field:base")&&ledger.ActiveTasks.Exists(t=>t.homePlatformId==cruiser),
      "native hours resume the airfield and non-carrier without reissuing the cancelled wave");
 }
 public static void Run(){
   var h=new HarmonyLib.Harmony();WotsAirOps.SteamAutoResume.Install(h);Check(h.Patches==2,"stock resume entry hooks");
   var m=Native();m.autoMove=false;WotsAirOps.SteamAutoResume.Recovered(Flight(),m,"service0");Check(rows.Count==0,"ordinary recovery creates no resume receipt");
   m=Native();m.currentFaction=1;WotsAirOps.SteamAutoResume.Recovered(Flight(),m,"service0");Check(rows.Count==0,"other faction not recorded");
   m=Native();WotsAirOps.SteamAutoResume.Recovered(Flight(),m,"service-one");Check(rows.Count==1,"native automatic recovery records one aircraft");
   WotsAirOps.SteamAutoResume.Recovered(Flight(),m,"service-two");Check(rows.Count==2,"independent individual receipts");
   var s1=new WotsAirOps.CampaignAirTask{taskId="service-one",before=false};
   var s2=new WotsAirOps.CampaignAirTask{taskId="service-two",before=false};
   ledger.ActiveTasks.Add(s1);ledger.ActiveTasks.Add(s2);Step();
   Check(WotsAirOps.CampaignAirQueue.DispatchCount==0,"night blocks launch request");
   cm.campaignData.airOpHours[12]=true;Step();Check(WotsAirOps.CampaignAirQueue.DispatchCount==0,"ready stock does not bypass own service");
   ledger.ActiveTasks.Remove(s1);Step();Check(WotsAirOps.CampaignAirQueue.DispatchCount==1,"first completed service becomes eligible");
   Check(ledger.R.E.readyCount==4&&rows.Count==2,"single reservation debits one ready, no receipt loss");
   var wave=ledger.ActiveTasks.Find(x=>x.before);Check(wave!=null&&wave.armed,"common queue explicitly requests launch");
   ledger.ActiveTasks.Remove(s2);WotsAirOps.SteamAutoResume.Tick(cm);
   Check(WotsAirOps.CampaignAirQueue.DispatchCount==1,"same game second debounce");
   Step();Check(WotsAirOps.CampaignAirQueue.DispatchCount==2&&ledger.R.E.readyCount==3,"second service independent");
   // Roundtrip save representation as JSON strings, a newly allocated list, and task state snapshot.
   cm.campaignData.playerAirScoutData=UnityEngine.JsonUtility.FromJson<List<string>>(UnityEngine.JsonUtility.ToJson(rows));
   WotsAirOps.AirOpsCampaignBridge.SessionEpoch++;
   WotsAirOps.SteamAutoResume.Tick(cm);
   Check(WotsAirOps.CampaignAirQueue.DispatchCount==2&&rows.Count==2,"saved active waves are not duplicated on restore");
   ledger.ActiveTasks.Remove(wave);ledger.R.E.readyCount+=wave.count;Step();
   Check(rows.Count==1&&ledger.R.E.readyCount==4&&WotsAirOps.CampaignAirQueue.DispatchCount==2,"cancel returns stock and retires only own receipt");
   var other=ledger.ActiveTasks.Find(x=>x.before);var launched=new MobileMapObject();
   WotsAirOps.SteamAutoResume.Spawned(other,launched);
   Check(rows.Count==0&&launched.autoMove&&launched.autoPath.Count==1&&launched.autoPath[0].x==2&&ui.Continuations==1,"remaining saved receipt binds to correct actual object");
   WotsAirOps.SteamAutoResume.Spawned(other,new MobileMapObject());Check(ui.Continuations==1,"duplicate callback consumes nothing");
   ledger.ActiveTasks.Remove(other);
   WotsAirOps.SteamAutoResume.Recovered(Flight(),Native(),"service-three");Step();
   var third=ledger.ActiveTasks.Find(x=>x.before);ui.FailMove=true;var fallback=new MobileMapObject();
   WotsAirOps.SteamAutoResume.Spawned(third,fallback);Check(!fallback.autoMove&&rows.Count==0&&UnityEngine.Debug.Warnings==1,"native continuation failure leaves ordinary registered object without reissue");
   NightResume();
   Console.WriteLine("AutoResume contract tests passed: "+pass);
 }
}
