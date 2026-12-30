// Copyright (C) 2026 TsukimiYM | GPL-3.0-only with Host Application Linking Exception (see LICENSE and LICENSE-EXCEPTION.md)
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using UnityEngine;

namespace WotsTrainer109A
{
    // Virtual movement modifiers are read at the native calculation sites, never persisted to UnitData.
    // The snapshot is published by the main thread and only compared by managed reference in worker reads.
    internal static class ConsumableMobility
    {
        // The stock flag provides the actual game effect. Additional emitters are cosmetic,
        // finite and owned by this lease only; no updates allocate further particles/objects.
        private const int MaxEmitters=48,ParticlesPerEmitter=32;
        private static int emitterCount;
        private sealed class SmokeLease
        {
            internal readonly List<GameObject> Visuals=new List<GameObject>();
            internal bool NativeWanted,NativeTouched;
            internal float OldTotal;
        }
        private static readonly Dictionary<Unit,SmokeLease> smokeObjects=new Dictionary<Unit,SmokeLease>();
        private static bool nativeSmokeBound,ownNativeCall;
        private static bool movementBound,navigationBound;
        private static GameObject checkedSmokePrefab;
        private static bool smokePrefabSafe;

        internal static void Install(Harmony h)
        {
            movementBound=navigationBound=false;
            h.Patch(AccessTools.Method(typeof(UnitSea),"UpdateMovementData",new[]{typeof(float)}),
                transpiler:new HarmonyMethod(typeof(ConsumableMobility),nameof(Movement)));
            h.Patch(AccessTools.Method(typeof(CombatInterface),"SetUnitNavigationPanel",Type.EmptyTypes),
                transpiler:new HarmonyMethod(typeof(ConsumableMobility),nameof(Navigation)));
            var native=AccessTools.Method(typeof(UnitSea),"LaySmoke",new[]{typeof(bool)});
            nativeSmokeBound=native!=null;
            if(nativeSmokeBound)h.Patch(native,prefix:new HarmonyMethod(typeof(ConsumableMobility),nameof(NativeSmokeRequest)));
        }

        internal static bool Offered(Unit u,bool smoke)
        {
            if(u==null||u.isDestroyed||u.unitSea==null||u.unitData==null||u.unitData.unitSubtype==UnitSubType.Submarine)return false;
            if(!smoke)return movementBound&&navigationBound;
            return nativeSmokeBound&&u.unitAISea!=null&&u.unitSea.funnelSmoke!=null&&
                u.unitSea.funnelSmoke.Length>0&&u.unitSea.funnelSmoke[0]!=null&&
                SmokePrefab(false)!=null&&Library.instance.smokeCollider!=null&&
                u.unitData.length>0f&&!float.IsInfinity(u.unitData.length)&&u.unitData.width>0f&&!float.IsInfinity(u.unitData.width);
        }
        internal static bool Begin(Unit u,bool smoke,bool emergency=false)
        {
            if(!Offered(u,smoke))return false;
            if(smoke)return StartSmoke(u);
            if(EngineBoostState.Start(u,emergency))RefreshSelected(u);
            return true;
        }
        internal static void End(Unit u,bool smoke)
        {
            if(ReferenceEquals(u,null))return;
            if(smoke)
            {
                SmokeLease lease;
                if(smokeObjects.TryGetValue(u,out lease))
                {
                    smokeObjects.Remove(u);
                    DisposeSmoke(u,lease);
                }
                return;
            }
            if(EngineBoostState.Stop(u))RefreshSelected(u);
        }
        internal static void Reset()
        {
            // Publish the empty snapshot before destroying Unity resources.
            EngineBoostState.Reset();
            // Snapshot only when clearing battle; End removes the associated lease.
            foreach(var u in new List<Unit>(smokeObjects.Keys))End(u,true);
            emitterCount=0;checkedSmokePrefab=null;smokePrefabSafe=false;
        }

