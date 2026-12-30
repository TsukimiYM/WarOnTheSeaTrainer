// Copyright (C) 2026 TsukimiYM | GPL-3.0-only with Host Application Linking Exception (see LICENSE and LICENSE-EXCEPTION.md)
using System;

namespace WotsTrainer109A
{
    // All times are simulation seconds. A loaded battle starts spent, including ships first selected later.
    internal enum SkillPhase { Ready, Active, Cooldown, Spent }

    internal sealed class SkillUse
    {
        internal int Left;
        internal float Start, Duration, Cooldown;
        private bool used;
        internal int Consumed { get; private set; }
        // Last-use cooldown still locks loadout changes, even when the display is Spent.
        internal bool Busy(float now) { return used && now < Start + Duration + Cooldown; }
        internal SkillUse(int count) { Left = count; }
        internal SkillPhase Phase(float now)
        {
            if (used && now < Start + Duration) return SkillPhase.Active;
            if (Left <= 0) return SkillPhase.Spent;
            if (used && now < Start + Duration + Cooldown) return SkillPhase.Cooldown;
            return SkillPhase.Ready;
        }
        internal bool TryBegin(float now, float duration, float cooldown)
        {
            if (Phase(now) != SkillPhase.Ready) return false;
            --Left; ++Consumed; Start = now; Duration = duration; Cooldown = cooldown; used = true;
            return true;
        }
        internal void Refund(){++Left;--Consumed;used=false;Duration=0;Cooldown=0;}
        internal float Remaining(float now)
        {
            SkillPhase p = Phase(now);
            return p == SkillPhase.Active ? Start + Duration - now :
                p == SkillPhase.Cooldown ? Start + Duration + Cooldown - now : 0;
        }
        internal float RemainingFraction(float now)
        {
            var p = Phase(now);
            var total = p == SkillPhase.Active ? Duration : Cooldown;
            return total <= 0 ? 0 : Math.Min(1, Math.Max(0, Remaining(now) / total));
        }
    }

    internal sealed class HullLedger
    {
        internal readonly SkillUse DC, Repair;
        internal NationalDeck National;
        // One transient array per edited ship. Index 0..3 are the separate family variants;
        // later indices are the national rules. Never changes a running SkillUse.
        private const int TimingSlots=4+NationalDeck.Last-NationalDeck.First+1;
        private float[] timing;
        internal float Seconds(int n,bool cooldown)
        {
            int i=n*2+(cooldown?1:0);
            if(timing!=null&&timing[i]>0)return timing[i];
            if(n<4)return cooldown?BattleConsumables.FamilyCooldown(n>=2,n%2+1):BattleConsumables.FamilySeconds(n>=2,n%2+1);
            int id=NationalDeck.First+n-4;
            return cooldown?NationalDeck.Wait(id):NationalDeck.Seconds(id);
        }
        internal string Adjust(int n,bool cooldown,int change,float now)
        {
            if(n<0||n>=TimingSlots)return "cons.notApplicable";
            int id=NationalDeck.First+n-4;
            if(n>=4&&(National==null||!National.Supported(id)))return "cons.notApplicable";
            if(n<4?FamilyLocked(n>=2,now):National.Locked(id,now))return "cons.locked";
            float next=Seconds(n,cooldown)+change;
            if(next<1||next>(cooldown?7200:3600))return "cons.timeRange";
            if(timing==null)timing=new float[TimingSlots*2];
            timing[n*2+(cooldown?1:0)]=next;
            return "cons.timingChanged";
        }
        private readonly bool special, loaded;
        // 0 = no skill, 1 = standard, 2 = national variant. Families share spent
        // charges and keep the same clocks; disabling/replacing cannot re-arm them.
        internal int DCChoice { get; private set; }
        internal int RepairChoice { get; private set; }
        internal bool Soviet { get { return DCChoice==2; } }
        internal bool British { get { return RepairChoice==2; } }
        internal HullLedger(bool soviet, bool british, bool special, bool loaded)
        {
            this.special=special; this.loaded=loaded;
            DCChoice=soviet?2:1; RepairChoice=british?2:1;
            DC = new SkillUse(loaded ? 0 : Capacity(false,DCChoice));
            Repair = new SkillUse(loaded ? 0 : Capacity(true,RepairChoice));
        }
        private int Capacity(bool repair,int choice)
        { return choice==0?0:repair?(choice==2||special?4:3):(choice==2?6:4); }
        internal bool FamilyLocked(bool repair,float now){return (repair?Repair:DC).Busy(now);}
        internal bool ChooseFamily(bool repair,int choice,float now)
        {
            if(choice<0||choice>2||FamilyLocked(repair,now))return false;
            var use=repair?Repair:DC;
            int cap=Capacity(repair,choice);
            if(repair) RepairChoice=choice; else DCChoice=choice;
            use.Left=loaded?0:Math.Max(0,cap-use.Consumed);
            return true;
        }
    }

    // Only actual losses create credit, never a repeated measurement of the same missing HP.
    // Each new tranche is spread over the remaining time; no timer extension or end-of-effect top-up.
    internal sealed class HealBudget
    {
        private readonly float ratio, end;
        private float last, future, due;
        internal HealBudget(float initialCredit, float rate, float start, float finish)
        { future=Math.Max(0,initialCredit); ratio=rate; last=start; end=finish; }
        private void Advance(float time)
        {
            float t=Math.Min(end,time);
            if(t<=last) return;
            float fraction=(t-last)/(end-last);
            float part=future*fraction;
            future-=part; due+=part; last=t;
        }
        internal void Loss(float actual,float now)
        {
            if(actual<=0 || now>=end)return;
            Advance(now); future+=ratio*actual;
        }
        internal void PaySeed(float seed)
        {
            float accrued=Math.Min(due,seed);due-=accrued;
            future=Math.Max(0,future-(seed-accrued));
        }
        internal float Step(float hp,float cap,float now)
        {
            Advance(now);
            float add=Math.Min(Math.Max(0,cap-hp),due); due=0; return hp+add;
        }
    }
}
