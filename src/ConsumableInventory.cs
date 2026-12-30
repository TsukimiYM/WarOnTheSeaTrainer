// Copyright (C) 2026 TsukimiYM | GPL-3.0-only with Host Application Linking Exception (see LICENSE and LICENSE-EXCEPTION.md)
using System;
using System.Collections.Generic;
using HarmonyLib;

namespace WotsTrainer109A
{
    // Virtual game inventory only. No changes to attack scheduling, game targeting or weapon effects.
    internal static class ConsumableInventory
    {
        private sealed class Capacity
        {
            internal WeakReference Owner;
            internal int[] Slots;
        }
        private sealed class Line
        {
            internal WeaponMount Mount;
            internal int Index, Capacity, Reserve, Missing;
        }
        private sealed class GiftLine
        {
            internal WeakReference Owner;
            internal int[] Slots;
        }
        private sealed class Ledger
        {
            internal WeakReference Owner;
            internal readonly List<GiftLine> Gift = new List<GiftLine>();
        }
        private sealed class ExportLine
        {
            internal WeaponMount Mount;
            internal int[,] Original;
        }
        private static readonly Dictionary<int,Capacity> capacity = new Dictionary<int,Capacity>();
        private static readonly List<Ledger> ledger = new List<Ledger>();
        private static bool installed;
        internal static void Install(Harmony h)
        {
            installed=false;
            var init=AccessTools.Method(typeof(WeaponMount),"InitialiseWeaponMount",Type.EmptyTypes);
            var export=AccessTools.Method(typeof(EngagementData),"GetSeaAmmo",new[]{typeof(Unit)});
            if(init==null || export==null)return;
            h.Patch(init,postfix:new HarmonyMethod(typeof(ConsumableInventory),"CaptureCapacity"));
            h.Patch(export,prefix:new HarmonyMethod(typeof(ConsumableInventory),"BeforeExport"),
                finalizer:new HarmonyMethod(typeof(ConsumableInventory),"AfterExport"));
            installed=true;
        }
        internal static void Reset()
        {
            for(int i=ledger.Count-1;i>=0;i--)if((ledger[i].Owner.Target as Unit)==null)ledger.RemoveAt(i);
            // Mounts are initialized before StartCombat, so keep weak references across that boundary.
            Prune();
        }
        // Do not discard live inventory records at scene-reset entry. Native export normally precedes it,
        // but a late export must still strip temporary inventory. Weak owners cannot retain departed ships.
        internal static void BeginBattle(){ledger.Clear();Prune();}
        internal static void Uninstall(){ledger.Clear();capacity.Clear();installed=false;}
        private static Ledger FindLedger(Unit u)
        {
            foreach(var row in ledger)if(ReferenceEquals(row.Owner.Target,u))return row;
            return null;
        }
        private static int[] FindGift(Ledger state,WeaponMount m)
        {
            foreach(var row in state.Gift)if(ReferenceEquals(row.Owner.Target,m))return row.Slots;
            return null;
        }
        private static void Prune()
        {
            var dead=new List<int>();
            foreach(var pair in capacity)
            {
                var mount=pair.Value.Owner.Target as WeaponMount;
                if(mount==null)dead.Add(pair.Key);
            }
            foreach(int id in dead)capacity.Remove(id);
        }
        private static void CaptureCapacity(WeaponMount __instance)
        {
            if(__instance==null||__instance.weaponType!=WeaponType.Torpedo||
                __instance.ammoType!=AmmoType.Torpedo||__instance.numberToFire==null)return;
            Prune();
            capacity[__instance.GetInstanceID()]=new Capacity{Owner=new WeakReference(__instance),Slots=(int[])__instance.numberToFire.Clone()};
        }
        private static int[] Slots(WeaponMount mount)
        {
            Capacity row;
            return capacity.TryGetValue(mount.GetInstanceID(),out row)&&ReferenceEquals(row.Owner.Target,mount)?row.Slots:null;
        }
        internal static bool Offered(Unit u)
        {
            if(!installed||u==null||u.weapons==null||u.unitSea==null||u.faction!=Faction.Player)return false;
            bool found=false;
            foreach(var item in u.weapons)
            {
                if(item==null)continue;
                // Independent tubes have additional host save fields and pending work. Never partly apply
                // the same consumable to a mixed layout while the other inventory is unsupported.
                if(item.GetComponent<WeaponTorpedoTube>()!=null)return false;
                var mount=item.GetComponent<WeaponMount>();
                if(mount==null||mount.weaponType!=WeaponType.Torpedo)continue;
                if(mount.ammoType!=AmmoType.Torpedo||mount.GetType()!=typeof(WeaponMount)||Slots(mount)==null)return false;
                found=true;
            }
            return found;
        }
        private static bool Plan(Unit u,List<Line> plan)
        {
            if(!Offered(u)||u.isDestroyed||UnitBoosts.GetGroupState(new List<Unit>{u},BoostKind.Weapon)==GroupState.AllOn)return false;
            foreach(var item in u.weapons)
            {
                if(item==null)continue;
                var m=item.GetComponent<WeaponMount>();
                if(m==null||m.weaponType!=WeaponType.Torpedo)continue;
                if(m.weaponKnockedOut)continue;
                // Native initialization records real per-group capacities, before native counts are consumed.
                int[] cap=Slots(m);
                int rows=cap.Length;
                if(rows==0||m.baseTransforms==null||m.baseTransforms.Length!=rows||m.numberToFire==null||m.numberToFire.Length!=rows||
                    m.ammoRemaining==null||m.ammoRemaining.GetLength(0)!=rows||m.ammoRemaining.GetLength(1)!=1||
                    m.knockedOut==null||m.knockedOut.Length!=rows||m.readyFire==null||m.readyFire.Length!=rows||
                    m.aim==null||m.aim.Length!=rows||m.hold==null||m.hold.Length!=rows||
                    m.reloads==null||(m.reloads.Count!=0&&m.reloads.Count!=rows)||m.fire||m.fireAll)return false;
                for(int i=0;i<rows;i++)
                {
                    if(m.knockedOut[i])continue;
                    if(m.baseTransforms[i]==null||m.aim[i]||m.hold[i]||m.readyFire[i])return false;
                    int count=m.ammoRemaining[i,0],reserve=m.reloads.Count==0?0:m.reloads[i];
                    if(cap[i]<=0||m.numberToFire[i]<count||m.numberToFire[i]>cap[i]||
                       count<0||count>cap[i]||reserve<0)return false;
                    if(count<cap[i])plan.Add(new Line{Mount=m,Index=i,Capacity=cap[i],Reserve=reserve,Missing=cap[i]-count});
                }
            }
            return plan.Count>0;
        }
        internal static bool HasUsage(Unit u){return u!=null&&FindLedger(u)!=null;}
        internal static bool CanStart(Unit u){return Plan(u,new List<Line>());}
        internal static int Finish(Unit u)
        {
            var plan=new List<Line>();
            if(!Plan(u,plan))return 0;
            Ledger state=FindLedger(u);
            if(state==null){state=new Ledger{Owner=new WeakReference(u)};ledger.Add(state);}
            bool shortage=false;
            foreach(var row in plan)
            {
                var m=row.Mount;
                int paid=Math.Min(row.Missing,row.Reserve),gift=row.Missing-paid;
                if(m.reloads.Count!=0)m.reloads[row.Index]-=paid;
                m.ammoRemaining[row.Index,0]=row.Capacity;
                m.numberToFire[row.Index]=row.Capacity;
                if(gift==0)continue;
                shortage=true;
                int[] count=FindGift(state,m);
                if(count==null){count=new int[m.ammoRemaining.GetLength(0)];state.Gift.Add(new GiftLine{Owner=new WeakReference(m),Slots=count});}
                count[row.Index]+=gift;
            }
            return shortage?2:1;
        }
        // Native GetSeaAmmo adds reserves directly into each mount's live array before serializing.
        // For skill participants, substitute a private export array; restore original reference even on exception.
        // Gifted slots are battle-only. Treat real slots as consumed first, and strip the surviving gift portion.
        private static void BeforeExport(Unit unit,out List<ExportLine> __state)
        {
            __state=null;
            if(unit==null)return;
            Ledger state=FindLedger(unit);
            if(state==null)return;
            var copies=new List<ExportLine>();
            __state=copies;
            try
            {
                foreach(var item in unit.weapons)
                {
                    if(item==null)continue;
                    var m=item.GetComponent<WeaponMount>();if(m==null||m.ammoRemaining==null)continue;
                    var source=m.ammoRemaining;
                    var view=(int[,])source.Clone();
                    int[] gifts=FindGift(state,m);
                    if(gifts!=null&&view.GetLength(0)==gifts.Length&&view.GetLength(1)==1)
                        for(int i=0;i<gifts.Length;i++) view[i,0]=Math.Max(0,view[i,0]-gifts[i]);
                    copies.Add(new ExportLine{Mount=m,Original=source});
                    m.ammoRemaining=view;
                }
            }
            catch
            {
                RestoreExport(copies);__state=null;throw;
            }
        }
        private static void RestoreExport(List<ExportLine> copies)
        {
            if(copies==null)return;
            for(int i=copies.Count-1;i>=0;i--)
                if(copies[i].Mount!=null)copies[i].Mount.ammoRemaining=copies[i].Original;
        }
        private static Exception AfterExport(Exception __exception,List<ExportLine> __state)
        {
            RestoreExport(__state);return __exception;
        }
    }
}
