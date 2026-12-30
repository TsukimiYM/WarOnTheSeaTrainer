// Copyright (C) 2026 TsukimiYM | GPL-3.0-only with Host Application Linking Exception (see LICENSE and LICENSE-EXCEPTION.md)
using System;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using UnityEngine;

namespace WotsTrainer109A
{
    internal static class MainGunReload
    {
        internal enum Result { Enabled, Unavailable, Blocked, Invalid, NoChange, Stale, Failed }

        internal sealed class Draft
        {
            internal Unit Owner;
            internal readonly List<Group> Groups = new List<Group>();
        }

        internal sealed class Group
        {
            internal string Model, Name;
            internal float Interval, Reload;
            internal float AcceptedInterval, AcceptedReload;
            internal string IntervalText = String.Empty, ReloadText = String.Empty;
            internal readonly List<WeaponMount> Mounts = new List<WeaponMount>();
        }

        private sealed class MountEdit
        {
            internal WeaponMount Mount;
            internal MountData Original, Copy;
            internal float Interval, Reload;

            internal void Apply()
            {
                // The native mount-data dictionary shares this object across ships.
                Copy = UnityEngine.Object.Instantiate(Original);
                if (Copy == null) throw new InvalidOperationException("Could not clone main gun data.");
                Copy.hideFlags = HideFlags.DontSave;
                Copy.timeBetweenFiring = Interval;
                WriteLongReload(Copy, Reload);
                MainGunReloadHud.Capture(Mount, Original, Copy);
                Mount.mountData = Copy;
            }

            internal void Restore()
            {
                if (Copy == null) return;
                // Do not reclaim a mount whose data another plugin has since replaced.
                if (Mount != null && ReferenceEquals(Mount.mountData, Copy))
                {
                    MainGunReloadHud.Capture(Mount, Copy, Original);
                    Mount.mountData = Original;
                }
                UnityEngine.Object.Destroy(Copy);
                Copy = null;
            }
        }

        private static Harmony lifecycle;
        private static Draft active;
        private static List<MountEdit> originalMounts;
        internal static bool Ready { get { return lifecycle != null; } }
        internal static bool Active { get { return active != null; } }
        internal static Draft ActiveDraft { get { return active; } }
        internal static int BattleEpoch { get; private set; }

        internal static void Install(string harmonyId)
        {
            if (Ready) return;
            var h = new Harmony(harmonyId);
            try
            {
                var exit = AccessTools.Method(typeof(EngagementManager), "ClearEngagementScene", Type.EmptyTypes);
                var load = AccessTools.Method(typeof(EngagementData), "LoadCombat", new[] { typeof(string) });
                var start = AccessTools.Method(typeof(EngagementManager), "InitialiseEngagement",
                    new[] { typeof(string), typeof(bool), typeof(bool) });
                var reloadMain = AccessTools.Method(typeof(Utilities), "ReloadMain", Type.EmptyTypes);
                if (exit == null || load == null || start == null || reloadMain == null)
                    throw new MissingMethodException("Main gun reload lifecycle");
                // ESC only hides the combat interface. Bind to real battle transitions instead.
                var reset = new HarmonyMethod(typeof(MainGunReload), nameof(ResetBattle));
                h.Patch(exit, prefix: reset);
                h.Patch(load, prefix: reset);
                h.Patch(start, prefix: reset);
                h.Patch(reloadMain, prefix: reset);
                MainGunReloadHud.Install(h);
                lifecycle = h;
            }
            catch (Exception error)
            {
                try { h.UnpatchSelf(); } catch (Exception rollback) { TrainerPlugin.Report(rollback); }
                TrainerPlugin.Report(error);
            }
        }

        internal static void Uninstall()
        {
            ResetBattle();
            Harmony h = lifecycle;
            lifecycle = null;
            if (h != null)
            {
                try { h.UnpatchSelf(); } catch (Exception error) { TrainerPlugin.Report(error); }
            }
        }

        internal static void ResetBattle()
        {
            Disable();
            MainGunReloadHud.Reset();
            unchecked { BattleEpoch++; }
        }

        internal static void Sweep()
        {
            if (Active && !IsPlayerShip(active.Owner)) Disable(); // Not a battle boundary; other HUD rows stay valid.
            MainGunReloadHud.Sweep();
        }

        internal static void Disable()
        {
            List<MountEdit> edits = originalMounts;
            active = null;
            originalMounts = null;
            if (edits != null) Restore(edits);
        }

        private static void Restore(List<MountEdit> edits)
        {
            foreach (MountEdit edit in edits)
            {
                try { edit.Restore(); }
                catch (Exception error) { TrainerPlugin.Report(error); }
            }
        }

        private static bool IsPlayerShip(Unit unit) { return LegacyTools.IsPlayer(unit) && unit.unitSea != null; }

