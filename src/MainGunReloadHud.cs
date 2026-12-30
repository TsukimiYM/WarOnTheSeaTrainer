// Copyright (C) 2026 TsukimiYM | GPL-3.0-only with Host Application Linking Exception (see LICENSE and LICENSE-EXCEPTION.md)
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace WotsExtendedTrainer
{
    // Display-only. A row can have a different scale owner from its timer owner in the native linked HUD.
    internal static class MainGunReloadHud
    {
        private sealed class Row
        {
            internal WeaponMount ScaleOwner;
            internal float[] Source, Scale;
        }

        private static readonly Dictionary<WeaponMount, List<Row>> rows = new Dictionary<WeaponMount, List<Row>>();
        private static readonly List<WeaponMount> dead = new List<WeaponMount>();
        private static bool failed;

        private static void Postfix(Harmony h, Type type, string target, Type[] args, string callback)
        {
            var original = AccessTools.Method(type, target, args);
            if (original == null || original.DeclaringType != type) throw new MissingMethodException(type.Name, target);
            h.Patch(original, postfix: new HarmonyMethod(typeof(MainGunReloadHud), callback));
        }

        internal static void Install(Harmony h)
        {
            Postfix(h, typeof(CombatInterface), "UpdateReloadBars", Type.EmptyTypes, nameof(AfterBars));
            Postfix(h, typeof(WeaponMount), "UpdateMounts", new[] { typeof(float) }, nameof(AfterTick));
            Postfix(h, typeof(WeaponMountLinked), "UpdateMounts", new[] { typeof(float) }, nameof(AfterTick));
        }

        internal static void Reset() { rows.Clear(); dead.Clear(); failed = false; }

        private static void Fail(Exception e)
        {
            rows.Clear();
            if (!failed) { failed = true; TrainerPlugin.Report(e); }
        }

        private static bool Valid(float x) { return x > 0f && !Single.IsInfinity(x); }
        private static bool Live(WeaponMount mount)
        {
            return mount != null && mount.parentUnit != null && !mount.parentUnit.isDestroyed &&
                mount.weaponType == WeaponType.Primary && mount.ammoType == AmmoType.Shell;
        }

        internal static void Capture(WeaponMount head, MountData before, MountData after)
        {
            if (failed || !Live(head) || before == null || after == null) return;
            try
            {
                float prior = before.timeBetweenFiring;
                if (prior == after.timeBetweenFiring || !Valid(prior)) return;
                prior *= Utilities.GetDifficultyModifier(Difficulty.Reload, head.parentUnit.faction);
                Hold(head, head, prior);
                if (!(head is WeaponMountLinked) || head.baseTransforms == null) return;
                var weapons = head.parentUnit.weapons;
                if (weapons == null) return;
                int start = weapons.IndexOf(head);
                if (start < 0) return;
                for (int i = 1; i < head.baseTransforms.Length && start + i < weapons.Count; ++i)
                {
                    var weapon = weapons[start + i];
                    var member = weapon == null ? null : weapon.GetComponent<WeaponMount>();
                    if (Live(member) && ReferenceEquals(member.parentUnit, head.parentUnit)) Hold(head, member, prior);
                }
            }
            catch (Exception e) { Fail(e); } // A HUD mismatch must never prevent restoring the real mount data.
        }

        private static void Hold(WeaponMount head, WeaponMount member, float scale)
        {
            var timers = member.actionTimers;
            if (timers == null || !Valid(scale)) return;
            List<Row> list; rows.TryGetValue(member, out list);
            Row row = null;
            if (list != null)
                for (int i = 0; i < list.Count; ++i)
                    if (ReferenceEquals(list[i].ScaleOwner, head) && ReferenceEquals(list[i].Source, timers))
                        { row = list[i]; break; }
            for (int slot = 0; slot < timers.Length; ++slot)
            {
                if (!Valid(timers[slot])) continue;
                if (row == null)
                {
                    row = new Row { ScaleOwner = head, Source = timers, Scale = new float[timers.Length] };
                    if (list == null) rows.Add(member, list = new List<Row>());
                    list.Add(row);
                }
                if (row.Scale[slot] == 0f) row.Scale[slot] = scale; // First change within this cycle wins.
            }
        }

        // Observe every native update, even if no HUD is open or multiple simulation ticks run before a frame.
        // No timer/state writes. Both stock versions pass through a non-positive value before starting a new cycle.
        private static void AfterTick(WeaponMount __instance) { Observe(__instance); }

        private static void Observe(WeaponMount member)
        {
            if (rows.Count == 0 || member == null) return;
            List<Row> list;
            if (!rows.TryGetValue(member, out list)) return;
            for (int i = list.Count - 1; i >= 0; --i)
            {
                Row row = list[i];
                bool any = false;
                if (Live(member) && Live(row.ScaleOwner) && ReferenceEquals(member.actionTimers, row.Source))
                    for (int s = 0; s < row.Scale.Length; ++s)
                    {
                        if (!Valid(row.Source[s])) row.Scale[s] = 0f;
                        else if (row.Scale[s] > 0f) any = true;
                    }
                if (!any) list.RemoveAt(i);
            }
            if (list.Count == 0) rows.Remove(member);
        }

        internal static void Sweep()
        {
            if (rows.Count == 0) return;
            foreach (var pair in rows)
                if (!Live(pair.Key)) dead.Add(pair.Key);
            foreach (var k in dead) rows.Remove(k);
            dead.Clear();
        }

        private static bool Fill(WeaponMount head, WeaponMount member, int slot, out float f)
        {
            f = 0f;
            List<Row> list;
            if (member == null || !rows.TryGetValue(member, out list)) return false;
            for (int i = 0; i < list.Count; ++i)
            {
                Row row = list[i];
                if (!ReferenceEquals(head, row.ScaleOwner) || !ReferenceEquals(member.actionTimers, row.Source) ||
                    slot < 0 || slot >= row.Scale.Length || row.Scale[slot] <= 0f || !Valid(row.Source[slot])) continue;
                f = (row.Scale[slot] - row.Source[slot]) / row.Scale[slot];
                return true;
            }
            return false;
        }

        private static void AfterBars(CombatInterface __instance)
        {
            if (rows.Count == 0) return;
            try
            {
                var ui = __instance;
                if (ui == null || ui.tabs == null || ui.tabs.Length <= 3 || ui.tabs[3] == null ||
                    !ui.tabs[3].gameObject.activeSelf || ui.weaponMountToggles == null || ui.weaponMountToggles.Length == 0 ||
                    ui.weaponMountToggles[0] == null || !ui.weaponMountToggles[0].gameObject.activeSelf ||
                    ui.mountReloadBars == null || ui.currentUnit == null || ui.currentUnit.weapons == null) return;
                var weapons = ui.currentUnit.weapons;
                int start = ui.currentWeaponIndex;
                if (start < 0 || start >= weapons.Count || weapons[start] == null) return;
                var head = weapons[start].GetComponent<WeaponMount>();
                if (!Live(head) || !ReferenceEquals(head.parentUnit, ui.currentUnit)) return;
                if (head is WeaponMountLinked)
                {
                    int n = Math.Min(ui.mountReloadBars.Length, Math.Min(ui.weaponMountToggles.Length, weapons.Count-start));
                    for (int i = 0; i < n; ++i)
                    {
                        if (ui.weaponMountToggles[i] == null || !ui.weaponMountToggles[i].gameObject.activeSelf ||
                            ui.mountReloadBars[i] == null || weapons[start+i] == null) continue;
                        var m = weapons[start+i].GetComponent<WeaponMount>();
                        if (m == null || m.actionTimers == null || m.actionTimers.Length == 0) continue;
                        int slot = 0;
                        for (int s = 1; s < m.actionTimers.Length; ++s)
                            if (m.actionTimers[s] > m.actionTimers[slot]) slot=s; // native member Max(), head's scale
                        float f;
                        if (Fill(head, m, slot, out f)) ui.mountReloadBars[i].fillAmount = f;
                    }
                }
                else if (head.actionTimers != null)
                {
                    for (int j = 0; j < Math.Min(head.actionTimers.Length, ui.mountReloadBars.Length); ++j)
                    {
                        float f;
                        if (ui.mountReloadBars[j] != null && Fill(head, head, j, out f)) ui.mountReloadBars[j].fillAmount = f;
                    }
                }
            }
            catch (Exception e) { Fail(e); }
        }
    }
}