        internal static float Limit(float basis,Unit u){return EngineBoostState.Limit(basis,u);}
        internal static float Approach(float current,float wanted,float change,Unit u)
        {return EngineBoostState.Approach(current,wanted,change,u);}
        private static void RefreshSelected(Unit u)
        {
            var ui=CombatInterface.instance;
            if(u==null||ui==null||ui.currentUnit!=u||ui.speedChange==null||u.unitData==null)return;
            // No template field or speed/turn command is restored from an old snapshot.
            // Selection changes and existing F8 refreshes use the navigation transpiler too.
            ui.speedChange.maxValue=Limit(u.unitData.maxSpeed,u);
        }
        private static bool Field(CodeInstruction i,OpCode op,string name,Type owner)
        {
            var f=i.operand as FieldInfo;
            return i.opcode==op&&f!=null&&f.Name==name&&f.DeclaringType==owner;
        }
        private static void LoadUnitThenCall(List<CodeInstruction> list,int i,MethodInfo helper,FieldInfo selected,bool before)
        {
            int at=before?i:i+1;
            var load=new CodeInstruction(OpCodes.Ldarg_0);
            if(before)
            {
                load.labels.AddRange(list[i].labels);list[i].labels.Clear();
                load.blocks.AddRange(list[i].blocks);list[i].blocks.Clear();
                list[i]=load;
            }
            else list.Insert(at,load);
            if(selected!=null)list.Insert(++at,new CodeInstruction(OpCodes.Ldfld,selected));
            list.Insert(at+1,new CodeInstruction(OpCodes.Call,helper));
        }
        private static IEnumerable<CodeInstruction> Movement(IEnumerable<CodeInstruction> source)
        {
            var code=new List<CodeInstruction>(source);
            var limits=new List<int>();var transitions=new List<int>();var grounded=new List<int>();
            var move=AccessTools.Method(typeof(Mathf),"MoveTowards",new[]{typeof(float),typeof(float),typeof(float)});
            var evaluate=AccessTools.Method(typeof(AnimationCurve),"Evaluate",new[]{typeof(float)});
            for(int i=0;i<code.Count;i++)
            {
                if(Field(code[i],OpCodes.Ldfld,"maxSpeed",typeof(UnitData)))limits.Add(i);
                if(i<2||i+1>=code.Count||!Equals(code[i].operand,move))continue;
                bool command=Field(code[i+1],OpCodes.Stfld,"actualWantedSpeed",typeof(Unit));
                bool actual=Field(code[i+1],OpCodes.Stfld,"currentSpeed",typeof(Unit));
                if((command||actual)&&Equals(code[i-2].operand,evaluate)&&code[i-1].opcode==OpCodes.Mul)transitions.Add(i);
                else if(actual)grounded.Add(i);
            }
            // Require the tested movement signature before applying the adapter.
            movementBound=limits.Count==3&&transitions.Count==2&&grounded.Count==1&&
                Field(code[transitions[0]+1],OpCodes.Stfld,"actualWantedSpeed",typeof(Unit))&&
                Field(code[transitions[1]+1],OpCodes.Stfld,"currentSpeed",typeof(Unit));
            if(!movementBound)return code;
            var limit=AccessTools.Method(typeof(ConsumableMobility),nameof(Limit));
            var approach=AccessTools.Method(typeof(ConsumableMobility),nameof(Approach));
            for(int i=code.Count-1;i>=0;i--)
            {
                if(transitions.Contains(i))LoadUnitThenCall(code,i,approach,null,true);
                else if(limits.Contains(i))LoadUnitThenCall(code,i,limit,null,false);
            }
            return code;
        }
        private static IEnumerable<CodeInstruction> Navigation(IEnumerable<CodeInstruction> source)
        {
            var code=new List<CodeInstruction>(source);
            var limits=new List<int>();
            for(int i=0;i<code.Count;i++)if(Field(code[i],OpCodes.Ldfld,"maxSpeed",typeof(UnitData)))limits.Add(i);
            var selected=AccessTools.Field(typeof(CombatInterface),"currentUnit");
            navigationBound=selected!=null&&limits.Count==1;
            if(navigationBound)
                LoadUnitThenCall(code,limits[0],AccessTools.Method(typeof(ConsumableMobility),nameof(Limit)),selected,false);
            return code;
        }