        internal static Unit SelectedShip(IList<Unit> units)
        {
            return units != null && units.Count == 1 && IsPlayerShip(units[0]) ? units[0] : null;
        }

        private static bool IsOwnedGun(Unit unit, WeaponMount mount)
        {
            return mount != null && ReferenceEquals(mount.parentUnit, unit) && mount.mountData != null &&
                mount.weaponType == WeaponType.Primary && mount.ammoType == AmmoType.Shell;
        }

        internal static Draft Inspect(Unit unit)
        {
            if (!IsPlayerShip(unit)) return null;
            var draft = new Draft { Owner = unit };
            if (unit.weapons == null) return draft;
            var seen = new HashSet<WeaponMount>();
            foreach (Weapon weapon in unit.weapons)
            {
                var mount = weapon as WeaponMount; // Also includes WeaponMountLinked.
                if (!IsOwnedGun(unit, mount) || !seen.Add(mount)) continue;
                MountData data = mount.mountData;
                float interval = PositiveSeconds(data.timeBetweenFiring) ? data.timeBetweenFiring : 0f;
                float reload = ReadLongReload(data);
                if (interval == 0f && reload == 0f) continue;
                string model = data.mountID ?? mount.weaponMountReference ?? String.Empty;
                Group group = draft.Groups.Find(g => g.Model == model && g.Interval == interval && g.Reload == reload);
                if (group == null)
                {
                    group = new Group { Model = model, Name = data.mountName, Interval = interval, Reload = reload };
                    draft.Groups.Add(group);
                }
                group.Mounts.Add(mount);
            }
            return draft;
        }

        internal static Result Enable(Draft draft, IList<Unit> selection)
        {
            if (!Ready) return Result.Unavailable;
            if (Active || UnitBoosts.WeaponEnhancementActive) return Result.Blocked;
            Unit owner = SelectedShip(selection);
            if (owner == null || draft == null || !ReferenceEquals(draft.Owner, owner) || owner.weapons == null)
                return Result.Stale;

            var edits = new List<MountEdit>();
            foreach (Group group in draft.Groups)
            {
                float interval, reload;
                if (!TryIntervalSeconds(group.IntervalText, group.Interval, out interval) ||
                    !TrySeconds(group.ReloadText, group.Reload, out reload)) return Result.Invalid;
                group.AcceptedInterval = interval;
                group.AcceptedReload = reload;
                if (interval == group.Interval && reload == group.Reload) continue;
                foreach (WeaponMount mount in group.Mounts)
                {
                    if (!IsOwnedGun(owner, mount) || !owner.weapons.Contains(mount)) return Result.Stale;
                    MountData data = mount.mountData;
                    float currentInterval = PositiveSeconds(data.timeBetweenFiring) ? data.timeBetweenFiring : 0f;
                    if (currentInterval != group.Interval || ReadLongReload(data) != group.Reload) return Result.Stale;
                    edits.Add(new MountEdit {
                        Mount = mount, Original = data,
                        Interval = group.Interval > 0f ? interval : data.timeBetweenFiring, Reload = reload
                    });
                }
            }
            if (edits.Count == 0) return Result.NoChange;
            try
            {
                // Existing action/fire counters and queued per-barrel salvos are not touched.
                // Native code reads these fields when it creates the next applicable countdown.
                foreach (MountEdit edit in edits) edit.Apply();
                originalMounts = edits;
                active = draft;
                return Result.Enabled;
            }
            catch (Exception error)
            {
                Restore(edits);
                TrainerPlugin.Report(error);
                return Result.Failed;
            }
        }

        internal static bool TryIntervalSeconds(string input, float original, out float value)
        {
            return TrySeconds(input, original, IntervalMinimum(original), out value);
        }

        internal static bool TrySeconds(string input, float original, out float value)
        {
            return TrySeconds(input, original, 0.1f, out value);
        }

        private static bool TrySeconds(string input, float original, float minimum, out float value)
        {
            value = original;
            if (String.IsNullOrEmpty(input) || input.Trim().Length == 0) return true;
            if (original <= 0f) return false; // Do not create a countdown the mount did not have.
            float parsed;
            string normalized = input.Trim().Replace(',', '.');
            if (!Single.TryParse(normalized, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture, out parsed) || !PositiveSeconds(parsed) || parsed < minimum || parsed > 600f)
                return false;
            value = parsed;
            return true;
        }

        private static bool PositiveSeconds(float value) { return value > 0f && !Single.IsInfinity(value); }

        // Existing 0.06s native rapid mounts can keep that time explicitly. Do not lower other limits.
        internal static float IntervalMinimum(float original) { return original == 0.06f ? 0.06f : 0.1f; }

        private static float ReadLongReload(MountData data)
        {
            return PositiveSeconds(data.reloadTime) ? data.reloadTime : 0f;
        }

        private static void WriteLongReload(MountData data, float seconds)
        {
            if (seconds > 0f) data.reloadTime = seconds;
        }
    }
}
