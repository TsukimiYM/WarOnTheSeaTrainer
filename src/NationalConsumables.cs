// Copyright (C) 2026 TsukimiYM | GPL-3.0-only with Host Application Linking Exception (see LICENSE and LICENSE-EXCEPTION.md)
using System;
using BepInEx.Configuration;

namespace WotsTrainer109A
{
    // IDs 0..4 belong to existing HUD controls. Equipment and nation are checked once on this
    // living ship, not on a shared template. Presence != active; all clocks are simulation time.
    internal sealed class NationalDeck
    {
        internal const int AA=5,Secondary=6,Search=7,Engine=8,Smoke=9,Reload=10,Radar=11,MainReload=12,Emergency=13,First=5,Last=13;
        private sealed class Rule
        {
            internal readonly string Key,Label;
            internal readonly Country Nation;
            internal readonly int Seconds,Wait,Uses;
            internal ConfigEntry<int> D,C,N;
            internal Rule(string k,string label,Country nation,int d,int c,int n){Key=k;Label=label;Nation=nation;Seconds=d;Wait=c;Uses=n;}
        }
        private static readonly Rule[] rules={
            new Rule("AirCoord","auxCoord",Country.usa,60,110,3),new Rule("SecondaryCoord","auxCoord",Country.germany,120,100,4),
            new Rule("SurfaceSearch","seaSearch",Country.germany,300,110,3),new Rule("EngineBoost","engineBoost",Country.france,480,90,2),
            new Rule("HighSpeedSmoke","smoke",Country.italy,120,170,3),new Rule("ReloadBooster","torpedoBoost",Country.japan,2,150,2),
            new Rule("SurveillanceRadar","radar",Country.sovietUnion,60,120,3),
            new Rule("MainReloadBooster","mainReload",Country.france,45,80,4),
            new Rule("EmergencyEngine","emergency",Country.italy,120,120,6)
        };
        private readonly SkillUse[] slots=new SkillUse[rules.Length];
        private readonly bool[] active=new bool[rules.Length];
        private readonly bool[] selected=new bool[rules.Length];
        private int activeCount;
        private readonly bool loadedBattle;
        private float nextEquipmentCheck;
        internal bool Active {get{return activeCount!=0;}}
        internal NationalDeck(Unit u,bool loaded,string nation)
        {
            loadedBattle=loaded;
            if(String.IsNullOrEmpty(nation))return;
            for(int i=0;i<rules.Length;i++)
            {
                var r=rules[i];int id=First+i;
                bool nativeDefault=DefaultFor(u,nation,r);
                bool ok;
                try{if(id==Reload)ok=TrainerPlugin.IsModuleActive(ModuleId.NationalInventory)&&ConsumableInventory.Offered(u);
                else if(id==MainReload)ok=TrainerPlugin.IsModuleActive(ModuleId.NationalReloadClock)&&NationalReloadClock.Offered(u);
                else if(IsMobility(id))ok=TrainerPlugin.IsModuleActive(ModuleId.NationalMobility)&&ConsumableMobility.Offered(u,id==Smoke);
                else ok=TrainerPlugin.IsModuleActive(ModuleId.NationalCoordination)&&(id!=AA||TrainerPlugin.IsModuleActive(ModuleId.PlayerAirDefense))&&ConsumableCoordination.Offered(u,id);}
                catch(Exception ex){TrainerPlugin.Report(ex);ok=false;}
                if(ok){slots[i]=new SkillUse(loaded?0:r.N.Value);selected[i]=nativeDefault;}
            }
        }
        // Selection may occur before the runtime weapon instances and shared ammo table are ready.
        // Retry only a missing slot on the selected ship. Never touch a user's choice or replenish uses.
        internal void RefreshEquipment(Unit u,bool loaded,float now)
        {
            if((slots[AA-First]!=null&&slots[MainReload-First]!=null)||now<nextEquipmentCheck)return;
            nextEquipmentCheck=now+2f;
            string nation;
            if(!BattleConsumables.TryResolveHullNation(u,out nation))return;
            if(slots[AA-First]==null&&TrainerPlugin.IsModuleActive(ModuleId.NationalCoordination)&&
                TrainerPlugin.IsModuleActive(ModuleId.PlayerAirDefense))
                TryAttach(u,loaded,nation,AA);
            if(slots[MainReload-First]==null&&TrainerPlugin.IsModuleActive(ModuleId.NationalReloadClock))
                TryAttach(u,loaded,nation,MainReload);
        }
        private void TryAttach(Unit u,bool loaded,string nation,int id)
        {
            try
            {
                if(!(id==AA?ConsumableCoordination.Offered(u,id):NationalReloadClock.Offered(u)))return;
                int i=id-First;slots[i]=new SkillUse(loaded?0:rules[i].N.Value);
                selected[i]=DefaultFor(u,nation,rules[i]);
            }
            catch(Exception ex){TrainerPlugin.Report(ex);}
        }
        private static bool DefaultFor(Unit u,string nation,Rule rule)
        {
            return u!=null&&u.unitData!=null&&u.unitData.nationIndex==(int)rule.Nation&&
                (String.Equals(nation,rule.Nation.ToString(),StringComparison.OrdinalIgnoreCase)||
                 (rule.Nation==Country.usa&&String.Equals(nation,"USN",StringComparison.OrdinalIgnoreCase)));
        }
        internal static void Bind(ConfigFile cfg)
        {
            foreach(var r in rules){
                r.D=Setting(cfg,r.Key+"Seconds",r.Seconds,3600);r.C=Setting(cfg,r.Key+"Cooldown",r.Wait,7200);
                r.N=Setting(cfg,r.Key+"Uses",r.Uses,99);
            }
        }
        internal static void UpgradeCd5Durations()
        {
            UpgradeDuration(AA, 30);
            UpgradeDuration(Secondary, 60);
            UpgradeDuration(Search, 150);
            UpgradeDuration(Engine, 240);
            UpgradeDuration(Smoke, 60);
            UpgradeDuration(Reload, 1);
        }
        private static void UpgradeDuration(int id, int previous)
        {
            var rule = rules[id - First];
            if (rule.D.Value == previous) rule.D.Value = rule.Seconds;
        }
        private static ConfigEntry<int> Setting(ConfigFile f,string k,int v,int max)
        {return f.Bind("Consumables",k,v,new ConfigDescription(k+" (timers are in simulation seconds; cooldown follows expiry).",new AcceptableValueRange<int>(1,max)));}
        internal static string Label(int id){return rules[id-First].Label;}
        internal static int Seconds(int id){return rules[id-First].D.Value;}
        internal static int Wait(int id){return rules[id-First].C.Value;}
        internal SkillUse Slot(int id){return Selected(id)?slots[id-First]:null;}
        internal bool Supported(int id){return id>=First&&id<=Last&&slots[id-First]!=null;}
        internal bool Selected(int id){return Supported(id)&&selected[id-First];}
        private static bool IsEngine(int id){return id==Engine||id==Emergency;}
        private static bool IsMobility(int id){return IsEngine(id)||id==Smoke;}
        private static int OtherEngine(int id){return id==Engine?Emergency:Engine;}
        private bool OwnLock(int id,float now){return Supported(id)&&(active[id-First]||slots[id-First].Busy(now));}
        internal bool Locked(int id,float now){return OwnLock(id,now)||(IsEngine(id)&&OwnLock(OtherEngine(id),now));}
        internal bool IsActive(int id){return Supported(id)&&active[id-First];}
        internal string Choose(int id,bool enabled,float now)
        {
            if(!Supported(id))return "cons.notApplicable";
            if(Locked(id,now))return "cons.wait";
            if(IsEngine(id)&&enabled)
            {
                int other=OtherEngine(id)-First, here=id-First;
                selected[other]=false;
                int spent=slots[here].Consumed+(slots[other]==null?0:slots[other].Consumed);
                slots[here].Left=loadedBattle?0:Math.Max(0,rules[here].N.Value-spent);
            }
            selected[id-First]=enabled;
            return "cons.activated";
        }
        internal string Press(Unit u,int id,float now,float duration=0,float cooldown=0)
        {
            var use=Slot(id);if(use==null)return "cons.none";
            if(use.Phase(now)==SkillPhase.Spent)return "cons.spent";
            if(use.Phase(now)!=SkillPhase.Ready)return "cons.wait";
            if(id==Reload&&!ConsumableInventory.CanStart(u))return "cons.notApplicable";
            int i=id-First;var r=rules[i];
            if(!use.TryBegin(now,duration>0?duration:r.D.Value,cooldown>0?cooldown:r.C.Value))return "cons.wait";
            bool ok=false;
            try
            {
                if(id==Reload)ok=true;
                else if(id==MainReload)ok=NationalReloadClock.Begin(u,now,duration>0?duration:r.D.Value);
                else if(IsMobility(id))ok=ConsumableMobility.Begin(u,id==Smoke,id==Emergency);
                else ok=ConsumableCoordination.Begin(u,id);
            }
            catch(Exception ex)
            {
                TrainerPlugin.Report(ex);
                try {if(id!=Reload)End(u,id);}
                catch(Exception cleanup){TrainerPlugin.Report(cleanup);}
                ok=false;
            }
            finally {if(!ok)use.Refund();}
            if(!ok)return "cons.notApplicable";
            active[i]=true;++activeCount;return "cons.activated";
        }
        private static void End(Unit u,int id)
        {
            if(id==MainReload)NationalReloadClock.End(u);
            else if(IsMobility(id))ConsumableMobility.End(u,id==Smoke);
            else ConsumableCoordination.End(u,id);
        }
        internal void Tick(Unit u,float now,bool cancel)
        {
            if(activeCount==0)return;
            for(int i=0;i<active.Length;i++)
            {
                if(!active[i])continue;
                var use=slots[i];if(!cancel&&now<use.Start+use.Duration)continue;
                active[i]=false;--activeCount;int id=i+First;
                if(id==Reload)
                {
                    if(!cancel){
                        int result=ConsumableInventory.Finish(u);
                        if(result==0)use.Refund();else if(result==2)use.Left=0;
                    }
                }
                else End(u,id);
            }
        }
    }
}
