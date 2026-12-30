// Copyright (C) 2026 TsukimiYM | GPL-3.0-only with Host Application Linking Exception (see LICENSE and LICENSE-EXCEPTION.md)
using System;
using System.Collections.Generic;
using UnityEngine;

namespace WotsTrainer109A
{
    // A temporary per-instance game configuration. Never intercepts the game's shot, target or result.
    internal static class ConsumablePrecision
    {
        internal const float NativeFraction = .342f;
        private sealed class Lease
        {
            internal WeaponMount Mount;
            internal MountData Original, Data;
            internal bool Owned;
            internal Vector2 Before, Applied;
        }
        private static readonly Dictionary<Unit,List<Lease>> active = new Dictionary<Unit,List<Lease>>();
        private static readonly Dictionary<WeaponMount,Lease> leased = new Dictionary<WeaponMount,Lease>();

        private static bool Valid(float v) { return v >= 0f && !Single.IsInfinity(v); }
        private static bool Eligible(Unit owner,WeaponMount mount)
        {
            if(mount==null || !ReferenceEquals(mount.parentUnit,owner) || mount.weaponType!=WeaponType.Secondary || mount.ammoType!=AmmoType.Shell ||
               mount.mountData==null || mount.ammunitionPrefabString==null) return false;
            var stat=mount.mountData.dispersion;
            if(!Valid(stat.x)||!Valid(stat.y)||(stat.x==0f&&stat.y==0f))return false;
            var manager=EngagementManager.instance;
            if(manager==null||manager.ammunitionDictionary==null)return false;
            foreach(var key in mount.ammunitionPrefabString){
                GameObject obj;
                if(String.IsNullOrEmpty(key)||!manager.ammunitionDictionary.TryGetValue(key,out obj)||obj==null)continue;
                var ammo=obj.GetComponent<Ammunition>();
                if(ammo!=null&&(ammo.shellType==ShellType.AP||ammo.shellType==ShellType.HE))return true;
            }
            return false;
        }
        internal static bool CanOffer(Unit u)
        {
            if(u==null||u.isDestroyed||u.isParked||u.weapons==null)return false;
            foreach(var w in u.weapons)if(Eligible(u,w as WeaponMount))return true;
            return false;
        }
        private static bool Same(Vector2 a,Vector2 b) { return a.x==b.x && a.y==b.y; }
        private static bool Borrowable(WeaponMount m,MountData data)
        {
            foreach(var tag in m.GetComponents<ClonedMount>())
                if(tag!=null&&ReferenceEquals(tag.Data,data))return true;
            return false;
        }
        internal static bool Begin(Unit u)
        {
            if(u==null||u.isDestroyed||u.isParked||u.weapons==null||active.ContainsKey(u))return false;
            var group=new List<Lease>();
            try {
                foreach(var w in u.weapons){
                    var m=w as WeaponMount;
                    if(!Eligible(u,m)||leased.ContainsKey(m))continue;
                    var d=m.mountData;
                    var s=new Lease{Mount=m,Before=d.dispersion};
                    group.Add(s);
                    s.Applied = new Vector2(s.Before.x*NativeFraction,s.Before.y*NativeFraction);
                    if(Borrowable(m,d))s.Data=d;
                    else{
                        s.Original=d;
                        s.Data=UnityEngine.Object.Instantiate(d);
                        if(s.Data==null)throw new InvalidOperationException("Game configuration clone unavailable.");
                        s.Owned=true;
                        s.Data.hideFlags=HideFlags.DontSave;
                    }
                    s.Data.dispersion=s.Applied;
                    if(s.Owned)m.mountData=s.Data;
                    leased.Add(m,s);
                }
                if(group.Count==0)return false;
                active.Add(u,group);
                return true;
            } catch {
                for(int i=group.Count-1;i>=0;i--)Release(group[i]);
                throw;
            }
        }
        // The legacy fire-rate/inventory enhancement creates a durable per-mount copy on first use.
        // It copies the *current* config. If that was our private lease, hand off precisely the
        // one temporary value and let its normal owner manage the new object and all other fields.
        internal static void OnBoostCopy(WeaponMount m,MountData source,MountData boostCopy)
        {
            Lease s;
            if(m==null||boostCopy==null||!leased.TryGetValue(m,out s)||
               !ReferenceEquals(s.Data,source)||!ReferenceEquals(m.mountData,boostCopy))return;
            var old=s.Data;
            bool owned=s.Owned;
            s.Data=boostCopy;s.Original=null;s.Owned=false;
            if(owned&&old!=null)UnityEngine.Object.Destroy(old);
        }
        private static void Release(Lease s)
        {
            if(!ReferenceEquals(s.Mount,null))leased.Remove(s.Mount);
            var d=s.Data;if(d==null)return;
            // Never overwrite somebody else's replacement or a later edit to this individual value.
            // Unbind only our own private copy; the enhancement's persistent copy belongs to it.
            if(Same(d.dispersion,s.Applied))d.dispersion=s.Before;
            if(s.Owned){
                if(s.Mount!=null&&ReferenceEquals(s.Mount.mountData,d))s.Mount.mountData=s.Original;
                UnityEngine.Object.Destroy(d);
            }
        }
        internal static void End(Unit u)
        {
            List<Lease> group;
            if(ReferenceEquals(u,null)||!active.TryGetValue(u,out group))return;
            active.Remove(u);
            foreach(var s in group)Release(s);
        }
        internal static void Reset()
        {
            foreach(var group in active.Values)foreach(var s in group)Release(s);
            active.Clear();leased.Clear();
        }
    }
}
