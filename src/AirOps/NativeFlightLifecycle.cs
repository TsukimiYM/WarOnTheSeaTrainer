using System;
using System.Collections.Generic;
using UnityEngine;
using WorldMapStrategyKit;
namespace WotsAirOps {
public static partial class NativeCampaignFlights{
    public static AirOpsDecision Spawn(CampaignManager cm,CampaignAirTask t,CampaignPoint p){
        MobileMapObject existing;if(groups.TryGetValue(t.taskId,out existing)&&existing!=null)return AirOpsDecision.Ok();
        if(t.nativeBound)return AirOpsDecision.Deny("NATIVE_LINK_PENDING");
        var ui=CampaignInterface.instance;var em=EngagementManager.instance;List<string> token;string label;
        var host=Platform(cm,t.homePlatformId,out token,out label);
        if(ui==null||host==null||em==null||em.unitDataDictionary==null||em.unitAirDictionary==null||!em.unitDataDictionary.ContainsKey(t.aircraftPrefab)||!em.unitAirDictionary.ContainsKey(t.aircraftPrefab))return AirOpsDecision.Deny("NATIVE_DB");
        var prior=ui.currentMapObject;var temp=new GameObject("AirOpsNativeSpawnInput");
        try {
            var seed=temp.AddComponent<MobileMapObject>();ui.ClearNewGroupData(seed);
            seed.type=1;seed.currentFaction=0;seed.formation=5;seed.formationSpacing=50;
            seed.unitPrefabs=new List<string>();seed.paint=new List<int>();
            for(int i=0;i<t.count;i++){seed.unitPrefabs.Add(t.aircraftPrefab);seed.paint.Add(0);}
            seed.payload=new List<int>(t.payloadIndexes??new List<int>());
            seed.mobileName=em.unitDataDictionary[t.aircraftPrefab].unitName;
            var go=ui.CreateNewMobileObject(CampaignObjectType.Air,seed,new Vector2(p.x,p.y),false,token,label);
            if(go==null||go.mobileMapObject==null||!cm.playerMobile.Contains(go))throw new InvalidOperationException("Native factory did not register the aircraft.");
            var m=go.mobileMapObject;Bind(m,t);SteamAutoResume.Spawned(t,m);
            return AirOpsDecision.Ok();
        }finally{ui.currentMapObject=prior;UnityEngine.Object.Destroy(temp);}
    }
    public static bool ChangeHome(CampaignManager cm,CampaignAirTask t,string id){
        MobileMapObject m;List<string> token;string label;
        if(!groups.TryGetValue(t.taskId,out m)||m==null)return false;
        var host=Platform(cm,id,out token,out label);if(host==null)return false;
        m.createdBy=token;m.createdByDisplayName=label;
        m.autoMove=false;AutoPlayerManager.instance.ClearEscortData(m.gameObjectAnimator);cm.AirReturnToBase(m.gameObjectAnimator);return true;
    }
    public static CampaignAirTask AdoptOrFind(CampaignManager cm,MobileMapObject m){
        var prior=TaskFor(m);if(prior!=null)return prior;
        if(!AirOpsCampaignBridge.IsInitialized||cm==null||m==null||m.type!=1||m.currentFaction!=0||m.createdBy==null||m.unitPrefabs==null||m.unitPrefabs.Count<1||m.gameObjectAnimator==null||!cm.playerMobile.Contains(m.gameObjectAnimator))return null;
        string id;int i;if(m.createdBy.Count==1)id=AirPlatformId.ForAirfield(m.createdBy[0]);
        else if(m.createdBy.Count==2&&int.TryParse(m.createdBy[1],out i))id=AirPlatformId.ForShip(m.createdBy[0],i);else return null;
        var l=AirOpsCampaignBridge.Ledger;AirPlatformRoster r;
        AirOpsCampaignBridge.ReconcilePlatformsWithCampaign(cm);
        if(!l.TryGetPlatform(id,out r)||!r.isOperational)return null;
        var type=m.unitPrefabs[0];var e=r.GetOrCreateEntry(type);int prep,fly,rec,arm;CampaignAirQueue.Claimed(l,id,type,out prep,out fly,out rec,out arm);
        e.inFlightCount=Math.Max(e.inFlightCount,fly+m.unitPrefabs.Count);e.campaignManaged=true;e.nativeSnapshotValid=false;
        var t=new CampaignAirTask{taskId=l.AllocateTaskId("air"),sourcePlatformId=id,homePlatformId=id,aircraftPrefab=type,count=m.unitPrefabs.Count,
            boundMobileKey=CampaignAirQueue.Marker,Phase=m.currentCampaignAction==1?AirTaskPhase.Transferring:AirTaskPhase.Airborne,payloadIndexes=new List<int>(m.payload??new List<int>())};
        t.waveId=t.taskId;if(t.Phase==AirTaskPhase.Transferring)t.targetPlatformId=id;l.ActiveTasks.Add(t);Bind(m,t);AirOpsCampaignBridge.SyncRosterToNative(cm,id);return t;
    }
    // Recovery is a reservation, not a receipt. The native map object must remain
    // the same live player flight and at its actual assigned platform.
    static bool RecoveryPair(CampaignManager cm,CampaignAirTask t,out MobileMapObject m,out GameObjectAnimator receiver){
        m=null;receiver=null;
        if(cm==null||cm.campaignData==null||cm.playerMobile==null||t==null||!groups.TryGetValue(t.taskId,out m)||
           m==null||TaskFor(m)!=t||m.type!=1||m.currentFaction!=0||m.gameObjectAnimator==null||
           m.gameObjectAnimator.mobileMapObject!=m||!cm.playerMobile.Contains(m.gameObjectAnimator)||
           m.unitPrefabs==null||m.unitPrefabs.Count!=t.count||t.count<=0)return false;
        foreach(var p in m.unitPrefabs)if(p!=t.aircraftPrefab)return false;
        List<string> token;string label;receiver=Platform(cm,t.homePlatformId,out token,out label);
        if(receiver==null||receiver==m.gameObjectAnimator||m.createdBy==null||m.createdBy.Count!=token.Count)return false;
        for(int i=0;i<token.Count;i++)if(m.createdBy[i]!=token[i])return false;
        return true;
    }
    static bool AtReceiver(CampaignManager cm,MobileMapObject m,GameObjectAnimator receiver){
        return cm.GetDistanceInMetresBetweenMapObjects(m.gameObjectAnimator.currentMap2DLocation,receiver.currentMap2DLocation)
               <cm.campaignData.interactionDistanceMetres;
    }
    public static bool CanBeginRecovery(CampaignManager cm,CampaignAirTask task){
        MobileMapObject m;GameObjectAnimator receiver;
        return task!=null&&CampaignAirQueue.Flying(task)&&RecoveryPair(cm,task,out m,out receiver)&&AtReceiver(cm,m,receiver);
    }
    static bool ReadyForReceipt(CampaignManager cm,CampaignAirTask task){
        MobileMapObject m;GameObjectAnimator receiver;
        return task!=null&&task.Phase==AirTaskPhase.Recovering&&task.targetPlatformId==task.homePlatformId&&
               RecoveryPair(cm,task,out m,out receiver)&&AtReceiver(cm,m,receiver)&&!m.isMoving&&!m.gameObjectAnimator.isMoving;
    }
    public static bool AllowNativeMove(GameObjectAnimator go){
        var task=go==null?null:TaskFor(go.mobileMapObject);
        // The aircraft can be re-routed if it really left the receiver; while a
        // valid recovery is reserved, native route commands cannot interrupt it.
        if(task==null||task.Phase!=AirTaskPhase.Recovering)return true;
        return !ReadyForReceipt(CampaignManager.instance,task);
    }
    static void RecheckRecovery(CampaignManager cm,CampaignAirTask task){
        if(task.Phase!=AirTaskPhase.Recovering||ReadyForReceipt(cm,task))return;
        MobileMapObject m;GameObjectAnimator receiver;
        bool paired=RecoveryPair(cm,task,out m,out receiver);
        bool away=paired&&!AtReceiver(cm,m,receiver);
        AirPlatformRoster r;
        if(!AirOpsCampaignBridge.Ledger.TryGetPlatform(task.homePlatformId,out r))return;
        if(!SteamRecovery.Release(task,r.GetEntry(task.aircraftPrefab),away))return;
        AirOpsCampaignBridge.SyncRosterToNative(cm,task.homePlatformId);
        // A moving platform invalidates the previous arrival. Delegate the
        // renewed return to the stock map command, and await a new receipt.
        if(away&&!m.isMoving&&!m.gameObjectAnimator.isMoving)cm.AirReturnToBase(m.gameObjectAnimator);
    }
    public static void Observe(CampaignManager cm){
        var ledger=AirOpsCampaignBridge.Ledger;
        for(int i=ledger.ActiveTasks.Count-1;i>=0;i--){
            var t=ledger.ActiveTasks[i];if(!CampaignAirQueue.Ours(t))continue;
            if(!CampaignAirQueue.Flying(t)&&t.Phase!=AirTaskPhase.Recovering)continue;MobileMapObject m;
            if(!groups.TryGetValue(t.taskId,out m)||m==null){t.waitReason="NATIVE_LINK_PENDING";continue;}
            if(m.gameObjectAnimator!=null){var p=m.gameObjectAnimator.currentMap2DLocation;t.hasMapPosition=true;t.mapX=p.x;t.mapY=p.y;}
            if(m.unitPrefabs!=null&&m.unitPrefabs.Count<t.count)Loss(cm,t,t.count-m.unitPrefabs.Count);
            if(t.count<=0)continue;
            RecheckRecovery(cm,t);
            if(m.currentCampaignAction==1&&t.Phase==AirTaskPhase.Airborne){t.targetPlatformId=t.homePlatformId;t.Phase=AirTaskPhase.Transferring;t.remainingSeconds=t.totalSeconds=0;t.waitReason="";}
        }
    }
    internal static void RecordLoss(CampaignManager cm,CampaignAirTask t,int n){Loss(cm,t,Math.Min(n,t.count));}
    static void Loss(CampaignManager cm,CampaignAirTask t,int n){
        var l=AirOpsCampaignBridge.Ledger;AirPlatformRoster r;if(n<=0||!l.TryGetPlatform(t.homePlatformId,out r))return;
        var e=r.GetEntry(t.aircraftPrefab);if(e==null)return;if(t.Phase==AirTaskPhase.Recovering)e.recoveringCount=Math.Max(0,e.recoveringCount-n);else e.inFlightCount=Math.Max(0,e.inFlightCount-n);t.count-=n;
        if(t.count<=0){l.ActiveTasks.Remove(t);MobileMapObject m;if(groups.TryGetValue(t.taskId,out m)){if(m!=null)links.Remove(m);groups.Remove(t.taskId);}}
        AirOpsCampaignBridge.SyncRosterToNative(cm,t.homePlatformId);
    }
    // Observation only: stock weather has already chosen and split the native groups.
    // Divide the existing in-flight claim; no inventory is issued or consumed here.
    public static void SplitReceipt(MobileMapObject returning,MobileMapObject original) {
        var t=TaskFor(original);if(t==null||!CampaignAirQueue.Flying(t)||returning==null||TaskFor(returning)!=null||
            original.unitPrefabs==null||returning.unitPrefabs==null||original.unitPrefabs.Count<1||returning.unitPrefabs.Count<1||
            (long)original.unitPrefabs.Count+returning.unitPrefabs.Count!=t.count)return;
        var l=AirOpsCampaignBridge.Ledger;var child=t.Clone();child.taskId=l.AllocateTaskId("air");
        t.count=original.unitPrefabs.Count;child.count=returning.unitPrefabs.Count;
        child.targetPlatformId=child.homePlatformId;child.Phase=AirTaskPhase.Transferring;child.totalSeconds=child.remainingSeconds=0;child.waitReason="";
        if(returning.gameObjectAnimator!=null){var p=returning.gameObjectAnimator.currentMap2DLocation;child.hasMapPosition=true;child.mapX=p.x;child.mapY=p.y;}
        l.ActiveTasks.Add(child);Bind(returning,child);
    }
    public static void Removing(GameObjectAnimator go){
        var m=go==null?null:go.mobileMapObject;var t=TaskFor(m);if(t==null)return;
        if(CampaignAirQueue.Flying(t)||t.Phase==AirTaskPhase.Recovering)Loss(CampaignManager.instance,t,t.count);
        links.Remove(m);groups.Remove(t.taskId);
    }
    public static bool MergeLaunch(CampaignAirTask wave,CampaignAirTask existing,CampaignPoint p){
        MobileMapObject m;
        if(existing.Phase!=AirTaskPhase.Airborne || existing.targetPlatformId!="" || !groups.TryGetValue(existing.taskId,out m)||m==null||m.gameObjectAnimator==null||
           m.gameObjectAnimator.isMoving||m.isMoving||m.autoMove||m.escortingThisGOA!=null||m.currentCampaignAction!=0||m.unitPrefabs.Count>=Config.instance.maxInFlight)return false;
        var pos=m.gameObjectAnimator.currentMap2DLocation;
        if(Math.Abs(pos.x-p.x)>0.000001f||Math.Abs(pos.y-p.y)>0.000001f)return false;
        // Only join untouched native roster shapes. Once the host adds per-member
        // state, create another genuine group instead of guessing how to clone it.
        if(m.paint==null||m.paint.Count!=m.unitPrefabs.Count||
           Has(m.unitInstances)||Has(m.unitDisplayNames)||Has(m.cellVariables)||Has(m.ammunitionRemaining)||
           Has(m.currentAircraft)||Has(m.aircraftCooldown)||Has(m.cargo)||Has(m.bombardments)||Has(m.speedModifier))return false;
        m.unitPrefabs.Add(wave.aircraftPrefab); m.paint.Add(0);return true;
    }
    static bool Has<T>(List<T> a){return a!=null&&a.Count!=0;}
    static void RemoveMember<T>(List<T> list,int n){if(list!=null&&list.Count==n)list.RemoveAt(n-1);}
    public static bool RecoverOne(CampaignAirTask task,string serviceId){
        MobileMapObject m;
        if(!ReadyForReceipt(CampaignManager.instance,task)||!groups.TryGetValue(task.taskId,out m)||m==null)return false;
        SteamAutoResume.Recovered(task,m,serviceId);
        if(task.count==1){
            links.Remove(m);groups.Remove(task.taskId);
            CampaignInterface.instance.DestroyMapMobileObject(m.gameObjectAnimator);
        }else{
            int n=m.unitPrefabs.Count;m.unitPrefabs.RemoveAt(n-1);
            RemoveMember(m.paint,n);RemoveMember(m.unitInstances,n);RemoveMember(m.unitDisplayNames,n);
            RemoveMember(m.cellVariables,n);RemoveMember(m.ammunitionRemaining,n);RemoveMember(m.currentAircraft,n);
            RemoveMember(m.aircraftCooldown,n);RemoveMember(m.cargo,n);RemoveMember(m.bombardments,n);RemoveMember(m.speedModifier,n);
        }
        return true;
    }
}}
