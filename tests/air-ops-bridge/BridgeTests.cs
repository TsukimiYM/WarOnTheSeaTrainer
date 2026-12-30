using System;
using System.Collections.Generic;
using System.Linq;
using WotsAirOps;
internal static class BridgeProbe {
const string A="airfield:A",B="airfield:B",S="ship:cv:0";
static int pass,fail;
static CampaignManager cm;
static MapLocation a,b;
static MobileMapObject ship;
static AirOpsLedger L {get {return AirOpsCampaignBridge.Ledger;}}
static void C(bool ok,string label){if(ok)pass++;else{fail++;Console.WriteLine("FAIL "+label);}}
static AirPlatformRoster R(string id){AirPlatformRoster r;L.TryGetPlatform(id,out r);return r;}
static AirInventoryEntry E(string id,string p){return R(id).GetEntry(p);}
static void Fixture(){
AirOpsCampaignBridge.Reset();cm=new CampaignManager();
var shared=new List<int>{5,6,15,16,25,26};
a=new MapLocation{locationID="A",airfieldLevel=2,types=new List<string>{"p","q"},raw=shared,inTheAir=new List<int>{1,0},destroyedAir=new List<int>{2,0}};
b=new MapLocation{locationID="B",airfieldLevel=1,types=new List<string>{"p","q"},raw=shared,inTheAir=new List<int>{0,0},destroyedAir=new List<int>{0,0}};
cm.landMapLocations.Add(a);cm.landMapLocations.Add(b);
EngagementManager.instance.unitDataDictionary["cv"]=new UnitData{unitSubtype=UnitSubType.Aircraft_Carrier,aircraftOnBoard=new List<string>{"p","q"},aircraftTotal=new List<int>{5,5}};
ship=new MobileMapObject{unitPrefabs=new List<string>{"cv"},unitInstances=new List<int>{0},currentAircraft=new List<string>{"4|5"},effectiveTypes=new List<string>{"r","s"},effectiveCapacity=new List<int>{8,7}};
cm.playerMobile.Add(new GameObjectAnimator{mobileMapObject=ship});
AirOpsCampaignBridge.OnCampaignInitialized(cm,false);
}
static void Run(){
Fixture();C(E(A,"p").readyCount==12,"tier 2 reads 15-1-2 not tier 1");C(E(A,"q").readyCount==16,"tier 2 q");C(E(B,"p").readyCount==5,"tier1");C(E(S,"r").readyCount==4,"trainer effective r");C(E(S,"s").readyCount==5,"trainer effective s");C(R(S).maxCapacity==15,"trainer effective capacity");C(E(S,"p")==null,"hull default not substituted");
var e=E(A,"p");e.campaignManaged=true;e.readyCount-=3;e.launchingCount+=3;
AirOpsCampaignBridge.SyncRosterToNative(cm,A);
C(a.aircraft0Numbers!=a.raw,"projection clones shared native totals");
C(a.raw.SequenceEqual(new[]{5,6,15,16,25,26}),"shared untouched");
C(b.raw.SequenceEqual(new[]{5,6,15,16,25,26}),"other airfield untouched");
C(a.aircraft0Numbers.SequenceEqual(new[]{5,6,15,16,25,26}),"projection selects tier");C(a.inTheAir[0]==4,"project busy");
AirOpsCampaignBridge.ReconcilePlatformsWithCampaign(cm);C(E(A,"p").readyCount==9&&E(A,"p").launchingCount==3&&E(A,"p").inFlightCount==1,"repeat reconcile no stock duplication");
var f=R(S).GetOrCreateEntry("foreign");f.readyCount=2;f.campaignManaged=true;
AirOpsCampaignBridge.SyncRosterToNative(cm,S);C(ship.currentAircraft[0]=="4|5","foreign aircraft not collapsed into default native slots");
AirOpsCampaignBridge.ReconcilePlatformsWithCampaign(cm);C(E(S,"foreign").readyCount==2,"foreign survives reconcile");
var old=ship.effectiveTypes;ship.effectiveTypes=null;ship.effectiveCapacity=null;ship.currentAircraft[0]="5|5";
AirOpsCampaignBridge.AfterRosterEdit(cm,S,old);C(E(S,"r")==null&&E(S,"s")==null,"retire replaced editor types");C(E(S,"p").readyCount==5&&E(S,"q").readyCount==5,"restore default reflects native slots");C(E(S,"foreign").readyCount==2,"restore default preserves foreign stock");
var pending=new CampaignAirTask{taskId="air_x",aircraftPrefab="p",sourcePlatformId=A,homePlatformId=A,count=3,boundMobileKey=CampaignAirQueue.Marker,Phase=AirTaskPhase.Preparing,stagedControls=true,groundScheduled=true,groundCompleted=3};
L.ActiveTasks.Add(pending);C(!AirOpsCampaignBridge.CanEdit(A),"busy platform edit blocked");C(AirOpsCampaignBridge.CanEdit(S),"unrelated platform edit allowed");
var flight=new CampaignAirTask{taskId="air_f",aircraftPrefab="p",sourcePlatformId=A,homePlatformId=A,targetPlatformId=A,count=1,boundMobileKey=CampaignAirQueue.Marker,Phase=AirTaskPhase.Airborne,nativeBound=true};
L.ActiveTasks.Add(flight);var go=new GameObjectAnimator{mobileMapObject=new MobileMapObject{type=1,unitPrefabs=new List<string>{"p"},createdBy=new List<string>{"A"}}};cm.playerMobile.Add(go);
cm.campaignData.playerMobileObjectSaveData.Add("{}");cm.campaignData.playerMobileObjectSaveData.Add("{\"wotsAirOpsFlightId\":\"air_f\"}");
NativeCampaignFlights.Restore(cm);
C(NativeCampaignFlights.TaskFor(go.mobileMapObject)==flight,"restore matches actual saved row identity");
var tagged=NativeCampaignFlights.TagRow("{\"name\":\"test\"}",go);C(tagged.Contains("wotsAirOpsFlightId")&&tagged.Contains("air_f")&&tagged.Contains("name"),"tag retains native row fields");
int total=L.GetGlobalAircraftTotal();string save=AirOpsCampaignBridge.AugmentSaveLine("{\"nativeMarker\":\"unchanged\"}",cm);
C(save.Contains("nativeMarker")&&save.Contains("airOpsSaveJson"),"new save appends extension");
AirOpsCampaignBridge.ReadCampaignLine(save);AirOpsCampaignBridge.OnCampaignInitialized(cm,true);
C(L.GetGlobalAircraftTotal()==total,"fresh bridge read conserves total");C(E(S,"foreign").readyCount==2,"foreign survives full save");C(L.ActiveTasks.Count==2,"pending tasks roundtrip");C(NativeCampaignFlights.TaskFor(go.mobileMapObject)!=null&&NativeCampaignFlights.TaskFor(go.mobileMapObject).taskId=="air_f","native tag relinks after bridge read");
string why;C(L.VerifyInvariants(out why)&&CampaignAirQueue.Validate(L,out why),"final invariants "+why);
}
static int Main(){try{Run();}catch(Exception e){fail++;Console.WriteLine(e);}Console.WriteLine("Bridge PASS "+pass+" FAIL "+fail);return fail==0?0:1;}
}
