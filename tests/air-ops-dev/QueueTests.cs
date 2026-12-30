using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Runtime.Serialization.Json;
using WotsAirOps;

internal sealed class World : ICampaignAirWorld, ICampaignNativeWorld, ICampaignSingleDeck, ICampaignOperationsSource, ICampaignPresetSource {
    public AirOpsLedger Ledger;
    public readonly Dictionary<string,int> Map = new Dictionary<string,int>();
    public readonly Dictionary<string,CampaignPoint> Positions = new Dictionary<string,CampaignPoint>();
    public bool Night, Merge = true, FastLaunch;
    public int Launches, Landings, SpawnCount;
    public int? Ground;
    public bool Position(string p,out CampaignPoint x){return Positions.TryGetValue(p,out x);}
    public bool Near(CampaignPoint a,CampaignPoint b){return true;}
    public float JourneySeconds(CampaignPoint a,CampaignPoint b){return 60;}
    public AircraftSpec Aircraft(string a){return AircraftSpec.CreateDefault(a);}
    public PlatformSpec Platform(string p){AirPlatformRoster r; Ledger.TryGetPlatform(p,out r); return PlatformSpec.FromRoster(r);}
    public AirOpsContext Conditions(string p){return new AirOpsContext{nightBlocked=Night};}
    public void Project(string p){}
    public float PrepareTime(CampaignAirTask t){return 160;}
    public AirOpsDecision Permit(CampaignAirTask t){return Night?AirOpsDecision.Deny("NIGHT"):AirOpsDecision.Ok();}
    public AirOpsDecision Spawn(CampaignAirTask t,CampaignPoint p){++Launches;++SpawnCount;Map.Add(t.taskId,t.count);return AirOpsDecision.Ok();}
    public bool Home(CampaignAirTask t,string p){return Map.ContainsKey(t.taskId);}
    public void Observe(CampaignAirQueue q){}
    public bool MergeLaunch(CampaignAirTask wave,CampaignAirTask old,CampaignPoint at){
        if(!Merge || !Map.ContainsKey(old.taskId))return false;
        ++Launches;Map[old.taskId]++;return true;}
    public bool RecoverOne(CampaignAirTask f,string serviceId){if(!Map.ContainsKey(f.taskId))return false; if(--Map[f.taskId]==0)Map.Remove(f.taskId); ++Landings;return true;}
    public int Presets(string p){return 2;} public bool ReadPreset(string p,int i,out string label,out List<int> slots){label=i==0?"Extras":"None";slots=i==0?new List<int>{0}:new List<int>();return i>=0&&i<2;} public bool TryReadDuration(CampaignOperation op,string p,string plane,int count,IList<int> l,out float s){s=SteamAirTimings.Seconds(op,count,FastLaunch,l!=null&&l.Count>0);return true;}
    public bool TryReadCapacity(CampaignResource resource,string p,out int n){n=Ground.GetValueOrDefault();return resource==CampaignResource.Ground&&Ground.HasValue;}
}
internal static class Tests{
    static int passed,failed;
    const string A="airfield:One",C="ship:Carrier:1", B="airfield:Two", K="example_plane";
    static AirOpsLedger L;static World W;static CampaignAirQueue Q;
    static void Check(bool b,string label){if(!b){failed++;Console.WriteLine("FAIL "+label);}else passed++;}
    static void Equal(int x,int y,string label){Check(x==y,label+" expected="+y+" observed="+x);}
    static void Begin(int count=8){L=new AirOpsLedger();W=new World{Ledger=L};Q=new CampaignAirQueue(L,W);Platform(A,AirPlatformKind.Airfield);Platform(B,AirPlatformKind.Airfield);Platform(C,AirPlatformKind.Carrier);L.SetInitialStock(A,K,count);}
    static void Platform(string id,AirPlatformKind kind){L.UpsertPlatform(new AirPlatformRoster{platformId=id,platformKind=(int)kind,maxCapacity=100});W.Positions[id]=new CampaignPoint(W.Positions.Count,0);}
    static AirInventoryEntry Inv(string id,string k=K){AirPlatformRoster r;L.TryGetPlatform(id,out r);return r.GetOrCreateEntry(k);}
    static string Request(string src,string dest,int n,string k=K){string id;Check(Q.Dispatch(src,dest,k,n,"Extras",new List<int>{0},out id).allowed,"dispatch "+src+" "+n);return id;}
    static void Tick(float t,int total,string label){Q.Tick(t);Equal(L.GetGlobalAircraftTotal(),total,label+" conserved");string why;Check(L.VerifyInvariants(out why),label+" ledger "+why);Check(CampaignAirQueue.Validate(L,out why),label+" queue "+why);}
    static CampaignAirTask Fly(string id){return L.ActiveTasks.First(t=>t.homePlatformId==id&&CampaignAirQueue.Flying(t));}
    static void RoundTrip(string label){var ser=new DataContractJsonSerializer(typeof(AirOpsCampaignSavePayload));using(var ms=new MemoryStream()){ser.WriteObject(ms,L.ExportPayload());ms.Position=0;var b=(AirOpsCampaignSavePayload)ser.ReadObject(ms);var newL=new AirOpsLedger();Check(newL.ImportPayload(b),label+" payload import");string why;Check(CampaignAirQueue.Validate(newL,out why),label+" payload validate "+why);L=newL;W.Ledger=L;Q=new CampaignAirQueue(L,W);}}
    static void Regular(){
        Begin();var id=Request(A,"",4);Equal(Inv(A).readyCount,4,"reserved");Equal(Q.QueryPreparation(A).busyAircraft,4,"four concurrent preparations");
        Tick(159,8,"prep159");Equal(W.Launches,0,"no launch before ready");
        Check(Q.SetLaunch(id,true).allowed,"arm");Tick(1,8,"prepared160");Equal(W.Launches,0,"no instantaneous takeoff");
        Equal(Q.QueryOperations(A).deckJobs,1,"shared deck occupied");RoundTrip("during takeoff");
        Tick(19,8,"launch19");Equal(W.Launches,0,"no launch before twenty");
        Tick(1,8,"launch20");Equal(W.Launches,1,"first one takes off");Equal(Inv(A).inFlightCount,1,"one actual plane");
        Tick(20,8,"launch40");Equal(W.Launches,2,"second one takes off");Equal(W.SpawnCount,1,"group merged");
        Check(Q.Cancel(id).allowed,"cancel remainder");Equal(Inv(A).inFlightCount,2,"already launched retained");Equal(Inv(A).readyCount,6,"only remainder refunded");
        var f=Fly(A);Q.ConfirmNativeLanding(f);Tick(29,8,"landing29");Equal(W.Landings,0,"none before 30s");RoundTrip("during landing");
        Tick(1,8,"land30");Equal(W.Landings,1,"one per 30s");Equal(Inv(A).rearmingCount,1,"first supply begins");Equal(Inv(A).recoveringCount,1,"second still landing");
        Tick(30,8,"land60");Equal(W.Landings,2,"next plane landed");Equal(Q.QueryOperations(A).supplyingAircraft,2,"concurrent supply");Equal(W.Map.Count,0,"no token after landing");
        Tick(179,8,"supply209");Equal(Inv(A).readyCount,6,"not ready before 210");
        Tick(1,8,"supply210");Equal(Inv(A).readyCount,7,"first supplied");RoundTrip("during supply");
        Tick(30,8,"second supply210");Equal(Inv(A).readyCount,8,"fully returned");Equal(L.ActiveTasks.Count,0,"no stale tasks");
    }
    static void Queue(){
        Begin(10);var first=Request(A,"",2);Check(Q.SetLaunch(first,true).allowed,"arm first");Tick(200,10,"two launch");Equal(W.Launches,2,"two planes launched");
        var second=Request(A,"",2);Check(Q.SetLaunch(second,true).allowed,"arm second");Tick(165,10,"second occupied");Equal(Q.QueryOperations(A).deckJobs,1,"second claims lane");
        var f=Fly(A);Q.ConfirmNativeLanding(f);Equal(Q.QueryOperations(A).deckJobs,1,"still one lane");Equal(Q.QueryOperations(A).takeoffAircraft,2,"takeoff holds lane");
        RoundTrip("arrival waiting");Tick(15,10,"finish one outbound");Equal(W.Launches,3,"one further departure");Equal(W.Landings,0,"no immediate return");
        Tick(30,10,"queued landing");Equal(W.Landings,1,"queued arrival served ahead of new departure");
        Tick(20,10,"fifo next departure");Equal(W.Launches,4,"next queued departure");
        Tick(30,10,"final arrival");Equal(W.Landings,2,"final landing");Tick(210,10,"supply complete");Equal(Inv(A).readyCount,8,"two outbound still map");
    }
    static void Transfer(){
        Begin();W.Merge=false;var id=Request(A,C,3);Check(!Q.Near(A,C),"no near shortcut");Tick(220,8,"transfer outbound");
        Equal(W.Launches,3,"three aircraft departed");Equal(Inv(A).readyCount,5,"source decremented");Equal(Inv(C).inFlightCount,3,"destination assigned but not ready");
        Tick(1000,8,"no native arrival");Equal(Inv(C).readyCount,0,"must wait native arrival not ETA");Equal(W.Landings,0,"not fabricated");
        foreach(var task in L.ActiveTasks.Where(CampaignAirQueue.Flying).ToArray())Q.ConfirmNativeLanding(task);
        Tick(90,8,"three serial arrivals");Equal(Inv(C).rearmingCount,3,"supply started per arrival");Tick(210,8,"destination all ready");
        Equal(Inv(C).readyCount,3,"destination received stock");Equal(Inv(A).readyCount,5,"source final");Equal(W.Map.Count,0,"no duplicate groups");
    }
    static void Night(){
        Begin();var id=Request(A,"",2);Q.SetLaunch(id,true);W.Night=true;Tick(1000,8,"night hold");Equal(W.Launches,0,"night never launches");
        W.Night=false;Tick(19,8,"morning19");Equal(W.Launches,0,"fresh deck timer");Tick(1,8,"morning20");Equal(W.Launches,1,"one launches after gate");
        Check(Q.SetLaunch(id,false).allowed,"unarm partial group");Tick(500,8,"hold remainder");Equal(W.Launches,1,"no unwanted launch");Check(Q.Cancel(id).allowed,"cancel held");Equal(Inv(A).readyCount,7,"cancel only one");
    }
    static void GroundAndMultiple(){
        Begin(40);W.Ground=32;var id=Request(A,"",40);Equal(Q.QueryPreparation(A).busyAircraft,32,"32 ground slots");Equal(Q.GroundWaiting(Q.Get(id)),8,"8 waiting");
        Tick(160,40,"first ground cohort");Equal(Q.Get(id).groundCompleted,32,"first 32 prepared");Equal(Q.QueryPreparation(A).busyAircraft,8,"next eight preparing");
        Tick(160,40,"second ground cohort");Equal(Q.Get(id).groundCompleted,40,"all prepared");Equal(W.Launches,0,"manual hold");Check(Q.Cancel(id).allowed,"cancel all prepared");
        // Four distinct non-default types, independently serialized on one platform.
        for(int i=0;i<4;i++){string k="different"+i;L.SetInitialStock(C,k,1);var t=Request(C,"",1,k);Q.SetLaunch(t,true);}
        Tick(240,44,"distinct types");Equal(Inv(C,"different0").inFlightCount,1,"type 1");Equal(Inv(C,"different1").inFlightCount,1,"type 2");Equal(Inv(C,"different2").inFlightCount,1,"type 3");Equal(Inv(C,"different3").inFlightCount,1,"type 4");
    }
    static void SeparateDecksAndErrors(){
        Begin(4);L.SetInitialStock(C,K,3);
        var a=Request(A,"",3);var c=Request(C,"",3);
        Check(Q.SetLaunch(a,true).allowed,"arm airfield");Check(Q.SetLaunch(c,true).allowed,"arm carrier");
        Tick(180,7,"independent decks");Equal(Inv(A).inFlightCount,1,"airfield one");Equal(Inv(C).inFlightCount,1,"carrier one concurrently");
        Tick(40,7,"independent decks completed");Equal(Inv(A).inFlightCount,3,"airfield three");Equal(Inv(C).inFlightCount,3,"carrier three");
        Check(!Q.Cancel(Fly(A).taskId).allowed,"cannot cancel airborne");
        string bad;Check(!Q.Dispatch(A,"",K,4,out bad).allowed,"insufficient stock denied");
        Check(!Q.Divert(Fly(A).taskId,A+"missing").allowed,"missing destination denied");
        AirPlatformRoster b;L.TryGetPlatform(B,out b);b.maxCapacity=1;
        Check(!Q.Divert(Fly(A).taskId,B).allowed,"insufficient target space denied");
        b.maxCapacity=100;Check(Q.Divert(Fly(A).taskId,B).allowed,"diversion valid");
        Equal(Inv(B).inFlightCount,3,"ownership rebased in flight");
        Q.ConfirmNativeLanding(Fly(B));Tick(20,7,"arrival in progress");
        b.isOperational=false;Tick(10,7,"lost receiver");Equal(W.Landings,0,"unavailable platform did not credit landing");
        var f=Fly(B);Check(Q.Divert(f.taskId,A).allowed,"can divert group from lost receiver");
        Q.ConfirmNativeLanding(Fly(A));Tick(300,7,"recover at alternate");Equal(Inv(A).readyCount,4,"entire group returned");Equal(Inv(B).readyCount,0,"lost receiver no phantom credit");
    }
    static void LargeTick(){
        Begin(10);var a=Request(A,"",10);Q.SetLaunch(a,true);Tick(360,10,"single coarse game tick");Equal(W.Launches,10,"all ten serialized launches");Equal(W.Map.Count,1,"compatible waves merged");Q.ConfirmNativeLanding(Fly(A));Tick(510,10,"single coarse return tick");Equal(W.Landings,10,"ten serial landings");Equal(Inv(A).readyCount,10,"all independent supply complete");
    }
    static void ViewModel(){
        Begin(9);var v=new CampaignAirViewModel(L,Q);
        Check(!v.Run(CampaignAirCommand.Launch).allowed,"closed panel cannot issue commands");
        Check(v.Open(A),"open corresponding airfield");Check(v.selected==A,"selected airfield");
        v.AssignAll();Equal(v.count,9,"assign all");v.count=3;
        Check(v.Run(CampaignAirCommand.Launch).allowed,"panel preparation");var task=v.task;
        Check(v.Run(CampaignAirCommand.ToggleLaunch).allowed,"panel arm");
        Check(v.Run(CampaignAirCommand.ToggleLaunch).allowed,"panel disarm");Tick(160,9,"panel held");Equal(W.Launches,0,"panel held");
        Check(v.Run(CampaignAirCommand.LaunchAll).allowed,"panel launch-all");
        Tick(60,9,"panel launch");Equal(W.Launches,3,"panel all launched");
        var flight=Fly(A);
        Check(v.OpenTask(flight.taskId),"airplane entry");Check(v.task==flight.taskId&&v.focusRow==v.task&&v.selected==A,"focus exact aircraft group");
        v.target=C;Check(v.Run(CampaignAirCommand.Divert).allowed,"panel divert");
        Check(v.Open(C),"open carrier");Check(v.selected==C&&v.task==String.Empty,"carrier not old fleet");
        var payload=L.ExportPayload();payload.activeTasks[0].remainingSeconds=float.NaN;
        Check(!L.ImportPayload(payload),"invalid save rejected atomically");Equal(L.GetGlobalAircraftTotal(),9,"invalid save did not mutate live ledger");
        v.Close();Check(!v.isOpen&&!v.Run(CampaignAirCommand.Cancel).allowed,"close clears input");
    }
    static void PortRestock(){
        Func<int[],int[],int[],int,List<int>> target=SteamAirTimings.PortTargets;
        Check(target(new[]{4,4},new[]{0,0},new[]{0,0},0).SequenceEqual(new[]{4,4}),"normal refill caps");
        Check(target(new[]{4,4},new[]{0,0},new[]{0,0},3).SequenceEqual(new[]{4,1}),"foreign aircraft reserve capacity");
        Check(target(new[]{4,4},new[]{1,1},new[]{0,0},6).SequenceEqual(new[]{1,1}),"full foreign inventory retained");
        Check(target(new[]{3,3},new[]{5,0},new[]{0,0},0).SequenceEqual(new[]{5,1}),"over-slot aircraft conserved and counted");
        Check(target(new[]{3,3},new[]{5,2},new[]{0,0},0).SequenceEqual(new[]{5,2}),"existing overflow never confiscated");
        Check(target(new[]{4,4},new[]{1,0},new[]{2,3},1).SequenceEqual(new[]{4,3}),"busy plus inbound not refilled");
        Check(target(new[]{4,4},new[]{1},new[]{2},0).SequenceEqual(new[]{4,4}),"short native arrays");
        Check(target(new[]{4,4},new[]{-1,2},new[]{-2,0},-5).SequenceEqual(new[]{4,4}),"negative host inputs clamp");
        Check(target(new[]{0,0},new[]{2,3},new[]{1,1},9).SequenceEqual(new[]{3,4}),"no capacity still preserves unavailable and ready planes");
        Check(target(new int[0],new int[0],new int[0],4).Count==0,"no native slots");
        int combinations=0;bool valid=true;
        for(int cap0=0;cap0<=3;cap0++)for(int cap1=0;cap1<=3;cap1++)
        for(int ready0=0;ready0<=4;ready0++)for(int ready1=0;ready1<=4;ready1++)
        for(int busy0=0;busy0<=2;busy0++)for(int busy1=0;busy1<=2;busy1++)for(int foreign=0;foreign<=4;foreign++){
            int[] caps={cap0,cap1},ready={ready0,ready1},busy={busy0,busy1};
            var t=target(caps,ready,busy,foreign);int h0=ready0+busy0,h1=ready1+busy1,have=h0+h1+foreign,capacity=cap0+cap1;
            int free=Math.Max(0,capacity-have),gain=t.Sum()-h0-h1;
            valid &= t[0]>=h0&&t[1]>=h1&&t[0]<=Math.Max(cap0,h0)&&t[1]<=Math.Max(cap1,h1)&&gain>=0&&gain<=free;
            valid &= gain==Math.Min(free,Math.Max(0,cap0-h0)+Math.Max(0,cap1-h1)); combinations++;
        }
        Check(valid,"exhaustive port conservation "+combinations+" combinations");
        Console.WriteLine("PORT exhaustively enumerated "+combinations+" stock combinations.");
    }
    static void FastLaunchMode(){
        foreach(CampaignOperation op in Enum.GetValues(typeof(CampaignOperation)))Check(SteamAirTimings.Seconds(op,6,true,true)==0,"fast launch zero "+op);
        Check(SteamAirTimings.Seconds(CampaignOperation.Preparation,6,false,true)==160,"normal prep unchanged");
        Check(SteamAirTimings.Seconds(CampaignOperation.Takeoff,6,false,true)==120,"normal takeoff count");
        Check(SteamAirTimings.Seconds(CampaignOperation.Landing,6,false,true)==180,"normal landing count");
        Check(SteamAirTimings.Seconds(CampaignOperation.Supply,6,false,true)==210,"normal supply unchanged");
        Begin(5);W.FastLaunch=true;var id=Request(A,"",3);
        Equal(Q.Get(id).groundCompleted,3,"fast prepared all");Equal(W.Launches,0,"fast does not auto arm");
        Check(Q.SetLaunch(id,true).allowed,"fast arm");W.Night=true;Tick(1,5,"fast night");Equal(W.Launches,0,"fast respects night");W.Night=false;
        Tick(.1f,5,"fast takeoff");Equal(W.Launches,3,"fast takes off all");Equal(W.Map.Count,1,"fast no duplicate tokens");
        Q.ConfirmNativeLanding(Fly(A));Tick(.1f,5,"fast recover");Equal(W.Landings,3,"fast all recovery");Equal(Inv(A).readyCount,5,"fast immediate supply");
        W.FastLaunch=false;id=Request(A,"",1);Q.SetLaunch(id,true);Tick(179,5,"revert normal");Equal(W.Launches,3,"normal timer restored");
        Tick(1,5,"normal timer ends");Equal(W.Launches,4,"one new launch");
    }
    static void NoExtraPayload(){
        foreach(var op in new[]{CampaignOperation.Takeoff,CampaignOperation.Landing,CampaignOperation.Supply})
            Check(SteamAirTimings.Seconds(op,3,false,false)==SteamAirTimings.Seconds(op,3,false,true),"extra selection cannot change "+op);
        Check(SteamAirTimings.Seconds(CampaignOperation.Preparation,6,false,false)==0,"no extra has zero preparation");
        Begin(6);
        var v=new CampaignAirViewModel(L,Q);
        Check(v.Open(A),"open airfield");v.preset=1;v.count=3;
        Check(v.Run(CampaignAirCommand.Launch).allowed,"clean payload stage");
        string id=v.task;Equal(Q.Get(id).groundCompleted,3,"clean planes ready immediately");
        Equal(Q.QueryPreparation(A).busyAircraft,0,"clean planes never occupy ground");
        Tick(200,6,"unarmed zero-read bar held");Equal(W.Launches,0,"no uncommanded departure");
        RoundTrip("prepared clean payload save");Check(Q.SetLaunch(id,true).allowed,"arm clean");
        Tick(19,6,"clean deck19");Equal(W.Launches,0,"clean waits full takeoff time");
        Equal(Q.QueryOperations(A).deckJobs,1,"clean uses shared deck");
        Tick(1,6,"clean deck20");Equal(W.Launches,1,"one clean plane leaves");
        var f=Fly(A);Q.ConfirmNativeLanding(f);
        Tick(20,6,"clean next departure was already claimed");Equal(W.Launches,2,"clean second leaves");Equal(W.Landings,0,"arrival cannot interrupt deck");
        Tick(29,6,"queued clean recovery");Equal(W.Landings,0,"clean recovery takes full30");Tick(1,6,"clean arrival completes");Equal(W.Landings,1,"clean arrival uses 30s landing");
        Tick(20,6,"clean takeoff last");Equal(W.Launches,3,"clean three total");
        Tick(189,6,"clean supply209");Equal(Inv(A).readyCount,3,"no early supply credit");
        Tick(1,6,"clean supply210");Equal(Inv(A).readyCount,4,"clean recovery still needs 210s supply");
        Begin(5);string mixed;
        Check(Q.Dispatch(A,"",K,1,"",new List<int>(),out mixed).allowed,"explicit empty");
        Equal(Q.Get(mixed).groundCompleted,1,"explicit empty behaves clean");
        var armed=Request(A,"",2);
        Equal(Q.QueryPreparation(A).busyAircraft,2,"extras still occupy crew");
        Q.SetLaunch(armed,true);Q.SetLaunch(mixed,true);
        Tick(20,5,"mixed clean leaves");Equal(W.Launches,1,"clean leaves before prepared extras");
        Tick(139,5,"mixed extras prep");Equal(W.Launches,1,"extras not done before160");
        Tick(1,5,"mixed extras ready");Equal(W.Launches,1,"extras still need20s");
        Tick(20,5,"mixed extras first leaves");Equal(W.Launches,2,"extras first takes flight180");
    }
    static void NativeQueueSubmit(){
        Begin(4);string id;
        Check(SteamAirCommands.QueueLaunch(Q,A,K,1,"None",new List<int>(),out id).allowed,"native clean submit");
        Check(Q.Get(id).launchOrdered,"native submit arms queue");
        Equal(Inv(A).readyCount,3,"native reservation debits exactly once");
        Equal(W.Launches,0,"native submit not map spawn");
        RoundTrip("native queued order");
        Tick(19,4,"native clean19");Equal(W.Launches,0,"native clean waits20");
        Tick(1,4,"native clean20");Equal(W.Launches,1,"native clean spawns through queue");
        Check(SteamAirCommands.QueueLaunch(Q,A,K,2,"Extras",new List<int>{0},out id).allowed,"native extras submit");
        Equal(Q.QueryPreparation(A).busyAircraft,2,"native extras use normal servicing");
        string bad;Check(!SteamAirCommands.QueueLaunch(Q,A,K,2,"None",new List<int>(),out bad).allowed,"native overdraw denied");
        Equal(Inv(A).readyCount,1,"native denied leaves stock unchanged");
        W.Night=true;Tick(200,4,"native extras night");Equal(W.Launches,1,"native armed awaits daylight");
        W.Night=false;Tick(19,4,"native extras daylight19");Equal(W.Launches,1,"native daylight starts deck");
        Tick(1,4,"native extras daylight20");Equal(W.Launches,2,"native second departure");
        Check(Q.Cancel(id).allowed,"native partial order may cancel");Equal(Inv(A).readyCount,2,"only unlaunched aircraft restored");
    }
    static int Main(){foreach(Action test in new Action[]{Regular,Queue,Transfer,Night,GroundAndMultiple,SeparateDecksAndErrors,LargeTick,ViewModel,PortRestock,FastLaunchMode,NoExtraPayload,NativeQueueSubmit})try{test();}catch(Exception e){failed++;Console.WriteLine("ERROR "+test.Method.Name+" "+e);}Console.WriteLine("PASS "+passed+" FAIL "+failed+" TOTAL "+(passed+failed));return failed==0?0:1;}
}
