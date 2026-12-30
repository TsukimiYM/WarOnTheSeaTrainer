// Copyright (C) 2026 TsukimiYM | GPL-3.0-only with Host Application Linking Exception
using System;
using System.Collections.Generic;
using UnityEngine;

namespace WotsTrainer109A
{
    internal static class EngineBoostState
    {
        private struct Boost { internal Unit Owner; internal bool Emergency; }
        private static volatile Boost[] engines=new Boost[0];
        private static readonly List<Boost> engineOwners=new List<Boost>();
        internal static bool Start(Unit u,bool emergency)
        {
            if(EngineMode(u)!=0)return false;
            engineOwners.Add(new Boost{Owner=u,Emergency=emergency});engines=engineOwners.ToArray();return true;
        }
        internal static bool Stop(Unit u)
        {
            if(engineOwners.RemoveAll(b=>ReferenceEquals(b.Owner,u))==0)return false;
            engines=engineOwners.ToArray();return true;
        }
        internal static void Reset(){engines=new Boost[0];engineOwners.Clear();}
        private static int EngineMode(Unit u)
        {
            var snapshot=engines;
            for(int i=0;i<snapshot.Length;i++)if(ReferenceEquals(snapshot[i].Owner,u))return snapshot[i].Emergency?2:1;
            return 0;
        }
        internal static float Limit(float basis,Unit u)
        {
            int mode=EngineMode(u);return mode==0?basis:basis*(mode==2?1.25f:1.15f);
        }
        internal static float Approach(float current,float wanted,float change,Unit u)
        {
            int mode=EngineMode(u);
            if(mode==0||change<=0f)return Mathf.MoveTowards(current,wanted,change);
            float accel=mode==2?1.825f:1.50f, brake=mode==2?1.495f:1.30f;
            // Passing through zero spends the braking portion first, then accelerates in reverse.
            if(current!=0&&wanted!=0&&Math.Sign(current)!=Math.Sign(wanted))
            {
                float need=Math.Abs(current)/brake;
                if(change<=need)return Mathf.MoveTowards(current,0,change*brake);
                return Mathf.MoveTowards(0,wanted,(change-need)*accel);
            }
            return Mathf.MoveTowards(current,wanted,change*(Math.Abs(wanted)>Math.Abs(current)?accel:brake));
        }
    }
}
