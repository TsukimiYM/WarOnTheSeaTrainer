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
            seed.payload=new List<int>(t.payloadIndexes??new List<int>());seed.payloadHeight=t.nativeSpawnHeight;
            seed.createdByGOA=host;seed.createInterval=0f;seed.mobileName=em.unitDataDictionary[t.aircraftPrefab].unitName;
            var go=ui.CreateNewMobileObject(false,CampaignObjectType.Air,seed,new Vector2(p.x,p.y),false,token,label);
            if(go==null||go.mobileMapObject==null||!cm.playerMobile.Contains(go))throw new InvalidOperationException("Native factory did not register the aircraft.");
            var m=go.mobileMapObject;Bind(m,t);m.createTimer=0f;m.speedLevel=7;cm.GetMobileMapObjectSpeed(m);
            return AirOpsDecision.Ok();
        }finally{ui.currentMapObject=prior;UnityEngine.Object.Destroy(temp);}
    }
    public static bool ChangeHome(CampaignManager cm,CampaignAirTask t,string id){
        MobileMapObject m;List<string> token;string label;
        if(!groups.TryGetValue(t.taskId,out m)||m==null)return false;
        var host=Platform(cm,id,out token,out label);if(host==null)return false;
        m.createdBy=token;m.createdByGOA=host;m.createdByDisplayName=label;
        cm.AirAttemptLand(m.gameObjectAnimator);return true;
    }
    public static void Observe(CampaignManager cm){
        var ledger=AirOpsCampaignBridge.Ledger;
        for(int i=ledger.ActiveTasks.Count-1;i>=0;i--){
            var t=ledger.ActiveTasks[i];if(!CampaignAirQueue.Ours(t))continue;
            if(!CampaignAirQueue.Flying(t))continue;MobileMapObject m;
            if(!groups.TryGetValue(t.taskId,out m)||m==null){t.waitReason="NATIVE_LINK_PENDING";continue;}
            if(m.gameObjectAnimator!=null){var p=m.gameObjectAnimator.currentMap2DLocation;t.hasMapPosition=true;t.mapX=p.x;t.mapY=p.y;}
            if(m.unitPrefabs!=null&&m.unitPrefabs.Count<t.count)Loss(cm,t,t.count-m.unitPrefabs.Count);
            if(t.count<=0)continue;
            if(m.currentCampaignAction==1&&t.Phase==AirTaskPhase.Airborne){t.targetPlatformId=t.homePlatformId;t.Phase=AirTaskPhase.Transferring;t.remainingSeconds=t.totalSeconds=0;t.waitReason="";}
        }
    }
    static void Loss(CampaignManager cm,CampaignAirTask t,int n){
        var l=AirOpsCampaignBridge.Ledger;AirPlatformRoster r;if(n<=0||!l.TryGetPlatform(t.homePlatformId,out r))return;
        var e=r.GetEntry(t.aircraftPrefab);if(e==null)return;e.inFlightCount=Math.Max(0,e.inFlightCount-n);t.count-=n;
        if(t.count<=0)l.ActiveTasks.Remove(t);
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
        if(CampaignAirQueue.Flying(t))Loss(CampaignManager.instance,t,t.count);
        links.Remove(m);groups.Remove(t.taskId);
    }
    static void Landed(CampaignManager cm,MobileMapObject m,CampaignAirTask t){
        int n=m.unitPrefabs.Count;if(n<t.count)Loss(cm,t,t.count-n);
        if(t.count<=0)return;
        new CampaignAirQueue(AirOpsCampaignBridge.Ledger,new CampaignAirWorld(cm)).ConfirmNativeLanding(t);
    }
    public static void ReturnField(CampaignManager cm,MobileMapObject m,int n,bool lost){
        var t=TaskFor(m);cm.SetAircraftReturnedToLocation(m,n,lost);if(t!=null&&!lost&&CampaignAirQueue.Flying(t))Landed(cm,m,t);
    }
    public static bool ReturnShip(CampaignManager cm,MobileMapObject m,MobileMapObject ship){
        var t=TaskFor(m);if(t==null)return cm.SetAircraftReturnedToShip(m,ship);
        if(ship==null||m.createdBy==null||m.createdBy.Count<2)return false;
        UnitData data;if(!EngagementManager.instance.unitDataDictionary.TryGetValue(m.createdBy[0],out data))return false;
        // An adopted foreign type has no original slot; native IndexOf would be -1.
        int shipIndex,instance;if(!int.TryParse(m.createdBy[1],out instance)||(shipIndex=cm.GetIndexOfShipInMobileMapObject(ship,m.createdBy[0],instance))<0)return false;
        var types=ExtendedAirAdapter.Types(data,ship,shipIndex);
        if(types!=null&&types.Contains(t.aircraftPrefab)&&!cm.SetAircraftReturnedToShip(m,ship))return false;
        if(CampaignAirQueue.Flying(t))Landed(cm,m,t);return true;
    }
}}
