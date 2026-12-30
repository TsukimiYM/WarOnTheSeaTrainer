using System;
using System.Collections.Generic;

namespace WotsAirOps
{
    public struct CampaignPoint {
        public float x,y;
        public CampaignPoint(float ax,float ay) { x=ax; y=ay; }
        public static CampaignPoint Mix(CampaignPoint a,CampaignPoint b,float t) {
            return new CampaignPoint(a.x+(b.x-a.x)*t,a.y+(b.y-a.y)*t);
        }
    }
    // No steering, physics or combat model. The world boundary exposes campaign icons and a game clock only.
    public interface ICampaignAirWorld {
        bool Position(string platform,out CampaignPoint p);
        bool Near(CampaignPoint a,CampaignPoint b);
        float JourneySeconds(CampaignPoint a,CampaignPoint b);
        AircraftSpec Aircraft(string key);
        PlatformSpec Platform(string key);
        AirOpsContext Conditions(string key);
        void Project(string key);
    }
    // Campaign configuration only; no physical flight simulation.
    public interface ICampaignOpsTimingSource {
        float PreparationSeconds(int count,bool preset);
        float RearmSeconds(int count,bool preset);
    }
    public enum CampaignOperation { Preparation, Takeoff, Supply, Landing }
    public enum CampaignResource { Ground, Deck }
    // One replaceable game configuration source; false delegates to the native/default setting.
    // Durations are game seconds for the requested group or servicing slice; zero = instant.
    // Ground capacity is aircraft slots. Deck capacity is group lanes; current campaign uses
    // at most ONE lane, shared by arrivals and departures (zero explicitly reports unavailable).
    public interface ICampaignOperationsSource {
        bool TryReadDuration(CampaignOperation operation,string platformId,string aircraft,int count,IList<int> loadout,out float seconds);
        bool TryReadCapacity(CampaignResource resource,string platformId,out int slots);
    }
    public struct PreparationUsage {public int busyAircraft; public int? slots;}
    public struct CampaignOperationUsage {
        public int preparingAircraft,supplyingAircraft,takeoffAircraft,landingAircraft,deckJobs;
        public int? groundCapacity,configuredDeckCapacity;
        public int DeckLanes {get{return configuredDeckCapacity==0?0:1;}}
        public int GroundAircraft {get{return preparingAircraft+supplyingAircraft;}}
    }
    public interface ICampaignSingleDeck {
        bool MergeLaunch(CampaignAirTask wave,CampaignAirTask existing,CampaignPoint at);
        bool RecoverOne(CampaignAirTask flight,string serviceId);
    }
    public interface ICampaignNativeWorld {
        float PrepareTime(CampaignAirTask t);
        AirOpsDecision Permit(CampaignAirTask t);
        AirOpsDecision Spawn(CampaignAirTask t, CampaignPoint position);
        bool Home(CampaignAirTask t,string target);
        void Observe(CampaignAirQueue queue);
    }
    public interface ICampaignPresetSource {
        int Presets(string plane);
        bool ReadPreset(string plane,int index,out string label,out List<int> slots);
    }
    public interface ICampaignDisplaySource {
        string AircraftDisplayName(string plane);
    }
    public sealed class CampaignAirQueue {
        public ICampaignPresetSource PresetSource {get{return world as ICampaignPresetSource;}}
        public ICampaignDisplaySource DisplaySource {get{return world as ICampaignDisplaySource;}}
        public AircraftCategory Category(string plane){return world.Aircraft(plane).category;}
        public AircraftSpec Spec(string plane){return world.Aircraft(plane);}
        public string AircraftName(string plane){
            if(string.IsNullOrEmpty(plane))return "";
            var src=DisplaySource;string name=src==null?null:src.AircraftDisplayName(plane);
            return string.IsNullOrEmpty(name)?plane:name;
        }
        public AirOpsAvailability Availability(string platformId){
            AirPlatformRoster r;book.TryGetPlatform(platformId,out r);
            return AirOpsRules.EvaluateOpsAvailability(r,world.Conditions(platformId));
        }
        public float EstimateJourneySeconds(string from,string to){
            CampaignPoint a,b;if(!Here(from,out a)||!Here(to,out b))return -1f;
            return Duration(world.JourneySeconds(a,b),600f);
        }
        public int ActiveDeckOpsCount(string platformId){
            return QueryOperations(platformId).deckJobs;
        }
        public AirOpsDecision PreviewTransferTarget(string from,string to,string plane,int n){
            if(n<=0||string.IsNullOrEmpty(plane))return No("INVALID_COUNT");
            if(string.IsNullOrEmpty(to)||from==to)return No("SAME_PLATFORM");
            bool near=Near(from,to);
            return Accept(to,plane,n,null,false,!near);
        }
        public AirOpsDecision PreviewDivertTarget(string taskId,string dest){
            CampaignAirTask t=Get(taskId);if(t==null)return No("TASK_NOT_FOUND");if(!Flying(t))return No("NOT_AIRBORNE");
            if(string.IsNullOrEmpty(dest))return No("SELECT_TARGET");
            if(t.Phase==AirTaskPhase.Transferring&&t.targetPlatformId==dest&&string.IsNullOrEmpty(t.waitReason))return No("SAME_ROUTE");
            return Accept(dest,t.aircraftPrefab,t.count,t,t.homePlatformId==dest,true);
        }
        public bool CanRecoverAll(string platformId){
            if(string.IsNullOrEmpty(platformId))return false;
            foreach(CampaignAirTask t in book.ActiveTasks)
                if(Ours(t)&&Flying(t)&&t.homePlatformId==platformId&&
                   !(t.Phase==AirTaskPhase.Transferring&&t.targetPlatformId==platformId&&string.IsNullOrEmpty(t.waitReason)))return true;
            return false;
        }
        public AirOpsDecision RecoverAll(string platformId,out int recalled){
            recalled=0;if(string.IsNullOrEmpty(platformId))return No("SOURCE_NOT_FOUND");
            AirOpsDecision firstErr=AirOpsDecision.Ok();bool anyErr=false;
            for(int i=0;i<book.ActiveTasks.Count;i++){
                CampaignAirTask t=book.ActiveTasks[i];
                if(!Ours(t)||!Flying(t)||t.homePlatformId!=platformId)continue;
                if(t.Phase==AirTaskPhase.Transferring&&t.targetPlatformId==platformId&&string.IsNullOrEmpty(t.waitReason))continue;
                AirOpsDecision d=Route(t,platformId);
                if(d.allowed)recalled++;else if(!anyErr){firstErr=d;anyErr=true;}
            }
            if(recalled>0)return AirOpsDecision.Ok();
            return anyErr?firstErr:No("NO_RECALLABLE_FLIGHTS");
        }
        public const string Marker="p2-map";
        readonly AirOpsLedger book;
        readonly ICampaignAirWorld world;
        public CampaignAirQueue(AirOpsLedger ledger,ICampaignAirWorld port) {book=ledger;world=port;}
        public static bool Ours(CampaignAirTask t) {return t!=null && t.boundMobileKey==Marker;}
        static bool Finite(float f) {return !float.IsNaN(f)&&!float.IsInfinity(f);}
        static float Duration(float v,float fallback) {return !Finite(v)||v<0?fallback:Math.Max(.01f,Math.Min(2592000f,v));}
        static AirOpsDecision No(string code) {return AirOpsDecision.Deny(code);}
        int? Capacity(CampaignResource resource,string id){
            var src=world as ICampaignOperationsSource;int value;
            return src!=null&&src.TryReadCapacity(resource,id,out value)&&value>=0?(int?)value:null;
        }
        static bool GroundPhase(CampaignAirTask t){return t.Phase==AirTaskPhase.Preparing||t.Phase==AirTaskPhase.Rearming;}
        static bool DeckPhase(CampaignAirTask t){return t.Phase==AirTaskPhase.Launching||t.Phase==AirTaskPhase.Recovering;}
        static int GroundBusy(CampaignAirTask t){
            int n=0;if(t.groundScheduled&&t.groundSlices!=null)foreach(var slice in t.groundSlices)if(slice.remainingSeconds>0)n=checked(n+slice.count);
            return n;
        }
        public CampaignOperationUsage QueryOperations(string id){
            var v=new CampaignOperationUsage{groundCapacity=Capacity(CampaignResource.Ground,id),configuredDeckCapacity=Capacity(CampaignResource.Deck,id)};
            foreach(var t in book.ActiveTasks)if(Ours(t)&&t.homePlatformId==id){
                if(t.Phase==AirTaskPhase.Preparing)v.preparingAircraft=checked(v.preparingAircraft+GroundBusy(t));
                else if(t.Phase==AirTaskPhase.Rearming)v.supplyingAircraft=checked(v.supplyingAircraft+GroundBusy(t));
                else if(t.deckClaimed&&t.Phase==AirTaskPhase.Launching){v.deckJobs++;v.takeoffAircraft+=t.count;}
                else if(t.deckClaimed&&t.Phase==AirTaskPhase.Recovering){v.deckJobs++;v.landingAircraft+=t.count;}
            }
            return v;
        }
        public PreparationUsage QueryPreparation(string id) {
            var v=QueryOperations(id);return new PreparationUsage{busyAircraft=v.preparingAircraft,slots=v.groundCapacity};
        }
        public float GroundProgress(CampaignAirTask t) {
            if(!GroundPhase(t)||!t.groundScheduled||t.count<=0)return 0;
            double done=t.groundCompleted;
            foreach(var b in t.groundSlices)done+=b.count*(1d-b.remainingSeconds/b.totalSeconds);
            return (float)Math.Min(1,Math.Max(0,done/t.count));
        }
        public bool GroundPending(CampaignAirTask t){return GroundPhase(t)&&t.groundScheduled&&t.groundCompleted<t.count;}
        public int GroundWaiting(CampaignAirTask t){return !GroundPending(t)?0:Math.Max(0,t.count-t.groundCompleted-GroundBusy(t));}
        public float PreviewPreparation(string id,string plane,int n,List<int> slots){
            if(string.IsNullOrEmpty(plane)||n<=0)return 0;
            return PreviewDuration(CampaignOperation.Preparation,id,plane,n,slots);
        }
        public float PreviewDuration(CampaignOperation op,string id,string plane,int n,List<int> slots){
            if(string.IsNullOrEmpty(plane)||n<=0)return 0;
            return OperationDuration(op,new CampaignAirTask{sourcePlatformId=id,homePlatformId=id,aircraftPrefab=plane,count=n,payloadIndexes=slots},n);
        }
        public bool IsNative { get { return world is ICampaignNativeWorld; } }
        public bool InScope(CampaignAirTask t,string platform,bool all) {
            return Ours(t)&&(all||t.sourcePlatformId==platform||t.homePlatformId==platform||t.targetPlatformId==platform);
        }
        public AirOpsDecision SetLaunch(string id,bool arm) {
            var t=Get(id);if(t==null||!BeforeTakeoff(t))return No("NOT_PREPARING");
            t.stagedControls=true;t.launchOrdered=arm;if(!arm)t.deckTicket=0;t.waitReason="";
            if(!arm&&t.Phase==AirTaskPhase.Launching){
                Phase(t,AirTaskPhase.Preparing,0);t.groundScheduled=true;t.groundCompleted=t.count;t.waitReason="READY_HOLD";
            }
            return AirOpsDecision.Ok();
        }
        public AirOpsDecision ArmAll(string platform,bool all) {
            bool any=false;foreach(var t in book.ActiveTasks)if(InScope(t,platform,all)&&BeforeTakeoff(t)){
                SetLaunch(t.taskId,true);any=true;}
            return any?AirOpsDecision.Ok():No("NO_PREPARATIONS");
        }
        public CampaignAirTask Get(string id) {
            foreach(CampaignAirTask t in book.ActiveTasks) if(Ours(t)&&t.taskId==id) return t; return null;
        }
        public static bool BeforeTakeoff(CampaignAirTask t) {return t.Phase==AirTaskPhase.Preparing || t.Phase==AirTaskPhase.Launching;}
        public static bool Flying(CampaignAirTask t) {return t.Phase==AirTaskPhase.Airborne || t.Phase==AirTaskPhase.Transferring;}
        public static CampaignPoint At(CampaignAirTask t) {
            if(t.hasMapPosition)return new CampaignPoint(t.mapX,t.mapY);
            // Preserve the exact screen-map location stored by the prior RC1 and Gemini revisions.
            float part=(t.Phase==AirTaskPhase.Transferring && t.totalSeconds>0)?Math.Max(0,Math.Min(1,1-t.remainingSeconds/t.totalSeconds)):0;
            return CampaignPoint.Mix(new CampaignPoint(t.startX,t.startY),new CampaignPoint(t.endX,t.endY),part);
        }
        static void SetMapPoint(CampaignAirTask t,CampaignPoint p) {
            t.hasMapPosition=true;t.mapX=p.x;t.mapY=p.y;
        }
        static void ProgressMapLeg(CampaignAirTask t,float seconds) {
            if(t.Phase!=AirTaskPhase.Transferring)return;
            var point=At(t);
            var end=new CampaignPoint(t.endX,t.endY);
            // Advance the saved board-game token along its current itinerary leg; only
            // campaign time contributes. There are no velocities, headings or flight physics.
            SetMapPoint(t,CampaignPoint.Mix(point,end,Math.Max(0,Math.Min(1,seconds/t.remainingSeconds))));
        }
        float OperationDuration(CampaignOperation op,CampaignAirTask t,int count){
            // Work out the existing game value first (native preparation also resolves
            // native presentation metadata). Then optionally replace only the timer.
            var spec=world.Aircraft(t.aircraftPrefab);var native=world as ICampaignNativeWorld;
            var timing=world as ICampaignOpsTimingSource;
            bool preset=t.payloadIndexes!=null&&t.payloadIndexes.Count>0;float value;
            if(op==CampaignOperation.Preparation){
                if(native!=null){
                    var request=t.count==count?t:t.Clone();request.count=count;
                    value=Duration(native.PrepareTime(request),60f);t.nativeSpawnHeight=request.nativeSpawnHeight;
                }else value=timing==null?60f:Duration(timing.PreparationSeconds(count,preset),60f);
            }else if(op==CampaignOperation.Takeoff){
                value=IsNative&&spec.takeoffTimeSeconds<0?0f:Duration(AirOpsRules.GetTakeoffTimeSeconds(spec),180f);
            }else if(op==CampaignOperation.Landing){
                value=IsNative&&spec.landingTimeSeconds<0?0f:Duration(AirOpsRules.GetLandingTimeSeconds(spec),180f);
            }else{
                value=timing!=null&&spec.rearmTimeSeconds<0?Duration(timing.RearmSeconds(count,preset),900f):Duration(AirOpsRules.GetRearmTimeSeconds(spec),900f);
            }
            var source=world as ICampaignOperationsSource;float custom;
            if(source!=null&&source.TryReadDuration(op,t.homePlatformId,t.aircraftPrefab,count,t.payloadIndexes,out custom)&&Finite(custom)&&custom>=0)
                return Math.Min(2592000f,custom);
            return value;
        }
        void InitGround(CampaignAirTask t,AirTaskPhase phase){
            Phase(t,phase,0);t.groundScheduled=true;t.groundCompleted=0;
        }
        void UpdateGroundClock(CampaignAirTask t){
            float next=0,total=0;
            foreach(var b in t.groundSlices)if(next==0||b.remainingSeconds<next){next=b.remainingSeconds;total=b.totalSeconds;}
            t.remainingSeconds=next;t.totalSeconds=total;
            if(t.groundCompleted<t.count&&t.groundSlices.Count==0)t.waitReason="GROUND_QUEUE";
            else if(t.waitReason=="GROUND_QUEUE")t.waitReason="";
        }
        bool FillGround(){
            bool changed=false;
            foreach(var t in book.ActiveTasks)if(Ours(t)&&GroundPending(t)){
                int waiting=GroundWaiting(t);if(waiting==0)continue;
                var usage=QueryOperations(t.homePlatformId);
                int available=usage.groundCapacity.HasValue?Math.Max(0,usage.groundCapacity.Value-usage.GroundAircraft):waiting;
                int count=Math.Min(waiting,available);
                if(count>0){
                    float seconds=OperationDuration(t.Phase==AirTaskPhase.Preparing?CampaignOperation.Preparation:CampaignOperation.Supply,t,count);
                    if(seconds==0)t.groundCompleted+=count;
                    else t.groundSlices.Add(new GroundWorkSlice{count=count,totalSeconds=seconds,remainingSeconds=seconds});
                    changed=true;
                }
                UpdateGroundClock(t);
            }
            return changed;
        }
        void CompleteGroundSlices(CampaignAirTask t,float elapsed){
            for(int i=t.groundSlices.Count-1;i>=0;i--){
                var b=t.groundSlices[i];b.remainingSeconds=Math.Max(0,b.remainingSeconds-elapsed);
                if(b.remainingSeconds==0){t.groundCompleted+=b.count;t.groundSlices.RemoveAt(i);}
            }
            UpdateGroundClock(t);
        }
        // Legacy external callers may still configure an unstarted reservation.
        // The campaign UI uses the configured Dispatch overload and never resets its ground work.
        public void ConfigureNewPreset(string id,string label,List<int> slots) {
            var t=Get(id);
            if(t==null||t.Phase!=AirTaskPhase.Preparing||(t.groundCompleted!=0&&t.groundCompleted!=t.count))return;
            foreach(var b in t.groundSlices)if(b.remainingSeconds!=b.totalSeconds)return;
            t.presetLabel=label??"";t.payloadIndexes=slots??new List<int>();
            InitGround(t,AirTaskPhase.Preparing);FillGround();
        }
        static void Phase(CampaignAirTask t,AirTaskPhase p,float seconds) {
            t.deckTicket=0;t.Phase=p;t.totalSeconds=seconds;t.remainingSeconds=seconds;t.waitReason="";
            t.groundCompleted=0;t.groundScheduled=false;t.groundSlices.Clear();t.deckClaimed=false;
        }
        bool Here(string key,out CampaignPoint p) {
            p=new CampaignPoint();AirPlatformRoster roster;
            return !string.IsNullOrEmpty(key)&&book.TryGetPlatform(key,out roster)&&roster.isOperational&&world.Position(key,out p)&&Finite(p.x)&&Finite(p.y);
        }
        public bool Near(string one,string two) {CampaignPoint a,b;return !(world is ICampaignSingleDeck)&&Here(one,out a)&&Here(two,out b)&&world.Near(a,b);}
        int Reserved(string id,CampaignAirTask except) {
            int n=0; foreach(CampaignAirTask t in book.ActiveTasks)
                if(Ours(t)&&t!=except && BeforeTakeoff(t) && t.targetPlatformId==id && t.homePlatformId!=id) n+=t.count;
            return n;
        }
        AirOpsDecision Accept(string id,string plane,int n,CampaignAirTask except,bool own,bool landing) {
            CampaignPoint pos;AirPlatformRoster r;
            if(!Here(id,out pos)||!book.TryGetPlatform(id,out r))return No("TARGET_NOT_FOUND");
            if(!own && (long)r.FreeCapacity()-Reserved(id,except)<n)return No("INSUFFICIENT_CAPACITY");
            return AirOpsRules.CanAcceptAircraft(r,world.Platform(id),world.Aircraft(plane),n,world.Conditions(id),landing,own);
        }
        void Touch(string id,string plane) {
            AirPlatformRoster r;if(book.TryGetPlatform(id,out r))r.GetOrCreateEntry(plane).campaignManaged=true;
        }
        void Sync(string one,string two) {world.Project(one);if(!string.IsNullOrEmpty(two)&&one!=two)world.Project(two);}
        public AirOpsDecision Direct(string from,string to,string plane,int n) {
            if(n<=0||string.IsNullOrEmpty(plane))return No("INVALID_COUNT");
            if(from==to)return No("SAME_PLATFORM");
            if(!Near(from,to))return No("NOT_NEAR");
            AirOpsDecision ok=Accept(to,plane,n,null,false,false);if(!ok.allowed)return ok;
            ok=book.TryTransferImmediate(from,to,world.Platform(to),world.Aircraft(plane),n,world.Conditions(from),world.Conditions(to));
            if(ok.allowed){Touch(from,plane);Touch(to,plane);Sync(from,to);}return ok;
        }
        // Empty destination launches a visible campaign group which awaits an explicit return/diversion.
        public AirOpsDecision Dispatch(string from,string to,string plane,int n,out string id) {
            return Dispatch(from,to,plane,n,"",null,out id);
        }
        // The configured preset must be attached before reserving servicing slots.
        public AirOpsDecision Dispatch(string from,string to,string plane,int n,string presetLabel,List<int> slots,out string id) {
            id="";CampaignPoint a;
            if(n<=0||string.IsNullOrEmpty(plane))return No("INVALID_COUNT");
            if(!Here(from,out a))return No("SOURCE_NOT_FOUND");
            if(to==from)return No("SAME_PLATFORM");
            if(!string.IsNullOrEmpty(to)) {AirOpsDecision ok=Accept(to,plane,n,null,false,true);if(!ok.allowed)return ok;}
            AirOpsDecision dec=book.TryReserveForLaunch(from,plane,n,world.Conditions(from));
            if(!dec.allowed)return dec;
            CampaignAirTask t=new CampaignAirTask();t.boundMobileKey=Marker;t.taskId=book.AllocateTaskId("air");
            t.waveId=t.taskId;t.sourcePlatformId=from;t.homePlatformId=from;t.targetPlatformId=to??"";t.aircraftPrefab=plane;t.count=n;
            t.presetLabel=presetLabel??"";t.payloadIndexes=slots==null?new List<int>():new List<int>(slots);
            t.startX=t.endX=a.x;t.startY=t.endY=a.y;SetMapPoint(t,a);InitGround(t,AirTaskPhase.Preparing);
            t.stagedControls=IsNative; t.launchOrdered=!string.IsNullOrEmpty(to);
            Touch(from,plane);book.ActiveTasks.Add(t);id=t.taskId;FillGround();Sync(from,"");return dec;
        }
        public AirOpsDecision Cancel(string id) {
            CampaignAirTask t=Get(id);if(t==null)return No("TASK_NOT_FOUND");if(!BeforeTakeoff(t))return No("ALREADY_AIRBORNE");
            var d=book.CancelLaunchReservation(t.homePlatformId,t.aircraftPrefab,t.count);
            if(d.allowed){book.ActiveTasks.Remove(t);FillGround();Sync(t.homePlatformId,"");}return d;
        }
        public AirOpsDecision Divert(string id,string dest) {
            CampaignAirTask t=Get(id);if(t==null)return No("TASK_NOT_FOUND");if(!Flying(t))return No("NOT_AIRBORNE");
            if(t.Phase==AirTaskPhase.Transferring && t.targetPlatformId==dest && string.IsNullOrEmpty(t.waitReason))return No("SAME_ROUTE");
            return Route(t,dest);
        }
        AirOpsDecision Route(CampaignAirTask t,string dest) {
            CampaignPoint p,end;
            if(!Here(dest,out end))return No("TARGET_NOT_FOUND");
            bool same=t.homePlatformId==dest;
            var ok=Accept(dest,t.aircraftPrefab,t.count,t,same,true);if(!ok.allowed)return ok;
            p=At(t);string old=t.homePlatformId;
            if(!same) {
                ok=book.TryRebaseInFlight(old,dest,world.Platform(dest),world.Aircraft(t.aircraftPrefab),t.count,world.Conditions(dest));
                if(!ok.allowed)return ok;
                Touch(old,t.aircraftPrefab);Touch(dest,t.aircraftPrefab);
            }
            t.homePlatformId=dest;t.targetPlatformId=dest;t.startX=p.x;t.startY=p.y;t.endX=end.x;t.endY=end.y;SetMapPoint(t,p);
            Phase(t,AirTaskPhase.Transferring,IsNative?0:Duration(world.JourneySeconds(p,end),600));
            if(IsNative&&!((ICampaignNativeWorld)world).Home(t,dest)){
                // Native objects alone can complete a flight. Never credit a receiver on an ETA.
                t.waitReason="NATIVE_LINK_PENDING";
            }
            Sync(old,dest);return AirOpsDecision.Ok();
        }
        void IssueTicket(CampaignAirTask t){
            if(t.deckTicket!=0||!(world is ICampaignSingleDeck))return;
            long n=0;foreach(var job in book.ActiveTasks)n=Math.Max(n,job.deckTicket);t.deckTicket=checked(n+1);
        }
        bool DeckBusy(string id,CampaignAirTask except) {
            if(Capacity(CampaignResource.Deck,id)==0)return true;
            foreach(CampaignAirTask t in book.ActiveTasks)
                if(Ours(t)&&t!=except&&t.homePlatformId==id&&((DeckPhase(t)&&t.deckClaimed)||(except!=null && except.deckTicket>0 && t.deckTicket>0 && t.deckTicket<except.deckTicket)))return true;
            return false;
        }
        bool ClaimDeck(CampaignAirTask t){
            if(t.deckClaimed)return true;
            if(DeckBusy(t.homePlatformId,t)){t.waitReason="DECK_QUEUE";return false;}
            t.deckClaimed=true;t.waitReason="";return true;
        }
        // Re-check game permission before counting time, but never fabricate a landing:
        // native Recovering records exist only after the host's confirmed return receipt.
        // One gate, called at each original boundary. Preserve the original failure
        // priority: native first before the deck readout, ledger first at commit.
        AirOpsDecision LaunchGate(CampaignAirTask t,AirPlatformRoster r,AirOpsContext cond,bool committing){
            if(t.stagedControls&&!t.launchOrdered)return No("READY_HOLD");
            var native=world as ICampaignNativeWorld;
            if(!committing&&native!=null){
                var permit=native.Permit(t);if(!permit.allowed)return permit;
            }
            var gate=AirOpsRules.CanLaunchFromPlatform(r,cond);
            if(!gate.allowed)return gate;
            if(committing&&native!=null)return native.Permit(t);
            return !committing&&r.deckCooldownSeconds>0?No("DECK_BUSY"):gate;
        }
        bool DeckPermitted(CampaignAirTask t){
            AirPlatformRoster r;if(!book.TryGetPlatform(t.homePlatformId,out r)){t.waitReason="PLATFORM_NOT_FOUND";return false;}
            var cond=world.Conditions(t.homePlatformId);
            if(t.Phase!=AirTaskPhase.Launching)return true;
            var gate=LaunchGate(t,r,cond,false);
            if(!gate.allowed)t.waitReason=gate.reasonCode;
            return gate.allowed;
        }
        bool StartDeck(CampaignAirTask t){
            if(!DeckPermitted(t)){t.deckClaimed=false;t.deckTicket=0;return false;}
            IssueTicket(t);
            if(Capacity(CampaignResource.Deck,t.homePlatformId)==0){t.deckClaimed=false;t.waitReason="DECK_QUEUE";return false;}
            return ClaimDeck(t);
        }
        bool ServiceDeck(CampaignAirTask t){
            if(!StartDeck(t))return false;
            return t.remainingSeconds<=0&&Advance(t);
        }
        // Called only by the native return receipt adapter, AFTER the host confirms return.
        // No duplicate native group, no speculative inventory credit.
        public void ConfirmNativeLanding(CampaignAirTask t){
            if(!IsNative||!Ours(t)||!Flying(t))return;
            AirPlatformRoster r;if(!book.TryGetPlatform(t.homePlatformId,out r))return;
            var e=r.GetEntry(t.aircraftPrefab);if(e==null||e.inFlightCount<t.count)return;
            e.inFlightCount-=t.count;e.recoveringCount+=t.count;t.targetPlatformId=t.homePlatformId;
            Phase(t,AirTaskPhase.Recovering,OperationDuration(CampaignOperation.Landing,t,world is ICampaignSingleDeck?1:t.count));IssueTicket(t);
            // Native zero-time returns keep RC3 behavior when the serial lane is free.
            ServiceDeck(t);Sync(t.homePlatformId,"");
        }
        bool Advance(CampaignAirTask t) {
            string h=t.homePlatformId; string type=t.aircraftPrefab;
            AirPlatformRoster r; if(!book.TryGetPlatform(h,out r)){t.waitReason="PLATFORM_NOT_FOUND";return false;}
            AircraftSpec spec=world.Aircraft(type);var cond=world.Conditions(h);AirOpsDecision ok;
            switch(t.Phase) {
            case AirTaskPhase.Preparing:
                if(GroundPending(t))return false;
                ok=LaunchGate(t,r,cond,false);if(!ok.allowed){t.waitReason=ok.reasonCode;t.deckTicket=0;return false;}
                IssueTicket(t);if(DeckBusy(h,t)){t.waitReason="DECK_QUEUE";return false;}
                Phase(t,AirTaskPhase.Launching,OperationDuration(CampaignOperation.Takeoff,t,world is ICampaignSingleDeck?1:t.count));ClaimDeck(t);return true;
            case AirTaskPhase.Launching:
                ok=LaunchGate(t,r,cond,true);if(!ok.allowed){t.waitReason=ok.reasonCode;return false;}
                if(world is ICampaignSingleDeck)return AdvanceOneLaunch(t,r);
                if(IsNative){
                    var port=(ICampaignNativeWorld)world;
                    var inv=r.GetEntry(type);CampaignPoint pos;
                    if(inv==null||inv.launchingCount<t.count||!Here(h,out pos)){t.waitReason="SOURCE_NOT_FOUND";return false;}
                    var result=port.Spawn(t,pos);if(!result.allowed){t.deckClaimed=false;t.waitReason=result.reasonCode;return false;}
                    t.nativeBound=true;
                }
                ok=book.CommitLaunched(h,type,t.count);if(!ok.allowed){t.waitReason=ok.reasonCode;return false;}
                CampaignPoint here;if(Here(h,out here)){t.startX=t.endX=here.x;t.startY=t.endY=here.y;SetMapPoint(t,here);}
                Phase(t,AirTaskPhase.Airborne,0);Sync(h,"");
                if(!string.IsNullOrEmpty(t.targetPlatformId)){var flight=Route(t,t.targetPlatformId);if(!flight.allowed)t.waitReason=flight.reasonCode;}
                return true;
            case AirTaskPhase.Transferring:
                if(IsNative)return false;
                if(DeckBusy(h,t)) {t.waitReason="DECK_QUEUE";return false;}
                CampaignPoint arrived;
                if(!Here(h,out arrived)){t.waitReason="TARGET_NOT_FOUND";return false;}
                // The token must actually be at the destination on the campaign board.
                // A moved or restored destination does not receive inventory from an elapsed timer alone.
                var actual=At(t);
                if(!world.Near(actual,arrived)) {
                    t.startX=actual.x;t.startY=actual.y;t.endX=arrived.x;t.endY=arrived.y;
                    SetMapPoint(t,actual);
                    Phase(t,AirTaskPhase.Transferring,Duration(world.JourneySeconds(actual,arrived),600));return true;
                }
                ok=book.TryBeginRecovery(h,world.Platform(h),spec,t.count,cond);
                if(!ok.allowed){t.waitReason=ok.reasonCode;return false;}
                t.startX=t.endX=arrived.x;t.startY=t.endY=arrived.y;SetMapPoint(t,arrived);
                Phase(t,AirTaskPhase.Recovering,OperationDuration(CampaignOperation.Landing,t,t.count));ClaimDeck(t);Sync(h,"");return true;
            case AirTaskPhase.Recovering:
                if(world is ICampaignSingleDeck)return AdvanceOneLanding(t,r);
                ok=IsNative?AirOpsDecision.Ok():Accept(h,type,t.count,t,true,true);
                if(!ok.allowed){
                    // A closed/lost receiver cannot trap an airborne group forever.
                    AirInventoryEntry e=r.GetEntry(type);if(e!=null && e.recoveringCount>=t.count) {
                        e.recoveringCount-=t.count;e.inFlightCount+=t.count;Phase(t,AirTaskPhase.Airborne,0);t.targetPlatformId="";
                        t.waitReason=ok.reasonCode;Sync(h,"");return true;
                    } t.waitReason=ok.reasonCode;return false;
                }
                ok=book.CompleteRecoveryToRearm(h,type,t.count);if(!ok.allowed){t.waitReason=ok.reasonCode;return false;}
                InitGround(t,AirTaskPhase.Rearming);FillGround();Sync(h,"");return true;
            case AirTaskPhase.Rearming:
                if(GroundPending(t))return false;
                ok=book.CompleteRearmToReady(h,type,t.count);if(!ok.allowed){t.waitReason=ok.reasonCode;return false;}
                book.ActiveTasks.Remove(t);Sync(h,"");return true;
            default:return false;
            }
        }
        bool AdvanceOneLaunch(CampaignAirTask order,AirPlatformRoster roster){
            var inv=roster.GetEntry(order.aircraftPrefab);CampaignPoint origin;
            if(inv==null||inv.launchingCount<order.count||!Here(order.homePlatformId,out origin)){order.waitReason="SOURCE_NOT_FOUND";return false;}
            var one=order.Clone();one.count=1;one.taskId=book.AllocateTaskId("air");one.nativeBound=false;
            bool joined=false;
            if(string.IsNullOrEmpty(order.targetPlatformId))foreach(var old in book.ActiveTasks){
                if(old==order||old.waveId!=order.waveId||old.homePlatformId!=order.homePlatformId||old.Phase!=AirTaskPhase.Airborne)continue;
                if(((ICampaignSingleDeck)world).MergeLaunch(one,old,origin)){old.count++;joined=true;break;}
            }
            if(!joined){
                var permit=((ICampaignNativeWorld)world).Spawn(one,origin);
                if(!permit.allowed){order.deckClaimed=false;order.deckTicket=0;order.waitReason=permit.reasonCode;return false;}
                one.nativeBound=true;one.startX=one.endX=origin.x;one.startY=one.endY=origin.y;SetMapPoint(one,origin);
                Phase(one,AirTaskPhase.Airborne,0);book.ActiveTasks.Add(one);
            }
            book.CommitLaunched(order.homePlatformId,order.aircraftPrefab,1);
            if(--order.count==0)book.ActiveTasks.Remove(order);
            else{Phase(order,AirTaskPhase.Preparing,0);order.groundScheduled=true;order.groundCompleted=order.count;}
            Sync(one.homePlatformId,"");
            if(!joined&&!string.IsNullOrEmpty(one.targetPlatformId)){
                var decision=Route(one,one.targetPlatformId);if(!decision.allowed)one.waitReason=decision.reasonCode;
            }
            return true;
        }
        bool AdvanceOneLanding(CampaignAirTask flight,AirPlatformRoster r){
            var e=r.GetEntry(flight.aircraftPrefab);
            if(!r.isOperational||world.Conditions(r.platformId).platformDestroyed){
                if(e!=null){e.inFlightCount+=flight.count;e.recoveringCount-=flight.count;}
                Phase(flight,AirTaskPhase.Airborne,0);flight.targetPlatformId="";flight.waitReason="TARGET_NOT_FOUND";return true;
            }
            if(e==null||e.recoveringCount<flight.count){flight.waitReason="NATIVE_LINK_PENDING";return false;}
            var child=flight.Clone();child.count=1;child.nativeBound=false;child.taskId=book.AllocateTaskId("air");
            if(!((ICampaignSingleDeck)world).RecoverOne(flight,child.taskId)){flight.waitReason="NATIVE_LINK_PENDING";return false;}
            book.CompleteRecoveryToRearm(flight.homePlatformId,flight.aircraftPrefab,1);
            if(--flight.count==0)book.ActiveTasks.Remove(flight);
            else{Phase(flight,AirTaskPhase.Recovering,OperationDuration(CampaignOperation.Landing,flight,1));IssueTicket(flight);}
            InitGround(child,AirTaskPhase.Rearming);book.ActiveTasks.Add(child);FillGround();Sync(child.homePlatformId,"");return true;
        }
        // Event-time scheduler: only allocated aircraft slices and the single
        // claimed deck group per platform consume elapsed game time.
        public void Tick(float seconds) {
            if(!Finite(seconds)||seconds<0)return;
            var native=world as ICampaignNativeWorld;if(native!=null)native.Observe(this);
            if(seconds==0)return;
            float left=seconds;int cap=book.ActiveTasks.Count*9+16;
            // Finite ground capacity can require many waves. Bound work by actual
            // outstanding inventory, not only number of groups.
            foreach(var t in book.ActiveTasks)if(Ours(t))cap=(int)Math.Min(int.MaxValue,(long)cap+8L*t.count);
            for(int pass=0;pass<cap;pass++) {
                bool progress=FillGround();
                for(int i=0;i<book.ActiveTasks.Count;){
                    CampaignAirTask t=book.ActiveTasks[i];
                    if(Ours(t)&&t.Phase!=AirTaskPhase.Airborne){
                        if(DeckPhase(t)){
                            if(ServiceDeck(t))progress=true;
                        }else if(!GroundPending(t)&&t.remainingSeconds<=0&&Advance(t))progress=true;
                    }
                    if(i<book.ActiveTasks.Count&&book.ActiveTasks[i]==t)i++;
                }
                if(progress)continue;
                if(left<=0)break;
                float step=left;bool running=false;
                foreach(var t in book.ActiveTasks)if(Ours(t)&&t.Phase!=AirTaskPhase.Airborne&&t.remainingSeconds>0&&(!DeckPhase(t)||t.deckClaimed)){
                    step=Math.Min(step,t.remainingSeconds);running=true;
                }
                if(!running||step<=0){book.TickLockouts(left);break;}
                foreach(var t in book.ActiveTasks)if(Ours(t)&&t.Phase!=AirTaskPhase.Airborne&&t.remainingSeconds>0&&(!DeckPhase(t)||t.deckClaimed)){
                    if(GroundPhase(t)&&t.groundScheduled)CompleteGroundSlices(t,step);
                    else {if(!IsNative)ProgressMapLeg(t,step);t.remainingSeconds=Math.Max(0,t.remainingSeconds-step);}
                }
                book.TickLockouts(step);left=Math.Max(0,left-step);
            }
        }
        public static void Claimed(AirOpsLedger l,string id,string type,out int preparing,out int flying,out int recovery,out int rearming) {
            preparing=flying=recovery=rearming=0;
            foreach(CampaignAirTask t in l.ActiveTasks)if(Ours(t)&&t.homePlatformId==id&&t.aircraftPrefab==type) {
                if(BeforeTakeoff(t))preparing=checked(preparing+t.count);else if(Flying(t))flying=checked(flying+t.count);
                else if(t.Phase==AirTaskPhase.Recovering)recovery=checked(recovery+t.count);else if(t.Phase==AirTaskPhase.Rearming)rearming=checked(rearming+t.count);
            }
        }
        public static bool Validate(AirOpsLedger l,out string why) {
            why="Invalid campaign group/deck claim";
            var decks=new HashSet<string>(StringComparer.Ordinal);
            foreach(CampaignAirTask t in l.ActiveTasks)if(Ours(t)) {
                AirPlatformRoster r;
                if(t.count<1 || !l.TryGetPlatform(t.homePlatformId,out r) || r.GetEntry(t.aircraftPrefab)==null ||
                   string.IsNullOrEmpty(t.sourcePlatformId) || (int)t.Phase<0 || (int)t.Phase>5 || !Finite(t.startX)||!Finite(t.startY)||
                   !Finite(t.endX)||!Finite(t.endY)||(t.hasMapPosition&&(!Finite(t.mapX)||!Finite(t.mapY)))||!Finite(t.totalSeconds)||!Finite(t.remainingSeconds)||
                   t.totalSeconds<0||t.remainingSeconds<0||t.remainingSeconds>t.totalSeconds||
                   (BeforeTakeoff(t)&&t.homePlatformId!=t.sourcePlatformId)||
                   ((t.Phase==AirTaskPhase.Transferring||t.Phase==AirTaskPhase.Recovering||t.Phase==AirTaskPhase.Rearming)&&t.targetPlatformId!=t.homePlatformId))return false;
                if(t.deckClaimed&&(!DeckPhase(t)||!decks.Add(t.homePlatformId)))return false;
                if(t.groundScheduled){
                    if(!GroundPhase(t)||t.groundCompleted<0||t.groundCompleted>t.count||t.groundSlices==null)return false;
                    long allocated=t.groundCompleted;float next=0,total=0;
                    foreach(var b in t.groundSlices){
                        if(b==null||b.count<1||!Finite(b.totalSeconds)||!Finite(b.remainingSeconds)||b.totalSeconds<=0||b.remainingSeconds<=0||b.remainingSeconds>b.totalSeconds)return false;
                        allocated+=b.count;if(allocated>t.count)return false;
                        if(next==0||b.remainingSeconds<next){next=b.remainingSeconds;total=b.totalSeconds;}
                    }
                    if(t.remainingSeconds!=next||t.totalSeconds!=total)return false;
                }else if(t.groundCompleted!=0||t.groundSlices==null||t.groundSlices.Count!=0)return false;
                int p,a,c,m;
                try {Claimed(l,t.homePlatformId,t.aircraftPrefab,out p,out a,out c,out m);}catch(OverflowException){return false;}
                var e=r.GetEntry(t.aircraftPrefab);
                if(!e.campaignManaged||p>e.launchingCount||a>e.inFlightCount||c>e.recoveringCount||m>e.rearmingCount)return false;
            }
            why="";return true;
        }
    }
}
