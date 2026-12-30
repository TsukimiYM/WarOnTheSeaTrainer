// Copyright (C) 2026 TsukimiYM | GPL-3.0-only with Host Application Linking Exception
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using HarmonyLib;
using UnityEngine;

namespace WotsTrainer109A
{
    // Per-ship sensor, secondary weapon and AA coordination.
    internal static class ConsumableCoordination
    {
        private sealed class Search
        {
            internal readonly HashSet<Unit> Contacts=new HashSet<Unit>();
            internal bool Sonar,Radar;
        }
        private static readonly Dictionary<Unit, Search> search=new Dictionary<Unit, Search>();
        private static readonly HashSet<Unit> activeAir=new HashSet<Unit>();
        // Immutable reference snapshots are published only on the main-thread lifecycle path.
        private static volatile Unit[] airView=new Unit[0];
        private static void PublishAir()
        {
            var copy=new Unit[activeAir.Count];activeAir.CopyTo(copy);airView=copy;
        }
        internal static bool AirEnabled { get { return airView.Length!=0; } }
        internal static bool AirEnabledFor(Unit u)
        {
            var copy=airView;
            for(int i=0;i<copy.Length;i++)if(ReferenceEquals(copy[i],u))return true;
            return false;
        }
        private static readonly HashSet<MapTorpedo> temporaryMarkers=new HashSet<MapTorpedo>();
        private static readonly List<Unit> leaving=new List<Unit>();
        private static readonly List<MapTorpedo> markerLeaving=new List<MapTorpedo>();
        private sealed class Tint
        {
            internal GameObject Instance;
            internal ParticleSystem[] Parts;
            internal ParticleSystem.MinMaxGradient[] Old;
            internal float Until;
        }
        private static readonly Color cloudRed=new Color(1f,.16f,.10f,.85f);
        private static readonly List<Tint> tints=new List<Tint>(64);
        private const int VisualLimit=64;
        private static GameObject visualTemplate;
        private static bool visualValidated, visualSafe;
        private static float visualLifetime, visualRadius;
        private static MethodInfo updateContact, nativeDetect;
        private static bool searchInstalled, decorationInstalled;
        private static float next;
        private static int mainThread;
        [ThreadStatic] private static Unit visualOwner;
        [ThreadStatic] private static int visualCalibre;
        internal static void Install(Harmony h)
        {
            mainThread=Thread.CurrentThread.ManagedThreadId;
            try
            {
                updateContact=AccessTools.Method(typeof(SensorManager),"ContactUpdate",new[]{typeof(Unit),typeof(Unit),typeof(ContactChange)});
                nativeDetect=AccessTools.Method(typeof(SensorManager),"CanDectectUnit",new[]{typeof(Unit),typeof(Unit)});
                searchInstalled=updateContact!=null && nativeDetect!=null;
                if(searchInstalled)h.Patch(nativeDetect,postfix:new HarmonyMethod(typeof(ConsumableCoordination),"RevealPair"));
            }
            catch(Exception){searchInstalled=false;}
            try
            {
                var e=AccessTools.Method(typeof(Ammunition),"ExplodeAmmunition",new[]{typeof(GameObject),typeof(bool),typeof(bool),typeof(Unit)});
                var p=AccessTools.Method(typeof(ObjectPoolManager),"CreatePooled",new[]{typeof(GameObject),typeof(Vector3),typeof(Quaternion)});
                if(e==null||p==null)return;
                h.Patch(e,prefix:new HarmonyMethod(typeof(ConsumableCoordination),"BeforeExistingVisual"),
                    finalizer:new HarmonyMethod(typeof(ConsumableCoordination),"AfterExistingVisual"));
                h.Patch(p,postfix:new HarmonyMethod(typeof(ConsumableCoordination),"AddDecorations"));
                decorationInstalled=true;
                RedCloudZones.Install();
            }
            catch(Exception){decorationInstalled=false;}
        }
        private static bool Living(Unit u)
        {
            return u!=null&&!u.isDestroyed&&!u.isParked&&u.gameObject.activeInHierarchy&&u.unitSea!=null;
        }
        // The national preset is selected in NationalDeck; equipment, registration and live ownership
        // remain separate prerequisites when a player explicitly equips a different nation's game skill.
        private static bool RegisteredHull(Unit u)
        {
            string nation;
            return Living(u)&&u.faction==Faction.Player&&BattleConsumables.TryResolveHullNation(u,out nation);
        }
        internal static float Radius(UnitSubType type)
        {
            switch(type)
            {
                case UnitSubType.Destroyer:
                case UnitSubType.Destroyer_Escort:return 5f;
                case UnitSubType.Light_Cruiser:
                case UnitSubType.Heavy_Cruiser:
                case UnitSubType.Battlecruiser:
                case UnitSubType.Battleship:return 6f;
                default:return 0f;
            }
        }
        private static bool NativeSonar(Unit u)
        {
            // Read the shared registered template, not the per-unit potentially boosted clone.
            UnitData data;
            var d=EngagementManager.instance.unitDataDictionary;
            return d!=null&&d.TryGetValue(u.name,out data)&&data!=null&&
                (data.passiveSonarStrength>0f||data.activeSonarStrength>0f);
        }
        private static bool IsPureVisual(GameObject fx)
        {
            if(fx==null||fx.GetComponentInChildren<ParticleSystem>(true)==null||
                fx.GetComponentInChildren<Collider>(true)!=null||fx.GetComponentInChildren<Rigidbody>(true)!=null)return false;
            var timer=fx.GetComponent<TimerToDestroy>();
            if(timer==null||!(timer.destroyAfterSec>0f&&timer.destroyAfterSec<=15f))return false;
            foreach(var p in fx.GetComponentsInChildren<ParticleSystem>(true))
                if(p.collision.enabled||p.trigger.enabled)return false;
            foreach(var component in fx.GetComponentsInChildren<MonoBehaviour>(true))
                if(component==null||!(component is TimerToDestroy||component is ParentToDynamicTransform||
                    component is FloatingOriginParticle||component is ParticleWindDirector))return false;
            return true;
        }
        private static GameObject Flak()
        {
            GameObject fx;
            return Library.instance!=null&&Library.instance.particleEffectsDictionary!=null&&
                Library.instance.particleEffectsDictionary.TryGetValue("flakBurst",out fx)?fx:null;
        }
        private static bool CanOfferSecondary(Unit u) { return RegisteredHull(u) && ConsumablePrecision.CanOffer(u); }
        internal static bool Offered(Unit u,int id)
        {
            if(id==6)return CanOfferSecondary(u);
            if(id==NationalDeck.Radar)return searchInstalled&&RegisteredHull(u)&&u.unitData.unitSubtype!=UnitSubType.Submarine;
            if(id==7)return searchInstalled&&RegisteredHull(u)&&Radius(u.unitData.unitSubtype)>0f&&NativeSonar(u);
            if(id!=5||!RegisteredHull(u)||u.weapons==null)return false;
            // The native game has two independent AA paths. A visual prefab is optional for
            // the existing per-ship gameplay boost; the normal surface-ammo list is unrelated.
            bool dual=false;
            foreach(var w in u.weapons)
            {
                if(w==null||w.parentUnit!=u)continue;
                var particles=w as WeaponAAA;
                if(particles!=null&&particles.aaaParticles!=null)
                    foreach(var part in particles.aaaParticles)if(part!=null)return true;
                var mount=w as WeaponMount;
                if(mount!=null&&mount.ammoType==AmmoType.Shell&&mount.mountData!=null&&mount.mountData.isDualPurpose)dual=true;
            }
            if(dual)
            {
                var ammoTable=EngagementManager.instance.ammunitionDictionary;GameObject prefab;
                if(ammoTable!=null&&ammoTable.TryGetValue("aaa_shell",out prefab)&&prefab!=null)
                {
                    var ammo=prefab.GetComponent<Ammunition>();
                    return ammo!=null&&ammo.shellType==ShellType.AAA&&ammo.ammunitionTimer!=null;
                }
            }
            return false;
        }
        internal static bool Begin(Unit u,int id)
        {
            if(!Offered(u,id))return false;
            if(id==5){activeAir.Add(u);PublishAir();return true;}
            if(id==6)return ConsumablePrecision.Begin(u);
            if(id==7||id==NationalDeck.Radar)
            {
                Search line;if(!search.TryGetValue(u,out line))search.Add(u,line=new Search());
                if(id==7)line.Sonar=true;else line.Radar=true;
                next=0;Tick(BattleConsumables.Now);return true;
            }
            return false;
        }
        private static bool InRange(Unit a,Unit b,float km)
        {
            return Living(a)&&Living(b)&&Utilities.GetDistanceInKilometers(a.transform.position,b.transform.position,true)<=km;
        }
        private static bool Covered(Unit owner,Unit other,Search line,float sonarRadius)
        {
            if(!Living(other)||other.faction!=Faction.Enemy)return false;
            float radius=sonarRadius;
            // Reuse the stock surfaced flag/surface cutoff. Smoke never blocks this map reveal.
            if(line.Radar&&!other.unitSea.isUnitSubmerged(-.5f))radius=24f;
            return radius>0f&&InRange(owner,other,radius);
        }
        private static float SonarRadius(Unit u,Search line)
        { return line.Sonar&&NativeSonar(u)?Radius(u.unitData.unitSubtype):0f; }
        private static void RevealPair(Unit observingUnit,Unit contactUnit,ref bool __result)
        {
            if(!searchInstalled||Thread.CurrentThread.ManagedThreadId!=mainThread||search.Count==0||
                __result||observingUnit==null||contactUnit==null||contactUnit.faction!=Faction.Enemy)return;
            Search line;
            if(search.TryGetValue(observingUnit,out line)&&Living(observingUnit)&&
                Covered(observingUnit,contactUnit,line,SonarRadius(observingUnit,line)))__result=true;
        }
        private static void ReleaseContact(Unit observer,Unit contact)
        {
            if(contact==null||contact.detectedBy==null||!contact.detectedBy.Contains(observer))return;
            var sensor=SensorManager.instance;
            if(sensor==null)return;
            // At release, let original game evaluate this contributor. Never clear other observers.
            if(Living(observer)&&Living(contact)&&(bool)nativeDetect.Invoke(sensor,new object[]{observer,contact}))return;
            contact.detectedBy.Remove(observer);
            if(contact.detectedBy.Count==0&&contact.detected&&Living(contact)&&observer!=null)
                updateContact.Invoke(sensor,new object[]{observer,contact,ContactChange.Lost});
        }
        private static void Refresh(Unit observer,Search line)
        {
            var sensor=SensorManager.instance;var m=EngagementManager.instance;
            if(sensor==null||m==null||m.otherUnits==null||EngagementAI.instance==null)return;
            float r=SonarRadius(observer,line);
            leaving.Clear();
            foreach(var c in line.Contacts)
                if(!Covered(observer,c,line,r))leaving.Add(c);
            foreach(var c in leaving){line.Contacts.Remove(c);ReleaseContact(observer,c);}
            foreach(var c in m.otherUnits)
            {
                if(!Covered(observer,c,line,r)||c.detectedBy==null)continue;
                // Track both an existing and newly virtual contribution, so each is evaluated natively on expiry.
                line.Contacts.Add(c);
                if(!c.detectedBy.Contains(observer))
                {
                    c.detectedBy.Add(observer);
                    EngagementAI.instance.OnDetectUnit(observer,c);
                }
                if(!c.previouslyDetected||!c.detected)
                    updateContact.Invoke(sensor,new object[]{observer,c,c.previouslyDetected?ContactChange.Regained:ContactChange.New});
            }
        }
        private static bool MarkerWanted(MapTorpedo marker)
        {
            if(marker==null||marker.ammoTorpedo==null)return false;
            foreach(var s in search)
                if(s.Value.Sonar&&Living(s.Key)&&Utilities.GetDistanceInKilometers(s.Key.transform.position,marker.ammoTorpedo.transform.position,true)<=4f)return true;
            return false;
        }
        private static void RefreshMarkers()
        {
            markerLeaving.Clear();
            foreach(var marker in temporaryMarkers)
                if(marker==null||marker.playerDetected||!MarkerWanted(marker))markerLeaving.Add(marker);
            foreach(var marker in markerLeaving)
            {
                temporaryMarkers.Remove(marker);
                if(marker!=null&&!marker.playerDetected)marker.gameObject.SetActive(false);
            }
            if(search.Count==0||Map.instance==null||Map.instance.allMapTorpedoes==null)return;
            foreach(var marker in Map.instance.allMapTorpedoes)
                if(marker!=null&&!marker.playerDetected&&MarkerWanted(marker))
                {
                    if(!marker.gameObject.activeSelf){temporaryMarkers.Add(marker);marker.gameObject.SetActive(true);}
                }
        }
        internal static void End(Unit u,int id)
        {
            if(id==5){activeAir.Remove(u);PublishAir();return;}
            if(id==6){ConsumablePrecision.End(u);return;}
            Search line;
            if((id!=7&&id!=NationalDeck.Radar)||ReferenceEquals(u,null)||!search.TryGetValue(u,out line))return;
            if(id==7)line.Sonar=false;else line.Radar=false;
            if((line.Sonar||line.Radar)&&Living(u))
            {
                Refresh(u,line);RefreshMarkers();return;
            }
            search.Remove(u);
            foreach(var c in line.Contacts)ReleaseContact(u,c);
            RefreshMarkers();
        }
        internal static void Tick(float now)
        {
            if(Thread.CurrentThread.ManagedThreadId!=mainThread)return;
            RetireVisuals(now);
            RedCloudZones.Tick(now);
            if(now<next||search.Count==0)return;
            next=now+.25f;
            foreach(var kv in search)if(Living(kv.Key))Refresh(kv.Key,kv.Value);
            RefreshMarkers();
        }
        internal static void Reset()
        {
            // Scene reset may run while native scene data is already gone. No invocation on dead objects.
            search.Clear();activeAir.Clear();PublishAir();ConsumablePrecision.Reset();ResetVisuals();RedCloudZones.Reset();PlayerAirDefense.Reset();visualOwner=null;visualCalibre=0;next=0f;
            foreach(var marker in temporaryMarkers)
                if(marker!=null&&!marker.playerDetected)marker.gameObject.SetActive(false);
            temporaryMarkers.Clear();leaving.Clear();markerLeaving.Clear();
        }
        private struct VisualState { internal Unit Owner; internal int Calibre; }
        private static void BeforeExistingVisual(Ammunition __instance,GameObject particleFX,out VisualState __state)
        {
            __state=new VisualState{Owner=visualOwner,Calibre=visualCalibre};visualOwner=null;visualCalibre=0;
            bool tagged=PlayerAirDefense.ConsumeDfaaShell(__instance);
            if(!decorationInstalled||Thread.CurrentThread.ManagedThreadId!=mainThread||(activeAir.Count==0&&!tagged))return;
            if(__instance!=null&&__instance.shellType==ShellType.AAA&&__instance.airTarget&&particleFX!=null&&
                particleFX==Flak()&&__instance.firedByUnit!=null&&__instance.firedByUnit.faction==Faction.Player&&
                (activeAir.Contains(__instance.firedByUnit)||tagged))
            {
                visualOwner=__instance.firedByUnit;
                visualCalibre=__instance.calibre;
            }
        }
        private static Exception AfterExistingVisual(Exception __exception,VisualState __state)
        {
            visualOwner=__state.Owner;visualCalibre=__state.Calibre;return __exception;
        }
        // An event has ended when its private visual clock reaches the verified prefab lifetime.
        // The native object can be reused by a different ship before our clock expires.
        // Restore on checkout as well as expiry; never write the prefab, material or audio.
        private static void RestoreTints(float now,GameObject checkout)
        {
            for(int i=tints.Count-1;i>=0;i--)
            {
                var t=tints[i];
                if(t.Instance!=null&&t.Instance!=checkout&&now<t.Until&&t.Instance.activeInHierarchy)continue;
                if(t.Instance!=null)for(int k=0;k<t.Parts.Length;k++)
                    if(t.Parts[k]!=null){var main=t.Parts[k].main;main.startColor=t.Old[k];}
                tints.RemoveAt(i);
            }
        }
        private static void TintNative(GameObject instance,float until)
        {
            if(instance==visualTemplate||tints.Count>=VisualLimit)return;
            var ps=instance.GetComponentsInChildren<ParticleSystem>(true);
            if(ps.Length==0||ps.Length>32)return;
            var t=new Tint{Instance=instance,Parts=ps,Old=new ParticleSystem.MinMaxGradient[ps.Length],Until=until};
            for(int k=0;k<ps.Length;k++)t.Old[k]=ps[k].main.startColor;
            tints.Add(t);
            for(int k=0;k<ps.Length;k++){var main=ps[k].main;main.startColor=cloudRed;}
        }
        private static void RetireVisuals(float now)
        {
            if(Thread.CurrentThread.ManagedThreadId!=mainThread)return;
            RestoreTints(now,null);
        }
        private static void ResetVisuals()
        {
            RestoreTints(float.PositiveInfinity,null);
            visualTemplate=null;visualValidated=visualSafe=false;visualLifetime=0f;visualRadius=0f;
            visualOwner=null;visualCalibre=0;
        }
        private static void AddDecorations(GameObject prefab,Vector3 position,Quaternion rotation,GameObject __result)
        {
            if(Thread.CurrentThread.ManagedThreadId!=mainThread||__result==null)return;
            if(prefab==visualTemplate)
            {
                if(tints.Count!=0)RestoreTints(BattleConsumables.Now,__result);
                RedCloudZones.OnVisualReused(__result);
            }
            if(visualOwner==null||prefab!=Flak())return;
            // One original pooled visual event, never recursive, never a game projectile.
            Unit owner=visualOwner;int calibre=visualCalibre;
            visualOwner=null;visualCalibre=0;
            float now=BattleConsumables.Now;
            try
            {
                if(!visualValidated||visualTemplate!=prefab)
                {
                    ResetVisuals();
                    visualTemplate=prefab;
                    visualSafe=IsPureVisual(prefab);
                    var timer=prefab.GetComponent<TimerToDestroy>();
                    visualLifetime=timer!=null&&timer.destroyAfterSec>0f&&timer.destroyAfterSec<=15f?timer.destroyAfterSec:2.8f;
                    visualRadius=RedCloudZones.MeasureVisualRadius(prefab);
                    visualValidated=true;
                }
                if(visualSafe)
                {
                    RetireVisuals(now);
                    TintNative(__result,now+visualLifetime);
                }
                RedCloudZones.Spawn(owner,calibre,visualSafe?__result:null,position,now,visualLifetime,visualRadius);
            }
            catch(Exception)
            {
                // Release the current visual state if a pooled effect fails.
                decorationInstalled=false;
                ResetVisuals();
            }
        }
    }
}
