// Copyright (C) 2026 TsukimiYM | GPL-3.0-only with Host Application Linking Exception (see LICENSE and LICENSE-EXCEPTION.md)
using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace WotsTrainer109A
{
    internal static class BattleConsumables
    {
        private sealed class HealLine
        {
            internal string Id;
            internal CellVariable Cell;
            internal HealBudget Budget;
            internal float Last;
            internal bool Black, Offline, Queued, Restore, PendingBlack, Staffed;
            internal int[] Order;
        }
        private sealed class Ship
        {
            internal HullLedger Book;
            internal readonly List<HealLine> Heal = new List<HealLine>();
            internal Dictionary<string,HealLine> Watch;
            internal readonly List<HealLine> BlackQueue = new List<HealLine>();
            internal int RemainingBlack;
            internal DamageableSea Owner;
            internal float Rate, End, Next;
            internal bool Writing, Guard;
            internal float NextGuard;
            internal readonly List<string> Hazards=new List<string>();
        }

        private static readonly Dictionary<Unit, Ship> ships = new Dictionary<Unit, Ship>();
        private static readonly List<Unit> departed = new List<Unit>();
        private static readonly Dictionary<DamageableSea,Ship> active = new Dictionary<DamageableSea,Ship>();
        private static EngagementManager battle;
        private static bool loaded, applyingSave;
        private static ConfigEntry<float> dcCd, repairCd, repairTime, repairPercent, britishTime, britishPercent;
        private static ConfigEntry<string> secondRepairIds;
        internal static float Now { get { return battle == null ? 0f : battle.combatTimeElapsed; } }
        internal static bool Running { get { return battle != null && battle == EngagementManager.instance &&
            battle.isActiveAndEnabled && !battle.strategicCombatMode && LegacyTools.Combat != null &&
            EngagementAI.instance != null && !EngagementAI.instance.combatOver; } }

        internal static void Install(Harmony h, ConfigFile config)
        {
            BindSettings(config);
            h.Patch(AccessTools.Method(typeof(EngagementManager), "StartCombat", new[] { typeof(bool) }), postfix: Hook("AfterStart"));
            h.Patch(AccessTools.Method(typeof(EngagementManager), "ClearEngagementScene", Type.EmptyTypes), prefix: Hook("Reset"));
            h.Patch(AccessTools.Method(typeof(EngagementManager), "ClearEngagementData", Type.EmptyTypes), prefix: Hook("Reset"));
            // ApplySaveData, not LoadCombat, encloses the actual StartCombat(false) even for deferred prefab loading.
            h.Patch(AccessTools.Method(typeof(EngagementData), "ApplySaveData", Type.EmptyTypes),
                prefix: Hook("BeforeApply"), finalizer: Hook("AfterApply"));
            h.Patch(AccessTools.Method(typeof(DamageableSea),"ModifyCellIDInStatusList",new[]{typeof(string),typeof(List<string>),typeof(bool)}),
                postfix:Hook("AfterCellStatus"));
            // Standalone uGUI buttons handle native UI raycasts; guard Update's separate map polling as well.
            h.Patch(AccessTools.Method(typeof(Map), "Update", Type.EmptyTypes),
                transpiler: new HarmonyMethod(typeof(TrainerInput), "GuardConsumableMap"));
        }

        private static void BindSettings(ConfigFile config)
        {
            bool autoSave = config.SaveOnConfigSet;
            config.SaveOnConfigSet = false;
            try
            {
                BindConsumables(config);
                if (autoSave) config.Save();
            }
            finally { config.SaveOnConfigSet = autoSave; }
        }

        private static void BindConsumables(ConfigFile config)
        {
            NationalDeck.Bind(config);
            dcCd = Number(config, "DamageControlCooldownAfterEffect", 80, 1, 3600, "Cooldown after the 20-second default damage control effect ends; rapid control defaults to 10 seconds and half this cooldown.");
            repairCd = Number(config, "RepairCooldownAfterEffect", 80, 1, 3600, "Repair cooldown in simulation seconds, starting when the effect ends.");
            // New keys intentionally do not pick up RC1's incompatible target-HP/15-second defaults.
            repairTime = Number(config, "StandardRepairSeconds", 28, 1, 300, "Standard repair duration in simulation seconds.");
            repairPercent = Number(config, "StandardRecoveryPercent", 50, 1, 100, "Fraction of existing missing HP and actual new HP losses recovered, up to the combat cap.");
            britishTime = Number(config, "SpecializedRepairSeconds", 20, 1, 300, "Specialized repair duration.");
            britishPercent = Number(config, "SpecializedLossRecoveryPercent", 85, 1, 100, "Specialized party loss recovery percentage.");
            secondRepairIds = config.Bind("Consumables", "ExtraRepairHullIds", "", "Optional comma-separated registered hull IDs eligible for an extra standard repair charge (four instead of three).");

            // A saved CD5 default is indistinguishable from a deliberate choice of the same value.
            var migrated = config.Bind("Consumables", "CD6DurationsMigrated", false,
                "Set true before the first CD6 launch to retain all saved durations.");
            if (!migrated.Value) { NationalDeck.UpgradeCd5Durations(); migrated.Value = true; }
            var restored = config.Bind("Consumables", "FamilyBaseTimesRestored", false,
                "Set true before first launch to keep exact previous 56/40 repair durations.");
            if (!restored.Value)
            {
                // Only migrate exact former defaults. Other user settings survive.
                if (repairTime.Value == 56f) repairTime.Value = 28f;
                if (britishTime.Value == 40f) britishTime.Value = 20f;
                restored.Value = true;
            }
        }
        private static ConfigEntry<float> Number(ConfigFile cfg, string key, float value, float lo, float hi, string desc)
        {
            return cfg.Bind("Consumables", key, value, new ConfigDescription(desc, new AcceptableValueRange<float>(lo, hi)));
        }
        private static float Finite(ConfigEntry<float> e, float fallback)
        { float v = e.Value; return float.IsNaN(v) || float.IsInfinity(v) ? fallback : v; }
        private static HarmonyMethod Hook(string name) { return new HarmonyMethod(typeof(BattleConsumables), name); }
        private static void BeforeApply(out bool __state) { __state = applyingSave; applyingSave = true; }
        private static Exception AfterApply(Exception __exception, bool __state)
        {
            applyingSave = __state;
            if (__exception != null) Reset();
            return __exception;
        }
        private static void AfterStart(EngagementManager __instance)
        {
            if (__instance == null || !__instance.enabled || __instance.strategicCombatMode ||
                __instance.startCombatButton == null || __instance.startCombatButton.activeSelf ||
                CombatInterface.instance == null || CombatInterface.instance.saveCombat == null ||
                !CombatInterface.instance.saveCombat.gameObject.activeSelf) return;
            if (ReferenceEquals(battle, __instance) && !applyingSave) return;
            Reset(); ConsumableInventory.BeginBattle();battle = __instance; loaded = applyingSave;
        }
        internal static void Reset()
        {
            StopNationalEffects();
            NationalReloadClock.Reset();
            ConsumableCoordination.Reset();ConsumableMobility.Reset();ConsumableInventory.Reset();
            battle = null; loaded = false; ships.Clear(); active.Clear(); departed.Clear(); ConsumableHud.Reset();
        }
        private static void StopNationalEffects()
        {
            foreach(var kv in ships)
            {
                var d=kv.Value.Book.National;
                if(d==null||!d.Active)continue;
                try{d.Tick(kv.Key,Now,true);}catch(Exception ex){TrainerPlugin.Report(ex);}
            }
        }
        internal static void Tick()
        {
            if (battle == null && ships.Count != 0) Reset();
            if (!Running) {
                if(battle!=null&&(battle.strategicCombatMode||EngagementAI.instance!=null&&EngagementAI.instance.combatOver))
                    StopNationalEffects();
                ConsumableHud.Hide(); return;
            } // An inactive combat UI alone can be the pause menu. Never reset on it.
            float now = Now; departed.Clear();
            foreach (var pair in ships)
            {
                var u = pair.Key;
                var deck=pair.Value.Book.National;
                if(deck!=null&&deck.Active)deck.Tick(u,now,!Valid(u));
                if (u == null || u.isDestroyed) { StopHealing(pair.Value); departed.Add(u); continue; }
                if (pair.Value.Watch==null && !pair.Value.Guard) continue;
                if (!Valid(u)) { StopHealing(pair.Value);pair.Value.Guard=false; continue; } // Do not mint fresh charges when a living object is hidden/re-enabled.
                if(pair.Value.Guard)TickGuard(u.damageableSea,pair.Value,now);
                if(pair.Value.Watch!=null)TickHealing(u, pair.Value, now);
            }
            for (int i = 0; i < departed.Count; i++) ships.Remove(departed[i]);
            if(TrainerPlugin.IsModuleActive(ModuleId.NationalCoordination))ConsumableCoordination.Tick(now);
            ConsumableHud.Tick();
        }
        internal static Unit Selection()
        {
            if (!Running) return null;
            Unit u = CombatInterface.instance.currentUnit;
            if (!Valid(u)) return null;
            var roster = RosterInterface.instance;
            if (roster != null && roster.rosterToggles != null)
            {
                // Inspect toggles directly: native GetSelectedRosterUnits allocates and implicitly adds currentUnit.
                for (int i=0; i<roster.rosterToggles.Count; i++)
                {
                    var t = roster.rosterToggles[i];
                    if (t == null || !t.gameObject.activeInHierarchy || !t.isOn) continue;
                    int n;
                    if (!Int32.TryParse(t.gameObject.name, out n) || n < 0 || n >= battle.playerUnits.Count ||
                        battle.playerUnits[n] != u) return null;
                }
            }
            return u;
        }
        private static bool Valid(Unit u)
        {
            return u != null && u.faction == Faction.Player && !u.isDestroyed && u.unitSea != null &&
                u.unitData != null && u.damageableSea != null && u.damageableSea.cellVariables != null &&
                battle != null && battle.playerUnits != null && battle.playerUnits.Contains(u) && u.gameObject.activeInHierarchy;
        }
        internal static bool HasContact()
        {
            if (!Running || MenuSystem.instance != null && MenuSystem.instance.selectType == SelectType.Museum || battle.otherUnits == null) return false;
            foreach (var e in battle.otherUnits)
                if (e != null && e.faction == Faction.Enemy && !e.isDestroyed && e.detected && e.gameObject.activeInHierarchy) return true;
            return false;
        }
        internal static bool TryResolveHullNation(Unit u, out string nation)
        {
            nation = null;
            var manager = EngagementManager.instance;
            if (u == null || u.unitSea == null || u.unitData == null || manager == null) return false;
            string id = u.name;
            if (String.IsNullOrEmpty(id)) return false;

            UnitListData entry;
            if (manager.unitSeaDictionary != null && manager.unitSeaDictionary.TryGetValue(id, out entry) &&
                entry != null && !String.IsNullOrEmpty(entry.nation))
            {
                nation = entry.nation;
                return true;
            }
            if (PortShips.TryLookupGlobalSea(id, out entry) && !String.IsNullOrEmpty(entry.nation))
            {
                nation = entry.nation;
                return true;
            }
            UnitData template;
            if (manager.unitDataDictionary == null || !manager.unitDataDictionary.TryGetValue(id, out template) ||
                template == null || template.unitType != UnitType.Sea ||
                !Enum.IsDefined(typeof(Country), template.nationIndex)) return false;
            nation = ((Country)template.nationIndex).ToString();
            return true;
        }

        private static Ship For(Unit u)
        {
            Ship s;
            if (ships.TryGetValue(u, out s))
            {
                s.Book.National.RefreshEquipment(u,loaded,Now);
                return s;
            }
            string nation;
            bool registered = TryResolveHullNation(u, out nation);
            bool soviet = registered && u.unitData.nationIndex == (int)Country.sovietUnion &&
                String.Equals(nation, Country.sovietUnion.ToString(), StringComparison.OrdinalIgnoreCase);
            bool british = registered && u.unitData.nationIndex == (int)Country.britain &&
                String.Equals(nation, Country.britain.ToString(), StringComparison.OrdinalIgnoreCase);
            bool twice = registered && Array.Exists((secondRepairIds.Value ?? "").Split(','),
                id => String.Equals(id.Trim(), u.name, StringComparison.OrdinalIgnoreCase));
            s = new Ship { Book = new HullLedger(soviet, british, twice, loaded) }; s.Book.National=new NationalDeck(u, loaded, registered ? nation : null);
            ships.Add(u, s); return s;
        }
        internal static HullLedger View(Unit u) { return Valid(u) ? For(u).Book : null; }

        internal static float FamilySeconds(bool repair,int choice)
        { return !repair?(choice==2?10f:20f):choice==2?Finite(britishTime,20f):Finite(repairTime,28f); }
        internal static float FamilyCooldown(bool repair,int choice)
        { return repair?Finite(repairCd,80f):Finite(dcCd,80f)*(choice==2?.5f:1f); }
        internal static string ChooseFamily(Unit pressed,bool repair,int choice)
        {
            var u=Selection();
            if(u==null||u!=pressed)return "cons.ship";
            var s=For(u);
            if(repair?s.Watch!=null:s.Guard)return "cons.wait";
            return s.Book.ChooseFamily(repair,choice,Now)?"cons.activated":"cons.wait";
        }
        internal static string ChooseNational(Unit pressed,int id,bool selected)
        {
            var u=Selection();
            if(u==null||u!=pressed)return "cons.ship";
            return For(u).Book.National.Choose(id,selected,Now);
        }
        internal static bool NationalActive(Unit u,int id)
        {
            Ship s;
            return Running&&Valid(u)&&ships.TryGetValue(u,out s)&&s.Book.National!=null&&s.Book.National.IsActive(id);
        }
        internal static string UseNational(Unit pressed,int id)
        {
            var u=Selection();
            if(u==null||u!=pressed)return "cons.ship";
            if(MenuSystem.instance!=null&&MenuSystem.instance.selectType==SelectType.Museum)return "cons.wait";
            var book=For(u).Book;int n=id-NationalDeck.First+4;
            return book.National.Press(u,id,Now,book.Seconds(n,false),book.Seconds(n,true));
        }
        internal static string Use(Unit pressed, bool repair)
        {
            var u = Selection();
            if (u == null || u != pressed) return "cons.ship";
            var s = For(u); float now = Now;
            if((repair?s.Book.RepairChoice:s.Book.DCChoice)==0)return "cons.none";
            var skill = repair ? s.Book.Repair : s.Book.DC;
            var phase = skill.Phase(now);
            if (phase == SkillPhase.Spent) return "cons.spent";
            if (phase != SkillPhase.Ready || !HasContact()) return "cons.wait";
            var ds = u.damageableSea;
            var targets = new List<string>();
            foreach (var p in ds.cellVariables)
            {
                var c = p.Value;
                if (c == null || c.parentCell == null) continue;
                if (repair ? Repairable(c) : (s.Book.Soviet || (c.isUnderRepair && ds.cellsUnderRepair.Contains(p.Key))) &&
                    (c.isBurning || (!c.isDestroyed && (c.isFlooded > 0 || c.isOffline)))) targets.Add(p.Key);
            }
            if (targets.Count == 0) return "cons.none";
            int choice=repair?s.Book.RepairChoice:s.Book.DCChoice;
            int n=(repair?2:0)+choice-1;
            float duration=s.Book.Seconds(n,false);
            if (!skill.TryBegin(now,duration,s.Book.Seconds(n,true))) return "cons.wait";
            bool auto = ds.autoDC;
            try
            {
                // Native list mutations synchronously auto-assign a new party. Keep the activation snapshot stable.
                ds.autoDC = false;
                if(repair) StartHealing(ds,s,now,duration);
                else foreach (string id in targets)
                {
                    CellVariable c = ds.cellVariables[id];
                    if (c.isBurning) ds.ExtinguishCell(c);
                    // Fire on destroyed structure is still a native damage-control job; do not pump,
                    // restore HP, or bring the black compartment or its modules online.
                    if (!c.isDestroyed)
                    {
                        if (c.isFlooded > 0) { ds.UnfloodCompartment(id); ds.ModifyCellIDInStatusList(id,ds.cellsFlooded,false); }
                        if (c.isOffline) BringOnline(ds,id,c);
                    }
                    // Clear only the hazard/functional job. A remaining structural job still belongs to its
                    // native party and timer. Never write HP, shrink its cap, or clear the damaged-cell list.
                    if (c.isUnderRepair && ds.cellsUnderRepair.Contains(id) &&
                        (c.isDestroyed || c.integrity>=c.maxIntegrity)) ds.MovePartyToCell(id,false);
                }
            }
            finally { ds.autoDC = auto; }
            ds.speedPenalty=ds.GetSpeedPenalty(); ds.turnPenalty=ds.GetTurnPenalty();
            if (auto) ds.CheckAutoDamageControl();
            if(!repair){s.Guard=true;s.NextGuard=now+.125f;}
            return repair ? "cons.repairStarted" : "cons.dcDone";
        }
        // The activation itself can bring red cells online. Subsequent ticks handle only distinct
        // native fire/flood jobs; they never write HP, offline flags, repair caps, or native party assignments.
        private static void TickGuard(DamageableSea ds,Ship s,float now)
        {
            if(s.Book.DC.Phase(now)!=SkillPhase.Active){s.Guard=false;return;}
            if(now<s.NextGuard)return;
            s.NextGuard=now+.125f;
            var ids=s.Hazards;ids.Clear();
            if(s.Book.Soviet)
            {
                // Copy both native lists before callbacks mutate them. A cell in both lists is safe:
                // its second visit observes already-cleared flags, with no duplicate writes.
                ids.AddRange(ds.cellsBurning);ids.AddRange(ds.cellsFlooded);
            }
            else ids.AddRange(ds.cellsUnderRepair);
            bool auto=ds.autoDC,changed=false;
            try
            {
                ds.autoDC=false;
                foreach(string id in ids)
                {
                    CellVariable c;
                    if(id==null || !ds.cellVariables.TryGetValue(id,out c) || c==null || c.parentCell==null)continue;
                    if(!s.Book.Soviet&&!c.isUnderRepair)continue;
                    if(c.isBurning){ds.ExtinguishCell(c);changed=true;}
                    if(!c.isDestroyed&&c.isFlooded>0)
                    {
                        ds.UnfloodCompartment(id);ds.ModifyCellIDInStatusList(id,ds.cellsFlooded,false);changed=true;
                    }
                }
            }
            finally{ds.autoDC=auto;ids.Clear();}
            if(changed&&auto)ds.CheckAutoDamageControl();
        }
        private static bool ForcedOffline(CellVariable c)
        {
            return c.isFlooded>0 && (c.parentCell.cellType==CellType.Magazine || c.parentCell.cellType==CellType.Torpedo_Room);
        }
        private static bool Sane(CellVariable c)
        {
            return c!=null && c.parentCell!=null && c.totalIntegrity>=1f && !float.IsInfinity(c.totalIntegrity) &&
                c.maxIntegrity>=0 && !float.IsInfinity(c.maxIntegrity) && c.integrity>=0 && !float.IsInfinity(c.integrity);
        }
        private static bool Repairable(CellVariable c)
        {
            if(!Sane(c))return false;
            if(c.isDestroyed)return true;
            if(ForcedOffline(c))return false;
            return c.isOffline || c.integrity<Math.Min(c.maxIntegrity,c.totalIntegrity);
        }
        private static void Queue(Ship s,HealLine line)
        {
            if(!line.Queued){line.Queued=true;s.Heal.Add(line);}
        }
        private static void StartHealing(DamageableSea ds,Ship s,float now,float duration)
        {
            StopHealing(s);
            s.Rate=.01f*(s.Book.British?Finite(britishPercent,85f):Finite(repairPercent,50f));
            s.Owner=ds; s.End=now+duration;s.Next=now;s.Watch=new Dictionary<string,HealLine>(ds.cellVariables.Count);
            foreach(var kv in ds.cellVariables)
            {
                var c=kv.Value;if(!Sane(c))continue;
                bool eligible=Repairable(c);
                float initial=eligible?Math.Min(Math.Max(0,(c.isDestroyed?Math.Max(1,c.maxIntegrity):c.maxIntegrity)-c.integrity),
                                               Math.Max(0,(c.totalIntegrity-c.integrity)*s.Rate)):0f;
                var line=new HealLine{Id=kv.Key,Cell=c,Last=c.integrity,Black=c.isDestroyed,Offline=c.isOffline,
                    Restore=eligible&&(c.isDestroyed||c.isOffline),Budget=new HealBudget(initial,s.Rate,now,s.End)};
                s.Watch.Add(kv.Key,line);
                if(!eligible)continue;
                if(c.isDestroyed) OfferBlack(ds,s,line);
                else Queue(s,line);
            }
            // Capture the full black cohort and crew ranks before mutating any native list.
            s.RemainingBlack=BlackAllowance(s.BlackQueue.Count,s.Book.British);
            foreach(var line in s.Heal) if(!line.Black) RestoreStatus(ds,s,line,false);
            DispatchBlack(ds,s);
            active[ds]=s;
        }
        internal static int BlackAllowance(int n,bool british)
        {
            if(n<=0)return 0;
            int proportional=(int)(((long)n*(british?75:35)+99)/100);
            return Math.Min(n,Math.Max(british?3:2,proportional));
        }
        // A deck cell is a single numeric index; a hull cell is an x,y,z key. Unknown modded
        // IDs sort last by ordinal name. All keys are stable regardless of dictionary insertion order.
        private static int[] CellOrder(string id)
        {
            var parts=id.Split(',');
            if(parts.Length!=1&&parts.Length!=3)return new int[0];
            var values=new int[parts.Length];
            for(int i=0;i<parts.Length;i++)
                if(!int.TryParse(parts[i],System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture,out values[i]))return new int[0];
            return values;
        }
        private static int CompareBlack(HealLine a,HealLine b)
        {
            int k=b.Staffed.CompareTo(a.Staffed);if(k!=0)return k;
            int an=a.Order.Length,bn=b.Order.Length;
            k=(an==0?4:an).CompareTo(bn==0?4:bn);if(k!=0)return k;
            for(int i=0;i<an;i++){k=a.Order[i].CompareTo(b.Order[i]);if(k!=0)return k;}
            return String.CompareOrdinal(a.Id,b.Id);
        }
        private static void OfferBlack(DamageableSea ds,Ship s,HealLine line)
        {
            if(line.PendingBlack)return;
            line.PendingBlack=true; line.Staffed=line.Cell.isUnderRepair&&ds.cellsUnderRepair.Contains(line.Id);
            if(line.Order==null)line.Order=CellOrder(line.Id);
            s.BlackQueue.Add(line);
        }
        private static bool DispatchBlack(DamageableSea ds,Ship s)
        {
            if(s.BlackQueue.Count==0)return false;
            s.BlackQueue.Sort(CompareBlack);
            bool changed=false;
            foreach(var line in s.BlackQueue)
            {
                line.PendingBlack=false;
                CellVariable c;
                if(!ds.cellVariables.TryGetValue(line.Id,out c)||!ReferenceEquals(c,line.Cell)||!Sane(c))continue;
                if(!c.isDestroyed)continue; // A native/other repair or a stale notification spent no slot.
                if(s.RemainingBlack>0 && line.Restore)
                {
                    RestoreStatus(ds,s,line,true); Queue(s,line);
                    changed=true;
                }
                else {line.Restore=false;line.Budget=new HealBudget(0,s.Rate,Now,s.End);}
            }
            s.BlackQueue.Clear();return changed;
        }
        private static void StopHealing(Ship s)
        {
            if(s.Watch==null)return;
            active.Remove(s.Owner);s.Watch=null;s.Owner=null;s.Heal.Clear();s.BlackQueue.Clear();s.RemainingBlack=0;
        }
        // Observer only. Damage writes, native DC recovery, and flooding of stores all report a cell status
        // change. Repeated callbacks simply see the same HP. Never install a damage/weapon transpiler.
        private static void AfterCellStatus(DamageableSea __instance,string id)
        {
            if(active.Count==0 || id==null)return;
            Ship s; HealLine line;
            if(!active.TryGetValue(__instance,out s) || s.Writing || !s.Watch.TryGetValue(id,out line))return;
            CellVariable c;
            if(!__instance.cellVariables.TryGetValue(id,out c) || !ReferenceEquals(c,line.Cell) || !Sane(c))return;
            float now=Now;
            bool changed=c.isDestroyed!=line.Black || c.isOffline!=line.Offline;
            float loss=line.Last-c.integrity; line.Last=c.integrity;
            bool newBlack=c.isDestroyed&&!line.Black, newRed=c.isOffline&&!line.Offline;
            line.Black=c.isDestroyed;line.Offline=c.isOffline;
            if(now>=s.End){if(changed)line.Restore=false;return;}
            if(c.isDestroyed&&s.RemainingBlack<=0)
            {
                if(newBlack){line.Restore=false;line.Budget=new HealBudget(0,s.Rate,now,s.End);}
                return;
            }
            if(loss>0){line.Budget.Loss(loss,now);Queue(s,line);}
            if(newBlack){line.Restore=true;OfferBlack(__instance,s,line);Queue(s,line);}
            else if(!c.isDestroyed&&newRed&&!ForcedOffline(c)){line.Restore=true;Queue(s,line);}
        }
        private static void RestoreStatus(DamageableSea ds,Ship s,HealLine line,bool canRevive)
        {
            if(!line.Restore)return;line.Restore=false;
            CellVariable c=line.Cell;
            if(c.isDestroyed)
            {
                if(!canRevive||s.RemainingBlack<=0)return;
                // Minimum viable integrity in native ApplyDamageToCell is 1 (absolute HP, not 1%).
                // Start this amount as an advance of the heal budget; preserve real cap, armor and spent inventory.
                float seed=Math.Max(0,1f-c.integrity);
                c.maxIntegrity=Math.Max(1f,c.maxIntegrity);c.integrity+=seed;line.Budget.PaySeed(seed);
                c.isDestroyed=false;--s.RemainingBlack; // charge only this actual black-to-alive transition
                ds.ModifyCellIDInStatusList(line.Id,ds.cellsDestroyed,false);
                // The native add-notifier also refreshes hull damage shading even for an existing entry.
                // Native destroy had marked this cell as severely damaged; refresh the remaining scar.
                ds.ModifyCellIDInStatusList(line.Id,ds.cellsDamaged,true);
                if(c.integrity>=c.maxIntegrity)ds.ModifyCellIDInStatusList(line.Id,ds.cellsDamaged,false);
                // Native DestroyCell may leave an unstaffed entry; never release or invent a party for this.
                if(!c.isUnderRepair && ds.cellsUnderRepair.Contains(line.Id))ds.ModifyCellIDInStatusList(line.Id,ds.cellsUnderRepair,false);
                if(ForcedOffline(c)){c.isOffline=true;ds.ModifyCellIDInStatusList(line.Id,ds.cellsOffline,true);}
                else BringOnline(ds,line.Id,c);
            }
            else if(c.isOffline&&!ForcedOffline(c))BringOnline(ds,line.Id,c);
            line.Last=c.integrity;line.Black=c.isDestroyed;line.Offline=c.isOffline;
        }
        private static void BringOnline(DamageableSea ds, string id, CellVariable c)
        {
            c.isOffline=false;
            ds.ModifyCellIDInStatusList(id,ds.cellsOffline,false);
            if (c.parentCell.cellType != CellType.Magazine) return;
            // Native magazine recovery checks offline barrels but not destroyed ones.
            foreach (var pair in ds.cellVariables)
            {
                var x=pair.Value;
                if (x!=null && x.parentCell!=null && x.parentCell.cellType==CellType.Primary && x.parentCell.useMagazine==id &&
                    (x.isDestroyed || x.isOffline))
                    ds.ModifyCellIDInStatusList(pair.Key,x.isDestroyed ? ds.cellsDestroyed : ds.cellsOffline,true);
            }
        }
        private static void TickHealing(Unit u, Ship s, float now)
        {
            if(now<s.Next && now<s.End)return;
            s.Next=now+.125f;
            var ds=s.Owner;bool auto=ds.autoDC, changed=false;s.Writing=true;
            try
            {
                ds.autoDC=false;
                changed=DispatchBlack(ds,s);
                for(int i=0;i<s.Heal.Count;i++)
                {
                    var line=s.Heal[i];var c=line.Cell;CellVariable current;
                    if(!ds.cellVariables.TryGetValue(line.Id,out current)||!ReferenceEquals(c,current)||!Sane(c))continue;
                    changed |= line.Restore;
                    RestoreStatus(ds,s,line,false);
                    if(c.isDestroyed||ForcedOffline(c)) {line.Last=c.integrity;continue;}
                    var cap=Math.Min(c.maxIntegrity,c.totalIntegrity);
                    float hp=line.Budget.Step(c.integrity,cap,now);
                    if(hp>c.integrity)
                    {
                        c.integrity=hp;
                        if(hp>=c.maxIntegrity && ds.cellsDamaged.Contains(line.Id))ds.ModifyCellIDInStatusList(line.Id,ds.cellsDamaged,false);
                    }
                    line.Last=c.integrity;
                    if(now>=s.End&&u==CombatInterface.instance.currentUnit&&DamageControlInterface.instance!=null)
                        DamageControlInterface.instance.UpdateDamageControlDisplay(line.Id);
                }
            }
            finally{s.Writing=false;ds.autoDC=auto;}
            if(auto && changed)ds.CheckAutoDamageControl();
            if(now>=s.End)StopHealing(s);
        }
    }
}
