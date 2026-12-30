// Copyright (C) 2026 TsukimiYM | GPL-3.0-only with Host Application Linking Exception
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace WotsTrainer109A
{
    // Virtual clock rate for two stock game progress counters. Native meter, cycle length,
    // work done and save representation never change when the item starts or expires.
    internal static class NationalReloadClock
    {
        private struct Lease { internal Unit Owner; internal EngagementManager Battle; internal float Until; }
        private static volatile Lease[] view=new Lease[0];
        internal static void Install(Harmony h)
        {
            Patch(h,"UpdateMounts",new[]{typeof(float),typeof(int)},nameof(LongClock));
            Patch(h,"MoveWeapon",new[]{typeof(int),typeof(float)},nameof(SimpleClock));
        }
        private static void Patch(Harmony h,string method,Type[] args,string callback)
        {
            var target=AccessTools.Method(typeof(WeaponMount),method,args);
            if(target==null||target.DeclaringType!=typeof(WeaponMount))throw new MissingMethodException("Game progress clock: "+method);
            h.Patch(target,transpiler:new HarmonyMethod(typeof(NationalReloadClock),callback));
        }
        internal static bool Offered(Unit u)
        {
            if(u==null||u.weapons==null)return false;
            foreach(var item in u.weapons)
            {
                var m=item as WeaponMount;
                if(m!=null&&ReferenceEquals(m.parentUnit,u)&&m.mountData!=null&&
                   m.weaponType==WeaponType.Primary&&m.ammoType==AmmoType.Shell&&
                   (m.mountData.reloadTime>0f||m.mountData.timeBetweenFiring>0f))return true;
            }
            return false;
        }
        internal static bool Begin(Unit u,float now,float duration)
        {
            if(!Offered(u)||EngagementManager.instance==null||!(duration>0f))return false;
            var list=new List<Lease>(view);
            list.RemoveAll(l=>ReferenceEquals(l.Owner,u));
            list.Add(new Lease{Owner=u,Battle=EngagementManager.instance,Until=now+duration});
            view=list.ToArray();return true;
        }
        internal static void End(Unit u)
        {
            var list=new List<Lease>(view); if(list.RemoveAll(l=>ReferenceEquals(l.Owner,u))!=0)view=list.ToArray();
        }
        internal static void Reset(){view=new Lease[0];}
        internal static float Rate(float nativeStep,WeaponMount m,bool simple)
        {
            var snapshot=view;
            if(snapshot.Length==0||!(nativeStep>0f)||m.weaponType!=WeaponType.Primary||
                m.ammoType!=AmmoType.Shell||ReferenceEquals(m.mountData,null))return nativeStep;
            // An interval-only mount has no long bar. Do not also accelerate an intra-cycle delay.
            if(simple&&m.mountData.reloadTime>0f)return nativeStep;
            for(int i=0;i<snapshot.Length;i++)
                if(ReferenceEquals(snapshot[i].Owner,m.parentUnit)&&
                   snapshot[i].Battle.combatTimeElapsed<snapshot[i].Until)return nativeStep*2f;
            return nativeStep;
        }
        private static IEnumerable<CodeInstruction> LongClock(IEnumerable<CodeInstruction> input)
        {return Clock(input,false);}
        private static IEnumerable<CodeInstruction> SimpleClock(IEnumerable<CodeInstruction> input)
        {return Clock(input,true);}
        // Match only an existing array countdown: ldfld array; index; ldelema; dup; ldind.r4;
        // native delta expression; sub; stind.r4. Fail closed on a changed or ambiguous ABI.
        internal static IEnumerable<CodeInstruction> Clock(IEnumerable<CodeInstruction> input,bool simple)
        {
            var c=new List<CodeInstruction>(input);
            string name=simple?"fireTimers":"actionTimers";
            var field=AccessTools.Field(typeof(WeaponMount),name);
            int found=-1;
            for(int s=0;s+1<c.Count;s++)
            {
                if(c[s].opcode!=OpCodes.Sub||c[s+1].opcode!=OpCodes.Stind_R4)continue;
                int i=s-(simple?6:12);
                if(i<0||field==null||c[i].opcode!=OpCodes.Ldfld||!Equals(c[i].operand,field)||
                    c[i+1].opcode!=(simple?OpCodes.Ldarg_1:OpCodes.Ldarg_2)||c[i+2].opcode!=OpCodes.Ldelema||
                    c[i+3].opcode!=OpCodes.Dup||c[i+4].opcode!=OpCodes.Ldind_R4||
                    c[i+5].opcode!=(simple?OpCodes.Ldarg_2:OpCodes.Ldarg_1))continue;
                if(found!=-1)throw new InvalidOperationException("Ambiguous native progress clock "+name);
                found=s;
            }
            if(found==-1||c[found].labels.Count!=0||c[found].blocks.Count!=0)
                throw new InvalidOperationException("Unrecognized native progress clock "+name);
            c.InsertRange(found,new[]{new CodeInstruction(OpCodes.Ldarg_0),
                new CodeInstruction(simple?OpCodes.Ldc_I4_1:OpCodes.Ldc_I4_0),
                new CodeInstruction(OpCodes.Call,AccessTools.Method(typeof(NationalReloadClock),nameof(Rate)))});
            return c;
        }
    }
}
