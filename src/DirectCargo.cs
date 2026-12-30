// SPDX-License-Identifier: GPL-3.0-only WITH LicenseRef-Host-Application-Linking-Exception
using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Bootstrap;
using HarmonyLib;
using UnityEngine;
using WorldMapStrategyKit;

namespace WotsTrainer109A
{
    // Integrated campaign tool. Trainer owns lifecycle, input isolation, and Harmony rollback.
    internal static class DirectCargo
    {
        internal const string LegacyId = "com.tsukimi.wots.trainer.directcargo";
        private static CampaignData enabledCampaign;
        private static CargoInterface view;
        private static CampaignData viewCampaign;
        private static MobileMapObject viewFleet;
        private static int viewIndex = -1, viewUnit;
        private static string viewPrefab;
        private static bool reportError = true;

        internal static bool LegacyPresent { get { return Chainloader.PluginInfos.ContainsKey(LegacyId); } }

        internal static void Install(Harmony harmony)
        {
            ResetMode();
            Attach(harmony, "SetCargoInterface", new[] {typeof(MobileMapObject), typeof(int), typeof(MapLocation)}, "Remember", false);
            Attach(harmony, "LoadCargo", new[] {typeof(int)}, "Full", true);
            Attach(harmony, "LoadPartialCargo", new[] {typeof(int)}, "Partial", true);
        }

        private static void Attach(Harmony harmony, string target, Type[] args, string hook, bool prefix)
        {
            var method = typeof(CargoInterface).GetMethod(target, BindingFlags.Public | BindingFlags.Instance, null, args, null);
            if (method == null || method.ReturnType != typeof(void)) throw new MissingMethodException("CargoInterface", target);
            var patch = new HarmonyMethod(typeof(DirectCargo), hook);
            if (prefix) harmony.Patch(method, prefix:patch); else harmony.Patch(method, postfix:patch);
        }

        internal static void ResetMode() { enabledCampaign = null; reportError = true; Forget(); }
        private static void Forget() { view = null; viewCampaign = null; viewFleet = null; viewIndex = -1; viewPrefab = null; }
        private static CampaignData Campaign { get { return CampaignManager.instance == null ? null : CampaignManager.instance.campaignData; } }
        private static bool Enabled { get { return enabledCampaign != null && System.Object.ReferenceEquals(enabledCampaign, Campaign); } }
        private static string Label()
        {
            string code = Language();
            switch (code)
            {
                case "zh-CN":return "货物直改：装卸不依赖港口或岸上库存";
                case "ja":return "船内の積荷を直接増減（港・陸上在庫不要）";
                case "ko":return "함선 화물 직접 편집 (항구·육상 재고 불필요)";
                case "de":return "Schiffsladung direkt ändern (ohne Hafenbestand)";
                case "fr":return "Modifier la cargaison sans port ni stock à terre";
                case "ru":return "Прямая правка груза (без порта и запасов)";
                case "es":return "Modificar carga sin puerto ni existencias en tierra";
                default:return "Direct ship cargo (no port or shore stock)";
            }
        }
        private static string Language() { return TrainerLocale.CurrentCode; }
        private static string Warning()
        {
            switch (Language())
            {
                case "zh-CN": return "装卸完成后请关闭，以免误操作";
                case "ja": return "誤操作を防ぐため、積み降ろし後はオフにしてください。";
                case "ko": return "실수로 편집하지 않도록 적재·하역 후 끄세요.";
                case "de": return "Nach dem Be- oder Entladen ausschalten, um Fehlbedienung zu vermeiden.";
                case "fr": return "Désactivez après le transfert pour éviter les erreurs.";
                case "ru": return "Отключите после погрузки или разгрузки во избежание ошибок.";
                case "es": return "Desactívalo después de cargar o descargar para evitar errores.";
                default: return "Turn off after loading or unloading to avoid accidental edits.";
            }
        }
        internal static void DrawToggle()
        {
            var campaign = Campaign;
            if (campaign == null || LegacyPresent) { ResetMode(); return; }
            bool prior = Enabled;
            bool next = GUILayout.Toggle(prior, Label());
            GUILayout.Label(Warning());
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
            if (LegacyPresent) { ResetMode(); return true; }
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
