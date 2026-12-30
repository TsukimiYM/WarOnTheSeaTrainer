// SPDX-License-Identifier: GPL-3.0-only WITH LicenseRef-Host-Application-Linking-Exception
using System;
using System.Collections.Generic;
using System.Globalization;
using HarmonyLib;
using UnityEngine;
using WorldMapStrategyKit;

namespace WotsExtendedTrainer
{
    // Pure transition for one native cargo-row click. Never accepts or modifies a shore inventory.
    internal static class CargoRules
    {
        internal static bool TryChange(string encoded, IList<int> limits, int row, bool partial, out List<int> after)
        {
            after = null;
            if (encoded == null || limits == null || limits.Count != 4 || row < 0 || row >= 4 || limits[row] <= 0) return false;
            string[] parts = encoded.Split('|');
            if (parts.Length != 4) return false;
            var values = new List<int>(4);
            for (int i = 0; i < parts.Length; ++i)
            {
                int value;
                if (limits[i] < 0 || !Int32.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out value)) return false;
                if (i != row && value != 0) return false;  // same single-kind rule as the native panel
                values.Add(value);
            }
            int old = values[row], capacity = limits[row];
            if (old == 0)
            {
                if (partial) return false;                 // native partial button is only available for unloading
                values[row] = capacity;
            }
            else
            {
                // Already-over-capacity modded saves: never erase an unselected quantity when partly unloading.
                int removal = partial ? Math.Min(old, capacity / 10) : old;
                if (removal == 0) return false;             // native integer-division behaviour
                values[row] = old - removal;
            }
            after = values;
            return true;
        }
    }

    internal static class DirectCargo
    {
        private static Harmony hooks;
        private static CampaignData enabledCampaign;
        private static CargoInterface view;
        private static CampaignData viewCampaign;
        private static MobileMapObject viewFleet;
        private static int viewIndex = -1, viewUnit;
        private static string viewPrefab;
        private static bool reportError = true;

        internal static bool Ready { get { return hooks != null; } }

        internal static void Install(string harmonyId)
        {
            if (Ready) return;
            try
            {
                hooks = new Harmony(harmonyId);
                Attach(typeof(CampaignManager), "StartCampaign", new[] { typeof(string) }, nameof(ResetMode));
                Attach(typeof(CampaignManager), "LoadCampaign", new[] { typeof(string) }, nameof(ResetMode));
                Attach(typeof(CampaignInterface), "QuitCampaign", Type.EmptyTypes, nameof(ResetMode));
                Attach(typeof(Utilities), "ReloadMain", Type.EmptyTypes, nameof(ResetMode));
                Attach(typeof(CargoInterface), "SetCargoInterface", new[] { typeof(MobileMapObject), typeof(int), typeof(MapLocation) }, nameof(Remember), postfix: true);
                Attach(typeof(CargoInterface), "LoadCargo", new[] { typeof(int) }, nameof(Full));
                Attach(typeof(CargoInterface), "LoadPartialCargo", new[] { typeof(int) }, nameof(Partial));
            }
            catch (Exception error)
            {
                Uninstall();
                TrainerPlugin.Report(error);
            }
        }

        private static void Attach(Type owner, string target, Type[] args, string callback, bool postfix = false)
        {
            var method = AccessTools.Method(owner, target, args);
            if (method == null || method.ReturnType != typeof(void)) throw new MissingMethodException(owner.Name, target);
            var patch = new HarmonyMethod(typeof(DirectCargo), callback);
            if (postfix) hooks.Patch(method, postfix: patch);
            else hooks.Patch(method, prefix: patch);
        }

        internal static void Uninstall()
        {
            ResetMode();
            Harmony h = hooks;
            hooks = null;
            if (h != null)
            {
                try { h.UnpatchSelf(); } catch (Exception error) { TrainerPlugin.Report(error); }
            }
        }

        private static void ResetMode() { enabledCampaign = null; reportError = true; Forget(); }
        private static void Forget() { view = null; viewCampaign = null; viewFleet = null; viewIndex = -1; viewUnit = 0; viewPrefab = null; }
        private static CampaignData Campaign { get { return CampaignManager.instance == null ? null : CampaignManager.instance.campaignData; } }
        private static bool Enabled { get { return enabledCampaign != null && System.Object.ReferenceEquals(enabledCampaign, Campaign); } }

        internal static void DrawToggle(TrainerPanel panel)
        {
            var campaign = Campaign;
            if (campaign == null) return;
            bool prior = Enabled;
            bool next = GUILayout.Toggle(prior, TrainerLocale.T("campaign.direct_cargo"));
            GUILayout.Label(TrainerLocale.T("campaign.direct_cargo_hint"), panel.Muted);
            if (prior != next) { enabledCampaign = next ? campaign : null; reportError = true; }
        }

        private static void Remember(CargoInterface __instance, MobileMapObject __0, int __1)
        {
            Forget();
            int i = __1 == -1 ? 0 : __1;
            if (__instance == null || __0 == null || !Slot(__0, i)) return;
            view = __instance; viewCampaign = Campaign; viewFleet = __0;
            viewIndex = i; viewUnit = __0.unitInstances[i]; viewPrefab = __0.unitPrefabs[i];
        }
        private static bool Slot(MobileMapObject m, int i)
        {
            return i >= 0 && m.unitPrefabs != null && i < m.unitPrefabs.Count && m.unitInstances != null && i < m.unitInstances.Count &&
                m.cellVariables != null && i < m.cellVariables.Count && m.cargo != null && i < m.cargo.Count;
        }
        private static bool Full(CargoInterface __instance, int __0) { return Route(__instance, __0, false); }
        private static bool Partial(CargoInterface __instance, int __0) { return Route(__instance, __0, true); }
        private static bool Route(CargoInterface panel, int row, bool partial)
        {
            if (!Enabled) return true; // original UI and original transfer, unmodified
            try
            {
                var ci = CampaignInterface.instance;
                var cm = CampaignManager.instance;
                if (ci == null || cm == null || panel == null || panel != CargoInterface.instance || !panel.gameObject.activeInHierarchy ||
                    panel != view || !System.Object.ReferenceEquals(viewCampaign, cm.campaignData)) return false;
                GameObjectAnimator selected = ci.currentMapObject;
                if (selected == null || cm.playerMobile == null || !cm.playerMobile.Contains(selected)) return false;
                MobileMapObject m = selected.mobileMapObject;
                int i = ci.GetShipHighlightedIndex();
                if (m == null || m != viewFleet || m.currentFaction != (int)Faction.Player || m.type != 0 || i != viewIndex ||
                    !Slot(m, i) || viewUnit != m.unitInstances[i] || viewPrefab != m.unitPrefabs[i]) return false;
                // Native capacity includes any compatible mod's damage adjustment. Keep it unchanged.
                var capacity = panel.GetMaxStockCarried(viewPrefab, panel.GetPercentDamage(m.cellVariables[i]));
                List<int> after;
                if (!CargoRules.TryChange(m.cargo[i], capacity, row, partial, out after)) return false;
                string encoded = cm.SetIntListToString(after);
                m.cargo[i] = encoded;                      // sole gameplay write; the game's normal campaign save field
                panel.CheckCargo();                        // native labels/direction/partial-button state and land-stock display
            }
            catch (Exception e)
            {
                if (reportError) { TrainerPlugin.ReportWarning("Direct cargo click declined/refresh failed: " + e); reportError = false; }
            }
            return false; // never fall through to an actual shore transfer while direct editing
        }
    }
}
