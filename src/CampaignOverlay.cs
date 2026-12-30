// Copyright (C) 2026 TsukimiYM | GPL-3.0-only with Host Application Linking Exception (see LICENSE and LICENSE-EXCEPTION.md)
using UnityEngine;
using WorldMapStrategyKit;

namespace WotsTrainer109A
{
    internal static class CampaignOverlay
    {
        private static readonly Color32 UnspottedColor = new Color32(255, 168, 51, 190);
        private static CampaignInterface ui;
        private static CampaignManager manager;
        private static MeshRenderer fog;
        private static GameObject fogViewport;
        private static bool fogWasEnabled;
        internal static bool Enabled { get; private set; }

        internal static string Toggle()
        {
            if (Enabled)
            {
                Disable();
                return TrainerLocale.T("campaign.overlay_restored");
            }
            ui = CampaignInterface.instance;
            manager = CampaignManager.instance;
            if (ui == null || manager == null || manager.campaignData == null) return TrainerLocale.T("common.enter_campaign_first");
            Enabled = true;
            Refresh();
            return TrainerLocale.T(fog == null ? "campaign.overlay_drawn_no_fog" : "campaign.overlay_drawn");
        }

        private static bool Active(MobileMapObject obj)
        {
            return obj.type == 0 || (obj.type == 1 && obj.createTimer <= 0f && obj.endurance > 0f);
        }

        internal static void Paint(CampaignInterface source, MobileMapObject obj)
        {
            if (!Enabled || source != ui || obj == null || obj.currentFaction != (int)Faction.Enemy) return;
            var sprite = obj.GetComponentInChildren<SpriteRenderer>();
            if (sprite == null) return;
            Color32 color = ui.factionColours[(int)Faction.Enemy];
            if (!Active(obj)) color.a = 0;
            else if (obj.spottedTimer > 0f && manager != null && manager.spottedContacts != null &&
                manager.spottedContacts.Contains(obj))
            {
                float maxSpot = Utilities.GetMaxSpotTime(obj);
                byte vanillaAlpha = maxSpot > 0f
                    ? (byte)Mathf.Clamp(obj.spottedTimer / maxSpot * 255f, 0f, 255f)
                    : (byte)255;
                color.a = vanillaAlpha < (byte)110 ? (byte)110 : vanillaAlpha;
            }
            else color = UnspottedColor;
            if (sprite.color != (Color)color) sprite.color = color;
        }

        // AI spawns can assign noContactColor directly after SetContactColor. Air groups
        // also start and expire without necessarily passing through the contact list.
        internal static void Refresh()
        {
            if (ui == null || manager == null || ui != CampaignInterface.instance || manager != CampaignManager.instance)
            {
                Disable();
                return;
            }
            if (!ui.gameObject.activeInHierarchy) return;
            HideFog(ui.map);
            foreach (var marker in manager.otherMobile)
                if (marker != null) Paint(ui, marker.mobileMapObject);
        }

        // WMSK reapplies its own renderer state whenever the viewport changes.
        internal static void HideFog(WMSK map)
        {
            if (!Enabled || ui == null || map == null || ui.map != map) return;
            var viewport = map.renderViewport;
            if (viewport != fogViewport || fog == null)
            {
                if (fog != null) fog.enabled = fogWasEnabled;
                fog = null;
                fogViewport = viewport;
                var layer = viewport == null ? null : viewport.transform.Find("FogOfWarLayer");
                if (layer != null) fog = layer.GetComponent<MeshRenderer>();
                if (fog != null) fogWasEnabled = fog.enabled;
            }
            if (fog != null && fog.enabled) fog.enabled = false;
        }

        internal static void Disable()
        {
            if (!Enabled) return;
            // Turn off the postfix before asking vanilla to recompute current opacity.
            Enabled = false;
            if (fog != null) fog.enabled = fogWasEnabled;
            fog = null;
            fogViewport = null;
            if (ui != null && manager != null)
            {
                foreach (var marker in manager.otherMobile)
                {
                    var obj = marker == null ? null : marker.mobileMapObject;
                    if (obj != null && obj.currentFaction == (int)Faction.Enemy)
                        ui.SetContactColor(obj, obj.spottedTimer <= 0f || !Active(obj) || !manager.spottedContacts.Contains(obj));
                }
            }
            ui = null;
            manager = null;
        }
    }
}