        // No Unity object is created, modified or played by the eligibility preview.
        // Cache the native prefab identity to avoid repeated GetComponents arrays while drawing HUD.
        // Revalidate immediately before instantiation, so a changed prefab cannot bypass the guard.
        private static GameObject SmokePrefab(bool verify)
        {
            if(Library.instance==null||Library.instance.particleEffectsDictionary==null)return null;
            GameObject prefab;
            if(!Library.instance.particleEffectsDictionary.TryGetValue("smokeScreen",out prefab)||prefab==null)return null;
            if(verify||!ReferenceEquals(prefab,checkedSmokePrefab))
            {
                checkedSmokePrefab=prefab;
                smokePrefabSafe=prefab.GetComponentsInChildren<Collider>(true).Length==0&&
                    SmokeVisualScriptsSafe(prefab)&&
                    prefab.GetComponent<ParticleSystem>()!=null&&
                    prefab.GetComponentsInChildren<ParticleSystem>(true).Length==1;
            }
            return smokePrefabSafe?prefab:null;
        }
        // Actual stock smokeScreen is a single particle system + ParticleWindDirector.
        // Its Start only applies the scene wind to the emitter, with no extra object creation.
        // Exact runtime type on the root only; reject missing, subclassed, or extra scripts.
        private static bool SmokeVisualScriptsSafe(GameObject prefab)
        {
            var scripts=prefab.GetComponentsInChildren<MonoBehaviour>(true);
            if(scripts.Length==0)return true;
            return scripts.Length==1&&scripts[0]!=null&&scripts[0].GetType()==typeof(ParticleWindDirector)&&
                ReferenceEquals(scripts[0],prefab.GetComponent<ParticleWindDirector>());
        }
        // The vanilla switch can change while a skill owns the active state. Remember that
        // command, but don't let an OFF click turn off the skill itself. Returning true with
        // ON keeps vanilla damage/AI/manual commands intact and transfers ownership.
        private static bool NativeSmokeRequest(UnitSea __instance,bool __0)
        {
            if(ownNativeCall)return true;
            SmokeLease lease;
            if(!smokeObjects.TryGetValue(__instance,out lease))return true;
            bool wasWanted=lease.NativeWanted;
            lease.NativeWanted=__0;
            if(__0)return true;
            // Record the cumulative vanilla baseline at the OFF request. Time accumulated
            // subsequently only belongs to the skill.
            if(wasWanted)lease.NativeTouched=true;
            if(wasWanted&&__instance.unitAISea!=null)lease.OldTotal=__instance.unitAISea.totalSmokeTime;
            return false;
        }
        private static void NativeSmoke(Unit u,bool on)
        {
            ownNativeCall=true;
            try{u.unitSea.LaySmoke(on);}
            finally{ownNativeCall=false;}
        }
        private static void DisposeSmoke(Unit u,SmokeLease lease)
        {
            foreach(var fx in lease.Visuals)if(fx!=null)UnityEngine.Object.Destroy(fx);
            emitterCount=Math.Max(0,emitterCount-lease.Visuals.Count);
            if(u==null||u.unitAISea==null)return;
            // Never stop smoke that vanilla wants to keep. The normal stock sky particles
            // and pooled collision clouds follow their own existing lifecycle.
            if(!lease.NativeWanted&&lease.NativeTouched)
            {
                try{if(u.unitSea!=null&&!u.isDestroyed)NativeSmoke(u,false);}
                finally{
                    u.unitAISea.smokeTimer=0f;u.unitAISea.totalSmokeTime=lease.OldTotal;
                }
            }
        }
        private static bool StartSmoke(Unit u)
        {
            if(smokeObjects.ContainsKey(u))return true;
            var prefab=SmokePrefab(true);
            if(prefab==null||!Offered(u,true))return false;
            // Render units use 0.1 times the stored hull dimensions (see UnitSea initialization).
            // Broad, bounded overlapping visual emitters, not unbounded bursts every Update.
            float length=u.unitData.length*.1f,width=u.unitData.width*.1f;
            int count=Math.Max(2,Math.Min(5,(int)Math.Ceiling(Math.Min(300f,length)/7f)));
            if(emitterCount+count>MaxEmitters)return false;
            var lease=new SmokeLease {NativeWanted=u.unitAISea.smokeTimer>0f,OldTotal=u.unitAISea.totalSmokeTime};
            smokeObjects.Add(u,lease);
            try
            {
                for(int i=0;i<count;i++)
                {
                    var fx=UnityEngine.Object.Instantiate<GameObject>(prefab,u.transform);
                    lease.Visuals.Add(fx);++emitterCount;
                    fx.name="Trainer: smoke consumable visual";
                    fx.transform.localPosition=new Vector3(0f,Math.Min(2f,width*.5f),
                        length*.8f*((i+.5f)/count-.5f));fx.transform.localRotation=Quaternion.identity;
                    var ps=fx.GetComponent<ParticleSystem>();
                    ps.Stop(true,ParticleSystemStopBehavior.StopEmittingAndClear);
                    var main=ps.main;
                    main.simulationSpace=ParticleSystemSimulationSpace.World;
                    main.maxParticles=ParticlesPerEmitter;
                    float cover=Math.Max(2f,Math.Min(15f,Math.Max(width,length/count)));
                    main.startSize=new ParticleSystem.MinMaxCurve(cover*.75f,cover*1.2f);
                    var shape=ps.shape;shape.shapeType=ParticleSystemShapeType.Sphere;shape.radius=cover*.35f;
                    // Emission remains rate/particle capped; no extra per-frame Emit.
                    var emission=ps.emission;emission.enabled=true;
                    emission.rateOverTime=new ParticleSystem.MinMaxCurve(3f);
                    ps.Play(true);ps.Emit(12);
                }
                if(!lease.NativeWanted){lease.NativeTouched=true;NativeSmoke(u,true);}
                if(u.unitAISea.smokeTimer<=0f)throw new InvalidOperationException("Native smoke refused");
                return true;
            }
            catch(Exception)
            {
                smokeObjects.Remove(u);DisposeSmoke(u,lease);
                return false;
            }
        }
    }
}
