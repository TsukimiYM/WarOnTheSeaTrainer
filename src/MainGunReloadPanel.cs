// Copyright (C) 2026 TsukimiYM | GPL-3.0-only with Host Application Linking Exception (see LICENSE and LICENSE-EXCEPTION.md)
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace WotsExtendedTrainer
{
    internal sealed class MainGunReloadPanel
    {
        private const string Key = "combat.main_reload.";
        private const string TextPrefix = "TrainerTextMainGunReload";
        private enum View { Folded, Unavailable, Active, Blocked, Select, Edit }
        private bool expanded, shownActive;
        private View view;
        private MainGunReload.Draft shownDraft;
        private string shownNotice;
        private int epoch = -1;
        private MainGunReload.Draft draft;
        private Unit draftOwner;
        private string notice;
        private Vector2 scroll;
        private GUIStyle styleBasis, note, time;
        private Font styleFont;
        private int styleSize;

        private void MatchStyles(TrainerPanel panel)
        {
            GUIStyle basis = panel.Muted;
            if (ReferenceEquals(styleBasis, basis) && ReferenceEquals(styleFont, basis.font) && styleSize == basis.fontSize)
                return;
            styleBasis = basis;
            styleFont = basis.font;
            styleSize = basis.fontSize;
            note = new GUIStyle(basis) { wordWrap = true };
            time = new GUIStyle(basis) { wordWrap = false, clipping = TextClipping.Clip };
        }

        private void ClearDraft()
        {
            if (!ReferenceEquals(draftOwner, null))
            {
                string focused = GUI.GetNameOfFocusedControl();
                if (focused != null && focused.StartsWith(TextPrefix, StringComparison.Ordinal))
                    GUI.FocusControl(null);
            }
            draftOwner = null;
            draft = null;
            notice = null;
            scroll = Vector2.zero;
        }

        // A Layout owns the control tree until the next Layout, even if a click has been consumed.
        // Keep drawing the same groups/rows while input is applied to the live model.
        private void CaptureLayout(List<Unit> selection)
        {
            if (epoch != MainGunReload.BattleEpoch)
            {
                epoch = MainGunReload.BattleEpoch;
                expanded = false;
                ClearDraft();
            }

            shownActive = MainGunReload.Active;
            shownDraft = null;
            shownNotice = null;
            if (!expanded) { view = View.Folded; return; }
            if (!MainGunReload.Ready) { view = View.Unavailable; return; }
            if (shownActive) { view = View.Active; shownDraft = MainGunReload.ActiveDraft; return; }
            if (UnitBoosts.WeaponEnhancementActive) { ClearDraft(); view = View.Blocked; return; }
            Unit selected = MainGunReload.SelectedShip(selection);
            if (!ReferenceEquals(selected, draftOwner))
            {
                ClearDraft();
                draftOwner = selected;
            }
            if (selected == null) { view = View.Select; return; }
            if (draft == null) draft = MainGunReload.Inspect(selected);
            shownDraft = draft;
            shownNotice = notice;
            view = View.Edit;
        }

        internal void Draw(List<Unit> selection, TrainerPanel panel)
        {
            if (Event.current.type == EventType.Layout) CaptureLayout(selection);
            string title = (view != View.Folded ? "▾ " : "▸ ") + TrainerLocale.T(Key + "title");
            if (shownActive) title += "  " + TrainerLocale.T(Key + "active");
            if (GUILayout.Button(title, panel.Dropdown))
            {
                GUI.FocusControl(null);
                expanded = view == View.Folded;
            }
            if (view == View.Folded) return;

            MatchStyles(panel);
            if (view == View.Unavailable) { GUILayout.Label(TrainerLocale.T(Key + "unavailable"), note); return; }
            if (view == View.Blocked) { GUILayout.Label(TrainerLocale.T(Key + "blocked"), note); return; }
            if (view == View.Select) { GUILayout.Label(TrainerLocale.T(Key + "select"), note); return; }
            if (view == View.Active)
            {
                GUILayout.Label(TrainerLocale.F(Key + "active_ship", ShipName(shownDraft.Owner)), note);
                DrawGroups(shownDraft, panel, true);
                if (GUILayout.Button(TrainerLocale.T(Key + "off")) && ReferenceEquals(shownDraft, MainGunReload.ActiveDraft))
                {
                    GUI.FocusControl(null);
                    MainGunReload.Disable();
                    notice = null;
                }
                return;
            }

            GUILayout.Label(TrainerLocale.F(Key + "selected_ship", ShipName(draftOwner)), note);
            if (shownDraft == null || shownDraft.Groups.Count == 0)
            {
                GUILayout.Label(TrainerLocale.T(Key + "no_guns"), note);
                return;
            }

            DrawGroups(shownDraft, panel, false);
            GUILayout.Label(TrainerLocale.T(Key + "hint"), note);
            if (shownDraft.Groups.Exists(g => MainGunReload.IntervalMinimum(g.Interval) < 0.1f))
                GUILayout.Label(TrainerLocale.T(Key + "fast_hint"), note);
            if (GUILayout.Button(TrainerLocale.T(Key + "on"), panel.Primary) && epoch == MainGunReload.BattleEpoch)
            {
                GUI.FocusControl(null);
                MainGunReload.Result result = MainGunReload.Enable(shownDraft, selection);
                notice = result == MainGunReload.Result.Enabled ? null : Key + result.ToString().ToLowerInvariant();
                if (result == MainGunReload.Result.Stale) draft = null;
            }
            if (shownNotice != null) GUILayout.Label(TrainerLocale.T(shownNotice), note);
        }

        private void DrawGroups(MainGunReload.Draft current, TrainerPanel panel, bool readOnly)
        {
            bool scrolling = current.Groups.Count > 2;
            if (scrolling) scroll = GUILayout.BeginScrollView(scroll, GUILayout.MaxHeight(panel.Row * 6));
            for (int i = 0; i < current.Groups.Count; i++)
            {
                MainGunReload.Group group = current.Groups[i];
                string caption = !String.IsNullOrEmpty(group.Name) ? group.Name :
                    !String.IsNullOrEmpty(group.Model) ? group.Model : TrainerLocale.T(Key + "generic_gun");
                string groupKey = Key + (group.Mounts.Count == 1 ? "group_single" : "group");
                GUILayout.Label(TrainerLocale.F(groupKey, i + 1, caption, group.Mounts.Count), panel.Heading);
                if (group.Interval > 0f)
                    group.IntervalText = DrawTime("interval", group.Interval, group.AcceptedInterval, group.IntervalText, i, readOnly);
                if (group.Reload > 0f)
                    group.ReloadText = DrawTime("magazine", group.Reload, group.AcceptedReload, group.ReloadText, i, readOnly);
            }
            if (scrolling) GUILayout.EndScrollView();
        }

        private string DrawTime(string kind, float original, float accepted, string value, int group, bool readOnly)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(TrainerLocale.T(Key + kind), GUILayout.ExpandWidth(false));
            GUILayout.FlexibleSpace();
            GUILayout.Label(TrainerLocale.F(Key + "original", FormatSeconds(original)), time, GUILayout.ExpandWidth(false));
            if (readOnly)
            {
                // Use the accepted number and the label's natural width, not the input-box width.
                GUILayout.Label(TrainerLocale.F(Key + "target", FormatSeconds(accepted)), time, GUILayout.ExpandWidth(false));
            }
            else
            {
                GUI.SetNextControlName(TextPrefix + group + kind);
                value = GUILayout.TextField(value, 16, GUILayout.Width(104));
            }
            GUILayout.EndHorizontal();
            return value;
        }

        private static string FormatSeconds(float seconds) { return seconds.ToString("G", CultureInfo.InvariantCulture); }

        private static string ShipName(Unit unit)
        {
            if (unit != null)
            {
                if (!String.IsNullOrEmpty(unit.unitInstanceName)) return unit.unitInstanceName;
                if (unit.unitData != null && !String.IsNullOrEmpty(unit.unitData.unitName)) return unit.unitData.unitName;
            }
            return TrainerLocale.T(Key + "generic_ship");
        }
    }
}
