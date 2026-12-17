using System;
using System.Collections.Generic;
using System.Globalization;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace WotsTrainer109A
{
    [BepInPlugin("TrainerDev", "War on the Sea Trainer 1.09A", "1.0.2")]
    [BepInProcess("WarOnTheSea.exe")]
    public sealed class TrainerPlugin : BaseUnityPlugin
    {
        internal const string DisplayVersion = "1.0.2";
        private static TrainerPlugin instance;
        private const int WindowId = 109034;
        private Rect window = new Rect(40, 52, 560, 300);

        private readonly Dictionary<ModuleId, Harmony> installedModules = new Dictionary<ModuleId, Harmony>();
        private readonly List<string> skippedModules = new List<string>();

        private ConfigEntry<bool> enableManualAimLead;
        private readonly string[] menuTabKeys = { "tab.status", "tab.settings" };
        private readonly string[] campaignTabKeys = { "tab.campaign", "tab.carrier", "tab.settings" };
        private readonly string[] combatTabKeys = { "tab.combat", "tab.dispersion", "tab.settings" };
        private readonly string[] basicCombatTabKeys = { "tab.combat", "tab.settings" };
        private string[] activeTabKeys;
        private string[] tabLabels;
        private int menuTab;
        private int tab;
        private int combatTab;
        private string commandPointsInput = "10000";
        private Vector2 settingsScroll;
        private bool boostSettingsExpanded = false;
        private ConfigEntry<float>[] boostEntries;
        private string[] boostInputs;
        private int dispersionNation;
        private string[,] dispersionInputs;
        private Vector2 airScroll;
        private MobileMapObject editedFleet;
        private MapLocation editedBase;
        private BaseWingEntry baseDraft;
        private int baseRevision;
        private List<TrainerPanel.Choice> baseChoices;
        private Vector2 baseScroll;
        private int carrierSlot = -1;
        private int carrierInstance;
        private string carrierPrefab = String.Empty;
        private List<string> aircraft = new List<string>();
        private List<string> counts = new List<string>();
        private List<TrainerPanel.Choice> aircraftChoices;
        private bool visible;
        private bool ready;
        private string message = String.Empty;
        private Vector2 campaignScroll;
        private CampaignData displayedCampaign;
        private TrainerPanel panel;
        private float nextWindowHeight;
        private bool resetFocus;

        private void Awake()
        {
            instance = this;
            TrainerLocale.BindConfig(Config);
            TrainerHotkey.BindConfig(Config);
            UnitBoosts.BindConfig(Config);
            GamePatches.BindFleetSensorConfig(Config);

            TryInstall(ModuleId.CampaignLifecycle, "TrainerDev.109A.lifecycle", GamePatches.InstallLifecycle);
            TryInstall(ModuleId.CampaignOverlay, "TrainerDev.109A.overlay", GamePatches.InstallOverlay);
            if (IsModuleActive(ModuleId.CampaignLifecycle))
                TryInstall(ModuleId.BaseAirSuppression, "TrainerDev.109A.baseAirSuppression", BaseAirSuppression.Install);
            else RecordSkipped(ModuleId.BaseAirSuppression, "Requires CampaignLifecycle.");
            bool registry = TryInstall(ModuleId.AircraftRegistry, "TrainerDev.109A.airRegistry", AircraftRegistry.Install);
            if (registry && IsModuleActive(ModuleId.CampaignLifecycle))
                TryInstall(ModuleId.BaseAirWing, "TrainerDev.109A.baseWing", BaseAirWing.Install);
            else RecordSkipped(ModuleId.BaseAirWing, "Requires campaign lifecycle and aircraft registry.");
            TryInstall(ModuleId.InputIsolation, "TrainerDev.109A.input", TrainerInput.Install);
            bool bridge = TryInstall(ModuleId.SaveAndBattleBridge, "TrainerDev.109A.core", GamePatches.InstallSaveAndBattle);
            TryInstall(ModuleId.FleetSensors, "TrainerDev.109A.fleetSensors", GamePatches.InstallFleetSensors);
            if (bridge)
            {
                if (registry) TryInstall(ModuleId.CarrierEditor, "TrainerDev.109A.airwing", CarrierTools.Install);
                else RecordSkipped(ModuleId.CarrierEditor, "Requires aircraft registry.");
                TryInstall(ModuleId.PortShips, "TrainerDev.109A.port", delegate(Harmony h)
                {
                    PortShips.Install(h);
                    PortShips.SetEnabled(false);
                });
            }
            else
            {
                RecordSkipped(ModuleId.CarrierEditor, "Requires SaveAndBattleBridge.");
                RecordSkipped(ModuleId.PortShips, "Requires SaveAndBattleBridge.");
            }
            TryInstall(ModuleId.CarrierCooldown, "TrainerDev.109A.carrierCD", CarrierCooldown.Install);
            TryInstall(ModuleId.CarrierWeather, "TrainerDev.109A.carrierWeather", CarrierWeather.Install);
            TryInstall(ModuleId.ManualAimLead, "TrainerDev.109A.manualAim", delegate(Harmony h)
            {
                ManualAimLead.Install(h);
                enableManualAimLead = Config.Bind("Combat", "enableManualAimLead", false, "手动主炮/鱼雷小地图预瞄与航时");
                ManualAimLead.SetEnabled(enableManualAimLead.Value);
                enableManualAimLead.SettingChanged += AimSettingChanged;
            });
            TryInstall(ModuleId.ManualDispersion, "TrainerDev.109A.manualDispersion", h => ManualDispersion.Install(h, Config));
            TryInstall(ModuleId.PlayerAirDefense, "TrainerDev.109A.playerUSAA", h => PlayerAirDefense.Install(h, Config));

            ready = true;
            Logger.LogInfo("Trainer " + DisplayVersion + " ready. " + TrainerHotkey.FormatDisplay() +
                " opens the trainer. Active modules: " + installedModules.Count + ".");
            Logger.LogInfo(LicenseNotice.StartupBanner);
        }

        private bool TryInstall(ModuleId id, string harmonyId, Action<Harmony> installer)
        {
            Harmony harmony = null;
            try
            {
                string reason;
                if (!ModuleProbe.Probe(id, out reason))
                {
                    RecordSkipped(id, reason);
                    return false;
                }
                harmony = new Harmony(harmonyId);
                installer(harmony);
                installedModules[id] = harmony;
                return true;
            }
            catch (Exception error)
            {
                try { if (harmony != null) harmony.UnpatchSelf(); }
                catch (Exception rollbackError) { Report(rollbackError); }
                if (id == ModuleId.ManualDispersion)
                {
                    try { ManualDispersion.Cleanup(); }
                    catch (Exception cleanupError) { Report(cleanupError); }
                }
                RecordSkipped(id, error.Message);
                Report(error);
                return false;
            }
        }

        private void RecordSkipped(ModuleId id, string reason)
        {
            skippedModules.Add(id.ToString());
            Logger.LogInfo("Module " + id + " skipped: " + reason);
        }

        internal static bool IsModuleActive(ModuleId id)
        {
            return instance != null && instance.installedModules.ContainsKey(id);
        }

        internal static void Report(Exception error)
        {
            if (instance != null) instance.Logger.LogError(error);
        }

        internal static void ReportWarning(string warning)
        {
            if (instance != null && !String.IsNullOrEmpty(warning))
                instance.Logger.LogWarning(warning);
        }

        private void Update()
        {
            if (TrainerHotkey.IsTriggeredThisFrame())
            {
                visible = !visible;
                TrainerInput.Visible = visible;
                resetFocus = true;
                if (!visible)
                {
                    TrainerInput.CapturingHotkey = false;
                    TrainerInput.TextFocused = false;
                    if (panel != null) panel.Close();
                }
            }
            if (!ready) return;
            LegacyTools.SyncSessionBoundaries();
            LegacyTools.Tick();
        }

        private void LateUpdate()
        {
            if (ready && IsModuleActive(ModuleId.CampaignOverlay) && CampaignOverlay.Enabled)
                CampaignOverlay.Refresh();
        }

        private string[] CurrentTabKeys()
        {
            if (LegacyTools.Combat != null)
                return IsModuleActive(ModuleId.ManualDispersion) ? combatTabKeys : basicCombatTabKeys;
            if (FleetTools.Campaign != null && CampaignInterface.instance != null && CampaignInterface.instance.gameObject.activeInHierarchy)
                return campaignTabKeys;
            return menuTabKeys;
        }

        private void ResetTabInput()
        {
            TrainerInput.CapturingHotkey = false;
            TrainerInput.TextFocused = false;
            panel.Close();
            GUI.FocusControl(null);
        }

        private void DrawTabs(ref int selected)
        {
            for (int i = 0; i < activeTabKeys.Length; i++)
                tabLabels[i] = TrainerLocale.T(activeTabKeys[i]);
            int next = GUILayout.Toolbar(selected, tabLabels, panel.Toolbar, GUILayout.Height(panel.Row + 4));
            if (next != selected)
            {
                selected = next;
                ResetTabInput();
            }
            GUILayout.Space(6);
        }

        private void OnGUI()
        {
            if (IsModuleActive(ModuleId.ManualAimLead) && ManualAimLead.Enabled && Event.current.type == EventType.Repaint) ManualAimLead.Draw();
            if (!visible || !ready) return;
            if (panel == null) panel = new TrainerPanel(GUI.skin, Mathf.Clamp(Mathf.RoundToInt(Screen.height / 88f), 16, 21));
            string[] currentTabKeys = CurrentTabKeys();
            if (activeTabKeys != currentTabKeys)
            {
                activeTabKeys = currentTabKeys;
                tabLabels = new string[activeTabKeys.Length];
                ResetTabInput();
            }
            string captureMessage;
            if (TrainerHotkey.HandleCaptureEvent(Event.current, out captureMessage)) message = captureMessage;
            GUISkin previous = GUI.skin;
            GUI.skin = panel.Skin;
            try
            {
                if (resetFocus) { GUI.FocusControl(null); resetFocus = false; }
                panel.DismissOnOutsideEvent();
                bool carrierPage = activeTabKeys == campaignTabKeys && tab == 1;
                int width = TrainerLocale.IsCompactCjk ? (carrierPage ? 640 : 550) : (carrierPage ? 700 : 640);
                window.width = Mathf.Min(width, Screen.width - 24);
                string title = "War on the Sea Trainer 1.09A  ·  " + TrainerHotkey.FormatDisplay();
                if (nextWindowHeight > 0) window.height = nextWindowHeight;
                window.x = Mathf.Clamp(window.x, 0, Mathf.Max(0, Screen.width - window.width));
                window.y = Mathf.Clamp(window.y, 0, Mathf.Max(0, Screen.height - window.height));
                bool enabled = GUI.enabled;
                Event current = Event.current;
                if (panel.PickerOpen && (current.isMouse || current.isKey || current.type == EventType.ScrollWheel)) GUI.enabled = false;
                try { window = GUILayout.Window(WindowId, window, DrawWindow, title, panel.Window, GUILayout.Width(window.width)); }
                finally { GUI.enabled = enabled; }
                TrainerInput.MainWindow = window;
                panel.DrawPicker();
                if ((TrainerInput.SuppressKeys && current.isKey) || (current.type == EventType.ScrollWheel && window.Contains(current.mousePosition)))
                    current.Use();
            }
            finally { GUI.skin = previous; }
        }

        private void OnDestroy()
        {
            BaseAirSuppression.Clear();
            BaseAirWing.Clear();
            AircraftRegistry.ReleaseLookups();
            TrainerInput.CapturingHotkey = false;
            try { CampaignOverlay.Disable(); } catch (Exception error) { Report(error); }
            try { if (IsModuleActive(ModuleId.PortShips) && PortShips.Ready) PortShips.SetEnabled(false); } catch (Exception error) { Report(error); }
            try { UnitBoosts.ClearAll(); } catch (Exception error) { Report(error); }
            PlayerAirDefense.Enabled = false;
            if (enableManualAimLead != null) enableManualAimLead.SettingChanged -= AimSettingChanged;
            try { ManualAimLead.SetEnabled(false); } catch (Exception error) { Report(error); }
            try { ManualDispersion.Cleanup(); } catch (Exception error) { Report(error); }
            foreach (Harmony harmony in installedModules.Values)
            {
                try { harmony.UnpatchSelf(); }
                catch (Exception error) { Report(error); }
            }
            installedModules.Clear();
            if (panel != null) { panel.Close(); panel.Destroy(); }
            TrainerInput.Visible = false;
            TrainerInput.TextFocused = false;
            if (instance == this) instance = null;
        }

        private void DrawWindow(int id)
        {
            GUILayout.BeginVertical();
            if (activeTabKeys == combatTabKeys || activeTabKeys == basicCombatTabKeys)
            {
                DrawCombat();
            }
            else if (activeTabKeys == campaignTabKeys)
            {
                if (displayedCampaign != FleetTools.Campaign)
                {
                    displayedCampaign = FleetTools.Campaign;
                    editedBase = null;
                    baseDraft = null;
                    baseChoices = null;
                    carrierSlot = -1;
                    aircraftChoices = null;
                    panel.Close();
                }
                DrawTabs(ref tab);
                if (tab == 0) DrawCampaignTools();
                else if (tab == 1) DrawCarrier();
                else DrawSettings();
            }
            else
            {
                DrawTabs(ref menuTab);
                if (menuTab == 1) DrawSettings();
                else
                {
                    GUILayout.Label(TrainerLocale.T("status.idle_hint"));
                    GUILayout.Label(TrainerLocale.F("status.build_info", installedModules.Count, installedModules.Count + skippedModules.Count,
                        TrainerLocale.T(IsModuleActive(ModuleId.InputIsolation) ? "common.enabled" : "common.not_enabled")), panel.Muted);
                    if (skippedModules.Count > 0)
                        GUILayout.Label(TrainerLocale.F("status.skipped_modules", String.Join(", ", skippedModules.ToArray())), panel.Muted);
                }
            }
            if (message.Length != 0) { GUILayout.Space(4); GUILayout.Label(message, panel.Muted); }
            GUILayout.EndVertical();
            if (!panel.PickerOpen)
            {
                string focused = GUI.GetNameOfFocusedControl() ?? String.Empty;
                TrainerInput.TextFocused = focused.StartsWith("TrainerText", StringComparison.Ordinal);
            }
            if (Event.current.type == EventType.Repaint)
                nextWindowHeight = Mathf.Clamp(GUILayoutUtility.GetLastRect().yMax + 12, 76, Screen.height - 24);
            GUI.DragWindow(new Rect(0, 0, window.width, 30));
        }

        private void DrawAirDefense()
        {
            if (!IsModuleActive(ModuleId.PlayerAirDefense)) { GUILayout.Label(TrainerLocale.T("combat.us_aa_missing")); return; }
            var rate = PlayerAirDefense.Accuracy;
            GUILayout.BeginHorizontal();
            PlayerAirDefense.Enabled = GUILayout.Toggle(PlayerAirDefense.Enabled, TrainerLocale.T("combat.us_aa"));
            if (GUILayout.Button("−", GUILayout.Width(36))) rate.Value = Mathf.Max(1f, Mathf.Round(rate.Value * 10f - 1f) / 10f);
            GUILayout.Label("×" + rate.Value.ToString("0.0", CultureInfo.InvariantCulture), GUILayout.Width(56));
            if (GUILayout.Button("+", GUILayout.Width(36))) rate.Value = Mathf.Min(3f, Mathf.Round(rate.Value * 10f + 1f) / 10f);
            GUILayout.EndHorizontal();
        }

        private void DrawCombat()
        {
            DrawTabs(ref combatTab);
            if (combatTab == activeTabKeys.Length - 1) { DrawSettings(); return; }
            if (combatTab == 1) { DrawManualDispersion(); return; }
            if (IsModuleActive(ModuleId.ManualAimLead) && enableManualAimLead != null)
            {
                bool enabled = GUILayout.Toggle(enableManualAimLead.Value, TrainerLocale.T("combat.manual_aim_lead"));
                if (enabled != enableManualAimLead.Value) enableManualAimLead.Value = enabled;
            }
            DrawAirDefense();
            LegacyTools.FastSolutions = GUILayout.Toggle(LegacyTools.FastSolutions, TrainerLocale.T("combat.fast_solutions"));
            LegacyTools.AutoRepair = GUILayout.Toggle(LegacyTools.AutoRepair, TrainerLocale.T("combat.auto_repair"));
            if (GUILayout.Button(TrainerLocale.T("combat.replenish_ammo"))) Run(ExecuteReplenishAmmo);
            if (IsModuleActive(ModuleId.CampaignLifecycle))
            {
                List<Unit> targets = LegacyTools.ResolvePlayerTargets();
                DrawBoostButton(targets, BoostKind.Weapon, TrainerLocale.T("combat.boost_weapon"), UnitBoosts.ApplyWeapon);
                DrawBoostButton(targets, BoostKind.Mobility, TrainerLocale.T("combat.boost_mobility"), UnitBoosts.ApplyMobility);
                DrawBoostButton(targets, BoostKind.Sensor, TrainerLocale.T("combat.boost_sensor"), UnitBoosts.ApplySensors);
            }
            else GUILayout.Label(TrainerLocale.T("combat.boost_disabled"), panel.Muted);
            if (GUILayout.Button(TrainerLocale.T("combat.sink_enemy"))) Run(ExecuteSinkEnemy);
        }

        private static string ExecuteReplenishAmmo()
        {
            return TrainerLocale.F("combat.msg.replenished", LegacyTools.ReplenishSelectedUnits());
        }

        private void DrawBoostButton(List<Unit> targets, BoostKind kind, string title, Action<Unit, bool> apply)
        {
            GroupState state = UnitBoosts.GetGroupState(targets, kind);
            string label = TrainerLocale.T(state == GroupState.AllOn ? "common.state_on" :
                state == GroupState.Partial ? "common.state_partial" : "common.state_off");
            if (!GUILayout.Button(label + " " + title)) return;
            Run(delegate
            {
                if (state == GroupState.NoneSelected) return TrainerLocale.T("combat.msg.select_friendly");
                bool enabled = state != GroupState.AllOn;
                foreach (Unit unit in targets) apply(unit, enabled);
                return TrainerLocale.F(enabled ? "combat.msg.boost_on" : "combat.msg.boost_off", title, targets.Count);
            });
        }

        private static string ExecuteSinkEnemy()
        {
            return TrainerLocale.T(LegacyTools.SinkFocusedEnemyShip() ? "common.done" : "combat.msg.lock_enemy_first");
        }

        private void AimSettingChanged(object sender, EventArgs args)
        {
            if (enableManualAimLead != null) ManualAimLead.SetEnabled(enableManualAimLead.Value);
        }

        private static string FormatMultiplier(float value)
        {
            return value.ToString("G", CultureInfo.InvariantCulture);
        }

        private void DrawCampaignTools()
        {
            if (IsModuleActive(ModuleId.PortShips) && PortShips.Ready)
            {
                bool enabled = GUILayout.Toggle(PortShips.Enabled, TrainerLocale.T("campaign.port_ships"));
                if (enabled != PortShips.Enabled) Run(delegate
                {
                    PortShips.SetEnabled(enabled);
                    return TrainerLocale.T(enabled ? "campaign.port_ships_on" : "campaign.port_ships_off");
                });
                PortShips.DrawPortActions();
            }
            campaignScroll = GUILayout.BeginScrollView(campaignScroll, GUILayout.Height(Mathf.Min(Screen.height * 0.55f, 11 * (panel.Row + 4) + 6)));
            if (IsModuleActive(ModuleId.CarrierWeather))
            {
                bool enabled = GUILayout.Toggle(CarrierWeather.Enabled, TrainerLocale.T("campaign.carrier_weather"));
                if (enabled != CarrierWeather.Enabled) CarrierWeather.SetEnabled(enabled);
            }
            else GUILayout.Label(TrainerLocale.T("campaign.carrier_weather_missing"), panel.Muted);
            if (IsModuleActive(ModuleId.CarrierCooldown))
            {
                bool fast = GUILayout.Toggle(LegacyTools.FastLaunch, TrainerLocale.T("campaign.carrier_cooldown"));
                if (fast != LegacyTools.FastLaunch) CarrierCooldown.SetEnabled(fast);
            }
            else GUILayout.Label(TrainerLocale.T("campaign.carrier_cooldown_missing"), panel.Muted);
            GUILayout.BeginHorizontal();
            GUILayout.Label(TrainerLocale.T("campaign.cp_label"), GUILayout.Width(TrainerLocale.IsCompactCjk ? 124 : 212), GUILayout.MinHeight(panel.Row));
            GUI.SetNextControlName("TrainerTextCommandPoints");
            commandPointsInput = GUILayout.TextField(commandPointsInput, GUILayout.ExpandWidth(true));
            if (GUILayout.Button(TrainerLocale.T("common.apply"), panel.Primary, GUILayout.MinWidth(84), GUILayout.ExpandWidth(false))) Run(delegate
            {
                long delta;
                if (!Int64.TryParse(commandPointsInput, NumberStyles.Integer, CultureInfo.InvariantCulture, out delta))
                    return TrainerLocale.T("campaign.cp_invalid");
                string result;
                LegacyTools.ApplyCommandPointsDelta(delta, out result);
                return result;
            });
            GUILayout.EndHorizontal();
            if (IsModuleActive(ModuleId.FleetSensors))
            {
                bool enhanced = LegacyTools.IsFleetSensorEnhanced(FleetTools.SelectedFleet());
                string state = TrainerLocale.T(enhanced ? "common.state_on" : "common.state_off");
                if (GUILayout.Button(state + " " + TrainerLocale.F("campaign.fleet_sensor", FormatMultiplier(GamePatches.SensorMultiplier))))
                    Run(LegacyTools.ToggleSelectedFleetSensorBoost);
            }
            else GUILayout.Label(TrainerLocale.T("campaign.fleet_sensor_missing"), panel.Muted);
            if (GUILayout.Button(TrainerLocale.T("campaign.reinforce_base"))) Run(LegacyTools.ReinforceSelectedBase);
            if (GUILayout.Button(TrainerLocale.T("campaign.capture_base"))) Run(LegacyTools.CaptureSelectedBase);
            if (IsModuleActive(ModuleId.BaseAirSuppression))
            {
                bool suppressed = BaseAirSuppression.IsSuppressedEnemyBase(LegacyTools.SelectedLocation());
                string state = TrainerLocale.T(suppressed ? "common.state_on" : "common.state_off");
                if (GUILayout.Button(state + " " + TrainerLocale.T("campaign.ignite_base")))
                    Run(BaseAirSuppression.ToggleSelectedEnemyBase);
            }
            if (IsModuleActive(ModuleId.CampaignOverlay))
            {
                if (GUILayout.Button(TrainerLocale.T(CampaignOverlay.Enabled ? "campaign.overlay_on" : "campaign.overlay_off"))) Run(CampaignOverlay.Toggle);
            }
            if (GUILayout.Button(TrainerLocale.T("campaign.toggle_base_ranges"))) Run(LegacyTools.ToggleBaseRangeOverlay);
            GUILayout.EndScrollView();
        }

        private void ReadBoostInputs()
        {
            if (boostEntries == null)
            {
                boostEntries = new[]
                {
                    UnitBoosts.WeaponFireRateMultiplier, UnitBoosts.WeaponMinReloadSeconds, UnitBoosts.WeaponAmmoMultiplier,
                    UnitBoosts.SpeedMultiplier, UnitBoosts.AccelerationMultiplier, UnitBoosts.TurnMultiplier,
                    UnitBoosts.SensorMultiplier, UnitBoosts.VisualMultiplier, UnitBoosts.RadarFloorKm,
                    UnitBoosts.SonarFloorKm, UnitBoosts.VisualFloorKm, UnitBoosts.EsmFloor,
                    GamePatches.FleetSensorMultiplier
                };
                boostInputs = new string[boostEntries.Length];
            }
            for (int i = 0; i < boostEntries.Length; i++)
                boostInputs[i] = boostEntries[i].Value.ToString("R", CultureInfo.InvariantCulture);
        }

        private static string BoostRange(ConfigEntry<float> entry)
        {
            var range = (AcceptableValueRange<float>)entry.Description.AcceptableValues;
            return range.MinValue.ToString(CultureInfo.InvariantCulture) + " – " +
                range.MaxValue.ToString(CultureInfo.InvariantCulture);
        }

        private string SaveBoostInputs(bool reset)
        {
            var values = new float[boostEntries.Length];
            var previous = new float[boostEntries.Length];
            for (int i = 0; i < boostEntries.Length; i++)
            {
                ConfigEntry<float> entry = boostEntries[i];
                if (reset) values[i] = (float)entry.DefaultValue;
                else if (!Single.TryParse(boostInputs[i], NumberStyles.Float, CultureInfo.InvariantCulture, out values[i]) ||
                    Single.IsNaN(values[i]) || Single.IsInfinity(values[i]) ||
                    !entry.Description.AcceptableValues.IsValid(values[i]))
                    return TrainerLocale.F("settings.boost_invalid_range", TrainerLocale.T("boost." + entry.Definition.Key),
                        BoostRange(entry));
                previous[i] = entry.Value;
            }

            bool autoSave = Config.SaveOnConfigSet;
            Config.SaveOnConfigSet = false;
            try
            {
                for (int i = 0; i < boostEntries.Length; i++) boostEntries[i].Value = values[i];
                Config.Save();
            }
            catch
            {
                for (int i = 0; i < boostEntries.Length; i++) boostEntries[i].Value = previous[i];
                throw;
            }
            finally { Config.SaveOnConfigSet = autoSave; }

            ReadBoostInputs();
            if (FleetTools.Campaign != null) LegacyTools.RefreshEnhancedFleets();
            if (LegacyTools.Combat != null) UnitBoosts.ReapplyActiveUnits();
            return TrainerLocale.T(reset ? "settings.boost_reset_done" : "settings.boost_saved");
        }

        private void DrawSettings()
        {
            int languageRows = (TrainerLocale.AvailableCodes.Length + 3) / 4;
            int rows = boostSettingsExpanded ? 18 : languageRows + 6;
            settingsScroll = GUILayout.BeginScrollView(settingsScroll,
                GUILayout.Height(Mathf.Min(Screen.height * 0.6f, rows * (panel.Row + 5))));
            GUILayout.Label(TrainerLocale.T("settings.language_heading"), panel.Heading);
            int current = Array.IndexOf(TrainerLocale.AvailableCodes, TrainerLocale.CurrentCode);
            int next = GUILayout.SelectionGrid(current, TrainerLocale.AvailableNames, 4);
            if (next != current && next >= 0) Run(delegate
            {
                GUI.FocusControl(null);
                TrainerLocale.SetLanguage(TrainerLocale.AvailableCodes[next]);
                return String.Empty;
            });

            GUILayout.Space(10);
            GUILayout.Label(TrainerLocale.T("settings.hotkey_heading"), panel.Heading);
            GUILayout.Label(TrainerLocale.F("settings.hotkey_current", TrainerHotkey.FormatDisplay()), panel.Muted);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(TrainerLocale.T(TrainerInput.CapturingHotkey ?
                "settings.hotkey_press_new" : "settings.hotkey_change"), panel.Primary))
            {
                GUI.FocusControl(null);
                TrainerInput.CapturingHotkey = true;
                message = String.Empty;
            }
            if (GUILayout.Button(TrainerLocale.T("settings.hotkey_reset"), GUILayout.ExpandWidth(false))) Run(delegate
            {
                GUI.FocusControl(null);
                TrainerHotkey.ResetToDefault();
                return TrainerLocale.T("settings.hotkey_reset_done");
            });
            GUILayout.EndHorizontal();

            GUILayout.Space(10);
            if (GUILayout.Button(TrainerLocale.T(boostSettingsExpanded ? "settings.boost_fold_open" : "settings.boost_fold_closed")))
            {
                GUI.FocusControl(null);
                boostSettingsExpanded = !boostSettingsExpanded;
            }
            if (boostSettingsExpanded) DrawBoostSettings();
            GUILayout.EndScrollView();
        }

        private void DrawBoostSettings()
        {
            if (boostEntries == null) ReadBoostInputs();
            for (int i = 0; i < boostEntries.Length; i++)
            {
                ConfigEntry<float> entry = boostEntries[i];
                if (entry == UnitBoosts.WeaponFireRateMultiplier) GUILayout.Label(TrainerLocale.T("settings.boost_group_weapon"), panel.Heading);
                if (entry == UnitBoosts.SpeedMultiplier) GUILayout.Label(TrainerLocale.T("settings.boost_group_mobility"), panel.Heading);
                if (entry == GamePatches.FleetSensorMultiplier) GUILayout.Label(TrainerLocale.T("settings.boost_group_fleet_sensor"), panel.Heading);
                if (entry == UnitBoosts.SensorMultiplier) GUILayout.Label(TrainerLocale.T("settings.boost_group_sensor"), panel.Heading);
                GUILayout.BeginHorizontal();
                GUILayout.Label(TrainerLocale.T("boost." + entry.Definition.Key),
                    GUILayout.Width(TrainerLocale.IsCompactCjk ? 232 : 260), GUILayout.MinHeight(panel.Row));
                GUI.SetNextControlName("TrainerTextBoost" + entry.Definition.Key);
                boostInputs[i] = GUILayout.TextField(boostInputs[i], GUILayout.ExpandWidth(true));
                GUILayout.Label(BoostRange(entry), panel.Muted, GUILayout.Width(106), GUILayout.Height(panel.Row));
                GUILayout.EndHorizontal();
            }
            GUILayout.Space(6);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(TrainerLocale.T("settings.boost_save"), panel.Primary))
            {
                GUI.FocusControl(null);
                Run(() => SaveBoostInputs(false));
            }
            if (GUILayout.Button(TrainerLocale.T("settings.boost_reset")))
            {
                GUI.FocusControl(null);
                Run(() => SaveBoostInputs(true));
            }
            GUILayout.EndHorizontal();
        }

        private void DrawManualDispersion()
        {
            ManualDispersion.Enabled = GUILayout.Toggle(ManualDispersion.Enabled, TrainerLocale.T("dispersion.enable"));
            string[] nations = ManualDispersion.NationLabels();
            int next = GUILayout.Toolbar(dispersionNation, nations, panel.Toolbar, GUILayout.Height(panel.Row + 4));
            if (next != dispersionNation) { dispersionNation = next; GUI.FocusControl(null); }
            if (dispersionInputs == null)
            {
                dispersionInputs = new string[nations.Length, ManualDispersion.ShipCount];
                for (int nation = 0; nation < nations.Length; nation++)
                for (int ship = 0; ship < ManualDispersion.ShipCount; ship++)
                    dispersionInputs[nation, ship] = ManualDispersion.ReadRate(nation, ship).ToString(CultureInfo.InvariantCulture);
            }

            bool compact = TrainerLocale.IsCompactCjk;
            int shipWidth = compact ? 64 : 104;
            int rangeWidth = compact ? 96 : 132;
            int rateWidth = compact ? 144 : 166;
            int shapeWidth = compact ? 144 : 180;
            GUILayout.BeginHorizontal();
            GUILayout.Label(TrainerLocale.T("dispersion.col.ship_type"), panel.Muted, GUILayout.Width(shipWidth));
            GUILayout.Label(TrainerLocale.T("dispersion.col.ref_range"), panel.Muted, GUILayout.Width(rangeWidth));
            GUILayout.Label(TrainerLocale.T("dispersion.col.effective_rate"), panel.Muted, GUILayout.Width(rateWidth));
            GUILayout.Label(TrainerLocale.T("dispersion.col.shape"), panel.Muted, GUILayout.Width(shapeWidth));
            GUILayout.EndHorizontal();
            for (int ship = 0; ship < ManualDispersion.ShipCount; ship++)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label(ManualDispersion.ShipTypeLabel(ship), GUILayout.Width(shipWidth), GUILayout.MinHeight(panel.Row));
                GUILayout.Label(DispersionModel.ReferenceMetres[ship] / 1000 + " km", panel.Muted, GUILayout.Width(rangeWidth), GUILayout.MinHeight(panel.Row));
                GUI.SetNextControlName("TrainerTextDispersion" + dispersionNation + "." + ship);
                dispersionInputs[dispersionNation, ship] = GUILayout.TextField(dispersionInputs[dispersionNation, ship], 12, GUILayout.Width(rateWidth));
                GUILayout.Label(ManualDispersion.Shape(dispersionNation, ship), panel.Muted, GUILayout.Width(shapeWidth), GUILayout.MinHeight(panel.Row));
                GUILayout.EndHorizontal();
            }
            GUILayout.Label(TrainerLocale.T("dispersion.hint"), panel.Muted, GUILayout.MinHeight(panel.Row));
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(TrainerLocale.T("dispersion.btn.save_nation"), panel.Primary)) Run(delegate
            {
                ManualDispersion.SaveRates(Config, dispersionNation, dispersionInputs);
                return TrainerLocale.F("dispersion.msg.saved_nation", ManualDispersion.NationLabel(dispersionNation));
            });
            if (GUILayout.Button(TrainerLocale.T("dispersion.btn.reset_nation")))
            {
                GUI.FocusControl(null);
                Run(delegate
                {
                    ManualDispersion.ResetNationRates(Config, dispersionNation, dispersionInputs);
                    return TrainerLocale.F("dispersion.msg.reset_nation", ManualDispersion.NationLabel(dispersionNation));
                });
            }
            if (GUILayout.Button(TrainerLocale.T("dispersion.btn.reset_all")))
            {
                GUI.FocusControl(null);
                Run(delegate
                {
                    ManualDispersion.ResetAllRates(Config, dispersionInputs);
                    return TrainerLocale.T("dispersion.msg.reset_all");
                });
            }
            GUILayout.EndHorizontal();
        }

        private void DrawBaseWing(MapLocation location)
        {
            var manager = CampaignManager.instance;
            if (location != editedBase || baseRevision != BaseAirWing.Revision || !BaseAirWing.Matches(manager, location, baseDraft))
            {
                baseDraft = BaseAirWing.Draft(manager, location);
                baseRevision = BaseAirWing.Revision;
                baseChoices = AircraftRegistry.Choices();
                editedBase = location;
                baseScroll = Vector2.zero;
                panel.Close();
            }
            GUILayout.Label(TrainerLocale.T("base_air.target_label") + " " + location.locationName);
            GUILayout.Label(TrainerLocale.T("base_air.hint"), panel.Muted);
            var draft = baseDraft;
            baseScroll = GUILayout.BeginScrollView(baseScroll, GUILayout.Height(Mathf.Min(draft.types.Count, 6) * (panel.Row + 5) + 3));
            for (int i = 0; i < draft.types.Count; ++i)
            {
                int row = i;
                GUILayout.BeginHorizontal();
                GUILayout.Label((i + 1).ToString(CultureInfo.InvariantCulture), panel.Muted, GUILayout.Width(26));
                panel.Select(TrainerCatalog.AircraftTitle(FleetTools.DisplayName(draft.types[i])), TrainerLocale.F("carrier.picker_slot_title", i + 1),
                    baseChoices, draft.types[i], delegate(string plane)
                    {
                        if (location == LegacyTools.SelectedLocation() && draft == baseDraft && BaseAirWing.Matches(manager, location, draft))
                            draft.types[row] = plane;
                    }, "PlaneSearchInput");
                int cap = location.aircraft0Numbers != null && i < location.aircraft0Numbers.Count ? location.aircraft0Numbers[i] : 0;
                GUILayout.Label(cap + " " + TrainerLocale.T("carrier.unit_aircraft"), cap == 0 ? panel.Muted : GUI.skin.label,
                    GUILayout.Width(TrainerLocale.IsCompactCjk ? 60 : 94));
                GUILayout.EndHorizontal();
            }
            GUILayout.EndScrollView();
            GUILayout.BeginHorizontal();
            GUILayout.FlexibleSpace();
            if (GUILayout.Button(TrainerLocale.T("airwing.restore")))
                Run(delegate { BaseAirWing.Apply(location, draft, true); return TrainerLocale.F("base_air.msg.restored", location.locationName); });
            if (GUILayout.Button(TrainerLocale.T("base_air.save_btn"), panel.Primary, GUILayout.MinWidth(235), GUILayout.ExpandWidth(false)))
                Run(delegate { BaseAirWing.Apply(location, draft, false); return TrainerLocale.F("base_air.msg.updated", location.locationName); });
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
        }

        private void DrawCarrier()
        {
            var location = LegacyTools.SelectedLocation();
            MobileMapObject fleet = FleetTools.SelectedFleet();
            if (location != editedBase || (editedFleet != null && fleet != editedFleet)) panel.Close();
            if (location != editedBase) { editedBase = location; baseDraft = null; }
            if (fleet != editedFleet) { editedFleet = fleet; carrierSlot = -1; }
            if (fleet == null)
            {
                if (location == null || location.currentFaction != 0) { GUILayout.Label(TrainerLocale.T("carrier.select_fleet")); return; }
                if (location.airfieldLevel <= 0) { panel.Close(); GUILayout.Label(TrainerLocale.T("base_air.no_airfield")); return; }
                if (!IsModuleActive(ModuleId.BaseAirWing)) { GUILayout.Label(TrainerLocale.T("base_air.unavailable")); return; }
                if (CampaignManager.instance == null || !BaseAirWing.CanShow(location)) { panel.Close(); GUILayout.Label(TrainerLocale.T("base_air.msg.invalid")); return; }
                DrawBaseWing(location);
                return;
            }
            if (!IsModuleActive(ModuleId.CarrierEditor) || !CarrierTools.Ready) { GUILayout.Label(TrainerLocale.T("carrier.patch_missing")); return; }
            if (fleet == editedFleet && carrierSlot >= 0 && CampaignManager.instance != null)
                carrierSlot = CampaignManager.instance.GetIndexOfShipInMobileMapObject(fleet, carrierPrefab, carrierInstance);
            if (fleet != editedFleet || !CarrierTools.CanEdit(fleet, carrierSlot))
            {
                editedFleet = fleet;
                carrierSlot = -1;
            }
            var carriers = new List<TrainerPanel.Choice>();
            for (int i = 0; i < fleet.unitPrefabs.Count; i++)
            {
                if (!CarrierTools.CanEdit(fleet, i)) continue;
                string identity = FleetTools.MakeToken(fleet.unitInstances[i]) + "/" + fleet.unitPrefabs[i];
                carriers.Add(new TrainerPanel.Choice(identity, fleet.unitDisplayNames[i], "#" + (i + 1)));
            }
            if (carriers.Count == 0) { GUILayout.Label(TrainerLocale.T("carrier.no_carrier")); return; }
            GUILayout.BeginHorizontal();
            GUILayout.Label(TrainerLocale.T("carrier.target_label"), GUILayout.Width(TrainerLocale.IsCompactCjk ? 100 : 166), GUILayout.MinHeight(panel.Row));
            panel.Select(carrierSlot < 0 ? TrainerLocale.T("carrier.choose_carrier") : fleet.unitDisplayNames[carrierSlot], TrainerLocale.T("carrier.picker_carrier_title"), carriers,
                carrierSlot < 0 ? null : FleetTools.MakeToken(carrierInstance) + "/" + carrierPrefab,
                delegate(string choice)
                {
                    if (fleet != FleetTools.SelectedFleet() || CampaignManager.instance == null) return;
                    int delimiter = choice.IndexOf('/');
                    int slot = CampaignManager.instance.GetIndexOfShipInMobileMapObject(fleet,
                        choice.Substring(delimiter + 1), FleetTools.InstanceFromToken(choice.Substring(0, delimiter)));
                    if (CarrierTools.CanEdit(fleet, slot)) Run(delegate { SelectCarrier(fleet, slot); return String.Empty; });
                });
            GUILayout.EndHorizontal();
            if (carrierSlot < 0) return;
            GUILayout.Label(TrainerLocale.T("carrier.edit_hint"), panel.Muted);
            GUILayout.Space(4);
            airScroll = GUILayout.BeginScrollView(airScroll, GUILayout.Height(Mathf.Min(aircraft.Count, 6) * (panel.Row + 5) + 3));
            for (int i = 0; i < aircraft.Count; i++)
            {
                int row = i;
                GUILayout.BeginHorizontal();
                GUILayout.Label((i + 1).ToString(CultureInfo.InvariantCulture), panel.Muted, GUILayout.Width(26), GUILayout.Height(panel.Row));
                panel.Select(TrainerCatalog.AircraftTitle(FleetTools.DisplayName(aircraft[i])), TrainerLocale.F("carrier.picker_slot_title", i + 1),
                    aircraftChoices, aircraft[i], delegate(string plane)
                    {
                        if (fleet == FleetTools.SelectedFleet() && row < aircraft.Count) aircraft[row] = plane;
                    }, "PlaneSearchInput");
                GUI.SetNextControlName("TrainerTextAircraftCount" + i);
                counts[i] = GUILayout.TextField(counts[i], 3, GUILayout.Width(60));
                GUILayout.Label(TrainerLocale.T("carrier.unit_aircraft"), panel.Muted, GUILayout.Width(TrainerLocale.IsCompactCjk ? 30 : 58), GUILayout.Height(panel.Row));
                GUILayout.EndHorizontal();
            }
            GUILayout.EndScrollView();
            GUILayout.Space(7);
            GUILayout.BeginHorizontal();
            GUILayout.FlexibleSpace();
            if (GUILayout.Button(TrainerLocale.T("airwing.restore"))) Run(delegate
            {
                CarrierTools.RestoreDefault(fleet, carrierSlot);
                SelectCarrier(fleet, carrierSlot);
                return TrainerLocale.F("carrier.msg.restored", fleet.unitDisplayNames[carrierSlot]);
            });
            if (GUILayout.Button(TrainerLocale.T("carrier.save_btn"), panel.Primary, GUILayout.MinWidth(235), GUILayout.ExpandWidth(false))) Run(delegate
            {
                var numbers = new List<int>();
                foreach (string value in counts)
                {
                    int parsed;
                    if (!Int32.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out parsed))
                        throw new InvalidOperationException(TrainerLocale.T("carrier.msg.int_required"));
                    numbers.Add(parsed);
                }
                CarrierTools.Apply(fleet, carrierSlot, aircraft, numbers);
                return TrainerLocale.F("carrier.msg.updated", fleet.unitDisplayNames[carrierSlot]);
            });
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
        }

        private void SelectCarrier(MobileMapObject fleet, int slot)
        {
            var types = CarrierTools.CurrentTypes(fleet, slot);
            var quantities = CarrierTools.CurrentCounts(fleet, slot);
            if (types.Count != quantities.Count) throw new InvalidOperationException(TrainerLocale.T("carrier.msg.length_mismatch"));
            aircraftChoices = AircraftRegistry.Choices();
            editedFleet = fleet;
            carrierSlot = slot;
            carrierPrefab = fleet.unitPrefabs[slot];
            carrierInstance = fleet.unitInstances[slot];
            aircraft = types;
            counts = quantities.ConvertAll(delegate(int count) { return count.ToString(CultureInfo.InvariantCulture); });
            airScroll = Vector2.zero;
        }

        private void Run(Func<string> action)
        {
            try { message = action(); }
            catch (InvalidOperationException error) { message = error.Message; }
            catch (Exception error) { message = TrainerLocale.T("common.op_failed"); Report(error); }
        }
    }
}
