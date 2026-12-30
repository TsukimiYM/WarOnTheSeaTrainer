using System;
using System.Collections.Generic;
using System.Globalization;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace WotsExtendedTrainer
{
    [BepInPlugin("TrainerDev", "War on the Sea Trainer", "1.1.0")]
    [BepInProcess("WarOnTheSea.exe")]
    public sealed class TrainerPlugin : BaseUnityPlugin
    {
        internal const string DisplayVersion = "1.1.0";
        private static TrainerPlugin instance;
        private const int WindowId = 109034;
        private Rect window = new Rect(40, 52, 560, 300);

        private readonly Dictionary<ModuleId, Harmony> installedModules = new Dictionary<ModuleId, Harmony>();
        private readonly Dictionary<ModuleId, string> moduleErrors = new Dictionary<ModuleId, string>();
        private CapabilityReport capabilities;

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
        private int dispersionProfile;
        private string dispersionSpreadInput;
        private string dispersionSigmaInput;
        private string dispersionLabelLanguage;
        private string[] dispersionLabels;
        private GUIContent[] dispersionChoiceContent;
        private GUIContent dispersionHintContent;
        private GUIContent dispersionSpreadLabel;
        private GUIContent dispersionSigmaLabel;
        private GUIStyle dispersionSettingLabelStyle;
        private float dispersionSettingLabelWidth;
        private float dispersionSpreadLabelHeight;
        private float dispersionSigmaLabelHeight;
        private GUIStyle dispersionHintStyle;
        private GUIStyle dispersionChoiceStyle;
        private Vector2 dispersionScroll;
        private float dispersionLayoutWidth = -1f;
        private float dispersionGridHeight;
        private float dispersionHintHeight;
        private int dispersionColumns;
        private Vector2 baseAirScroll;
        private MapLocation editedAirfield;
        private int baseRevision = -1;
        private List<string> baseDraft;
        private List<TrainerPanel.Choice> baseChoices;
        private Vector2 airScroll;
        private MobileMapObject editedFleet;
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
        private readonly MainGunReloadPanel mainGunReloadPanel = new MainGunReloadPanel();
        private bool resetFocus;

        internal static bool IsCarrierEditorActive { get; private set; }

        private void Awake()
        {
            TrainerLocale.BindConfig(Config);
            instance = this;
            TrainerHotkey.BindConfig(Config);
            UnitBoosts.BindConfig(Config);
            capabilities = GameCapabilities.Detect();
            Logger.LogInfo("WOTS Extended Trainer " + DisplayVersion + " detected " + capabilities.FormatSummary());
            if (!capabilities.IsVerifiedBuild)
            {
                Logger.LogWarning("未验证构建（按单方法结构校验降级探测），Assembly-CSharp.dll SHA-256=" + capabilities.AssemblyHash);
                foreach (ModuleId id in (ModuleId[])Enum.GetValues(typeof(ModuleId)))
                {
                    CapabilityStatus st = capabilities.Get(id);
                    if (st.Supported)
                        Logger.LogInfo("  [放行] " + id);
                    else
                        Logger.LogWarning("  [熔断] " + id + ": " + st.Reason);
                }
            }

            TryInstall(ModuleId.CampaignLifecycle, "TrainerDev.lifecycle", GamePatches.InstallLifecycle);
            if (IsModuleActive(ModuleId.CampaignLifecycle))
            {
                MainGunReload.Install("TrainerDev.mainGunReload");
                DirectCargo.Install("TrainerDev.directCargo");
            }
            TryInstall(ModuleId.CampaignOverlay, "TrainerDev.overlay", GamePatches.InstallOverlay);
            if (IsModuleActive(ModuleId.CampaignLifecycle))
                TryInstall(ModuleId.BaseAirSuppression, "TrainerDev.baseAirSuppression", BaseAirSuppression.Install);
            else RecordSkipped(ModuleId.BaseAirSuppression, "Requires CampaignLifecycle.");
            bool registryReady = TryInstall(ModuleId.AircraftRegistry, "TrainerDev.airRegistry", AircraftRegistry.Install);
            if (registryReady && IsModuleActive(ModuleId.CampaignLifecycle))
                TryInstall(ModuleId.BaseAircraft, "TrainerDev.baseAircraft", BaseAircraft.Install);
            else RecordSkipped(ModuleId.BaseAircraft, "Requires campaign lifecycle and aircraft registry.");
            bool inputReady = TryInstall(ModuleId.InputIsolation, "TrainerDev.input", TrainerInput.Install);

            if (TryInstall(ModuleId.ManualAimLead, "TrainerDev.manualAim", ManualAimLead.Install))
            {
                enableManualAimLead = Config.Bind("Combat", "enableManualAimLead", false, "手动主炮/鱼雷小地图预瞄与航时");
                ManualAimLead.SetEnabled(enableManualAimLead.Value);
                enableManualAimLead.SettingChanged += AimSettingChanged;
            }

            bool saveBridgeReady = TryInstall(ModuleId.SaveAndBattleBridge, "TrainerDev.core", GamePatches.InstallSaveAndBattle);
            if (saveBridgeReady && registryReady)
                IsCarrierEditorActive = TryInstall(ModuleId.CarrierEditor, "TrainerDev.airwing", CarrierTools.Install);
            else
                RecordSkipped(ModuleId.CarrierEditor, "Requires save bridge and aircraft registry.");

            if (saveBridgeReady && TryInstall(ModuleId.PortShips, "TrainerDev.port", PortShips.Install))
            {
                PortShips.SetEnabled(false);
            }
            else if (!saveBridgeReady)
            {
                RecordSkipped(ModuleId.PortShips, "依赖 SaveAndBattleBridge 未加载。");
            }

            TryInstall(ModuleId.CarrierCooldown, "TrainerDev.carrierCD", CarrierCooldown.Install);
            TryInstall(ModuleId.CarrierWeather, "TrainerDev.carrierWeather", CarrierWeather.Install);
            TryInstall(ModuleId.ManualDispersion, "TrainerDev.manualDispersion", delegate(Harmony h) { ManualDispersion.Install(h, Config); });

            if(capabilities.IsVerifiedBuild && IsCarrierEditorActive && IsModuleActive(ModuleId.BaseAircraft))WotsAirOps.SteamAirHooks.Install(Config);
            ready = true;
            Logger.LogInfo("Trainer " + DisplayVersion + " ready. " + TrainerHotkey.FormatDisplay() + " opens the trainer. Input isolation: " + inputReady +
                ". Manual aim: " + IsModuleActive(ModuleId.ManualAimLead) +
                ". Active modules: " + installedModules.Count + ".");
            Logger.LogInfo(LicenseNotice.StartupBanner);
        }

        private bool TryInstall(ModuleId id, string harmonyId, Action<Harmony> installer)
        {
            CapabilityStatus status = capabilities.Get(id);
            if (!status.Supported)
            {
                RecordSkipped(id, status.Reason);
                return false;
            }
            var harmony = new Harmony(harmonyId);
            try
            {
                installer(harmony);
                installedModules[id] = harmony;
                return true;
            }
            catch (Exception error)
            {
                try { harmony.UnpatchSelf(); }
                catch (Exception rollbackError) { Report(rollbackError); }
                moduleErrors[id] = error.Message;
                Report(error);
                return false;
            }
        }

        private void RecordSkipped(ModuleId id, string reason)
        {
            moduleErrors[id] = reason;
            Logger.LogInfo("Module " + id + " skipped: " + reason);
        }

        internal static bool IsModuleActive(ModuleId id)
        {
            return instance != null && instance.installedModules.ContainsKey(id);
        }

        private int CountActiveHighRiskModules()
        {
            int count = 0;
            if (IsModuleActive(ModuleId.SaveAndBattleBridge)) count++;
            if (IsModuleActive(ModuleId.PortShips)) count++;
            if (IsModuleActive(ModuleId.CarrierEditor)) count++;
            if (IsModuleActive(ModuleId.CarrierCooldown)) count++;
            if (IsModuleActive(ModuleId.CarrierWeather)) count++;
            if (IsModuleActive(ModuleId.ManualDispersion)) count++;
            return count;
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
            if (!WotsAirOps.CampaignAirOpsEntry.CapturesInput && TrainerHotkey.IsTriggeredThisFrame())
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
            MainGunReload.Sweep();
            if (capabilities != null && capabilities.IsSupported(ModuleId.BasicCombatTools))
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
            if (ManualAimLead.Enabled && Event.current.type == EventType.Repaint) ManualAimLead.Draw();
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
                string title = "War on the Sea Trainer  ·  " + TrainerHotkey.FormatDisplay();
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
            DirectCargo.Uninstall();
            MainGunReload.Uninstall();
            try { UnitBoosts.ClearAll(); } catch (Exception error) { Report(error); }
            BaseAirSuppression.Clear();
            BaseAircraft.Clear();
            AircraftRegistry.ReleaseLookups();
            TrainerInput.CapturingHotkey = false;
            try { CampaignOverlay.Disable(); } catch { }
            try { if (IsModuleActive(ModuleId.PortShips) && PortShips.Ready) PortShips.SetEnabled(false); } catch { }
            WotsAirOps.SteamAirHooks.Uninstall();
            IsCarrierEditorActive = false;
            if (enableManualAimLead != null) enableManualAimLead.SettingChanged -= AimSettingChanged;
            try { ManualAimLead.SetEnabled(false); } catch { }
            try { ManualDispersion.Cleanup(); } catch { }
            foreach (Harmony harmony in installedModules.Values)
            {
                try { harmony.UnpatchSelf(); }
                catch { }
            }
            installedModules.Clear();
            if (panel != null) { panel.Close(); panel.Destroy(); }
            TrainerInput.Visible = false;
            TrainerInput.TextFocused = false;
            if (instance == this) instance = null;
        }

        private string BuildSummary()
        {
            string hash = capabilities.AssemblyHash;
            if (hash.Length > 12) hash = hash.Substring(0, 12);
            return capabilities.IsVerifiedBuild ? "Steam (" + hash + ")" : hash;
        }

        private void DrawWindow(int id)
        {
            GUILayout.BeginVertical();
            if (capabilities != null && !capabilities.IsVerifiedBuild)
            {
                int activeHighRisk = CountActiveHighRiskModules();
                GUILayout.Label(TrainerLocale.F("status.unverified_banner", BuildSummary(), activeHighRisk,
                    TrainerLocale.T(IsModuleActive(ModuleId.SaveAndBattleBridge) ? "common.enabled" : "common.disabled")), panel.Muted);
                GUILayout.Space(4);
            }
            if (activeTabKeys == combatTabKeys || activeTabKeys == basicCombatTabKeys)
            {
                DrawCombat();
            }
            else if (activeTabKeys == campaignTabKeys)
            {
                if (displayedCampaign != FleetTools.Campaign)
                {
                    displayedCampaign = FleetTools.Campaign;
                    carrierSlot = -1;
                    aircraftChoices = null;
                    baseChoices = null;
                    baseDraft = null;
                    editedAirfield = null;
                    panel.Close();
                }
                DrawTabs(ref tab);
                if (tab == 0) DrawCampaignTools();
                else if (tab == 1) DrawAirWing();
                else DrawSettings();
            }
            else
            {
                DrawTabs(ref menuTab);
                if (menuTab == 1) DrawSettings();
                else
                {
                    GUILayout.Label(TrainerLocale.T("status.idle_hint"));
                    if (capabilities != null)
                        GUILayout.Label(TrainerLocale.F("status.build_info", BuildSummary(),
                            TrainerLocale.T(IsModuleActive(ModuleId.InputIsolation) ? "common.enabled" : "common.not_enabled")), panel.Muted);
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
            if (capabilities != null && capabilities.IsSupported(ModuleId.BasicCombatTools))
            {
                LegacyTools.FastSolutions = GUILayout.Toggle(LegacyTools.FastSolutions, TrainerLocale.T("combat.fast_solutions"));
                LegacyTools.AutoRepair = GUILayout.Toggle(LegacyTools.AutoRepair, TrainerLocale.T("combat.auto_repair"));
                if (GUILayout.Button(TrainerLocale.T("combat.replenish_ammo"))) Run(ExecuteReplenishAmmo);
                if (IsModuleActive(ModuleId.CampaignLifecycle))
                {
                    List<Unit> targets = LegacyTools.ResolvePlayerTargets();
                    DrawBoostButton(targets, BoostKind.Weapon, TrainerLocale.T("combat.boost_weapon"), UnitBoosts.ApplyWeapon);
                    mainGunReloadPanel.Draw(targets, panel);
                    DrawBoostButton(targets, BoostKind.Mobility, TrainerLocale.T("combat.boost_mobility"), UnitBoosts.ApplyMobility);
                    DrawBoostButton(targets, BoostKind.Sensor, TrainerLocale.T("combat.boost_sensor"), UnitBoosts.ApplySensors);
                }
                else GUILayout.Label(TrainerLocale.T("combat.boost_disabled"), panel.Muted);
                if (GUILayout.Button(TrainerLocale.T("combat.sink_enemy"))) Run(ExecuteSinkEnemy);
            }
            else
            {
                GUILayout.Label(TrainerLocale.T("combat.tools_incompatible"), panel.Muted);
            }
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
            bool wasEnabled = GUI.enabled;
            bool clicked;
            if (kind == BoostKind.Weapon && MainGunReload.Active) GUI.enabled = false;
            try { clicked = GUILayout.Button(label + " " + title); }
            finally { GUI.enabled = wasEnabled; }
            if (!clicked) return;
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
            if (capabilities != null && capabilities.IsSupported(ModuleId.BasicCampaignTools))
            {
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
                if (GUILayout.Button(TrainerLocale.T("campaign.reinforce_base"))) Run(LegacyTools.ReinforceSelectedBase);
                if (GUILayout.Button(TrainerLocale.T("campaign.capture_base"))) Run(LegacyTools.CaptureSelectedBase);
            }
            else
            {
                GUILayout.Label(TrainerLocale.T("campaign.tools_incompatible"), panel.Muted);
            }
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
            if (capabilities != null && capabilities.IsSupported(ModuleId.BasicCampaignTools))
            {
                if (GUILayout.Button(TrainerLocale.T("campaign.toggle_base_ranges"))) Run(LegacyTools.ToggleBaseRangeOverlay);
            }
            if (DirectCargo.Ready) DirectCargo.DrawToggle(panel);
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
                    UnitBoosts.SonarFloorKm, UnitBoosts.VisualFloorKm, UnitBoosts.EsmFloor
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

        private string SaveBoostInputs()
        {
            var values = new float[boostEntries.Length];
            var previous = new float[boostEntries.Length];
            for (int i = 0; i < boostEntries.Length; i++)
            {
                ConfigEntry<float> entry = boostEntries[i];
                if (!Single.TryParse(boostInputs[i], NumberStyles.Float, CultureInfo.InvariantCulture, out values[i]) ||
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
            if (LegacyTools.Combat != null) UnitBoosts.ReapplyActiveUnits();
            return TrainerLocale.T("settings.boost_saved");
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
                Run(SaveBoostInputs);
            }
            if (GUILayout.Button(TrainerLocale.T("settings.boost_reset"))) Run(delegate
            {
                GUI.FocusControl(null);
                UnitBoosts.ResetDefaults(Config);
                ReadBoostInputs();
                return TrainerLocale.T("settings.boost_reset_done");
            });
            GUILayout.EndHorizontal();
        }

        private void ReadDispersionInputs()
        {
            dispersionSpreadInput = ManualDispersion.ReadSpreadPercent(dispersionProfile).ToString("R", CultureInfo.InvariantCulture);
            dispersionSigmaInput = ManualDispersion.ReadSigma(dispersionProfile).ToString("R", CultureInfo.InvariantCulture);
        }

        private static float ParseDispersionValue(string input, float min, float max, string errorKey)
        {
            float value;
            if (!Single.TryParse((input ?? String.Empty).Trim().Replace(',', '.'), NumberStyles.Float,
                    CultureInfo.InvariantCulture, out value) || !(value >= min && value <= max))
                throw new InvalidOperationException(TrainerLocale.T(errorKey));
            return value;
        }

        // Measure the full wrapped content before GUILayout lays out adjacent controls.
        // Reserve room for a possible vertical scrollbar and the panel padding even when
        // the current screen requires scrolling. No changes to settings here.
        private void MeasureDispersionLayout(float contentWidth)
        {
            if (dispersionHintStyle == null)
            {
                dispersionHintStyle = new GUIStyle(panel.Muted)
                {
                    alignment = TextAnchor.UpperLeft, wordWrap = true,
                    fixedHeight = 0, clipping = TextClipping.Clip
                };
                dispersionSettingLabelStyle = new GUIStyle(panel.Skin.label)
                {
                    wordWrap = true, fixedHeight = 0, clipping = TextClipping.Clip
                };
                dispersionChoiceStyle = new GUIStyle(panel.Skin.button)
                {
                    wordWrap = true, fixedHeight = 0, clipping = TextClipping.Clip
                };
            }
            if (Mathf.Approximately(contentWidth, dispersionLayoutWidth)) return;
            dispersionLayoutWidth = contentWidth;
            float preferredCellWidth = 112f;
            foreach (GUIContent label in dispersionChoiceContent)
                preferredCellWidth = Mathf.Max(preferredCellWidth, Mathf.Min(220f, Mathf.Ceil(dispersionChoiceStyle.CalcSize(label).x) + 12f));
            dispersionColumns = Mathf.Clamp(Mathf.FloorToInt(contentWidth / preferredCellWidth), 1, 3);
            int rows = (dispersionChoiceContent.Length + dispersionColumns - 1) / dispersionColumns;
            float columnWidth = Mathf.Max(1f, (contentWidth - 8f * dispersionColumns) / dispersionColumns);
            float rowHeight = panel.Row;
            foreach (GUIContent label in dispersionChoiceContent)
                rowHeight = Mathf.Max(rowHeight, Mathf.Ceil(dispersionChoiceStyle.CalcHeight(label, columnWidth)) + 4f);
            dispersionGridHeight = rows * (rowHeight + 6f);
            float preferredLabelWidth = Mathf.Max(dispersionSettingLabelStyle.CalcSize(dispersionSpreadLabel).x,
                dispersionSettingLabelStyle.CalcSize(dispersionSigmaLabel).x) + 8f;
            dispersionSettingLabelWidth = Mathf.Max(1f, Mathf.Min(contentWidth * .40f,
                Mathf.Max(TrainerLocale.IsCompactCjk ? 112f : 156f, Mathf.Ceil(preferredLabelWidth))));
            dispersionSpreadLabelHeight = Mathf.Max(panel.Row, Mathf.Ceil(dispersionSettingLabelStyle.CalcHeight(
                dispersionSpreadLabel, dispersionSettingLabelWidth)) + 4f);
            dispersionSigmaLabelHeight = Mathf.Max(panel.Row, Mathf.Ceil(dispersionSettingLabelStyle.CalcHeight(
                dispersionSigmaLabel, dispersionSettingLabelWidth)) + 4f);
            dispersionHintHeight = Mathf.Max(panel.Row, Mathf.Ceil(dispersionHintStyle.CalcHeight(
                dispersionHintContent, Mathf.Max(1f, contentWidth - dispersionHintStyle.margin.horizontal))) + 6f);
        }


        private void DrawManualDispersion()
        {
            if (dispersionLabels == null || dispersionLabelLanguage != TrainerLocale.CurrentCode)
            {
                dispersionLabelLanguage = TrainerLocale.CurrentCode;
                dispersionLabels = Array.ConvertAll(ManualDispersion.ProfileKeys,
                    key => TrainerLocale.T("dispersion.game.profile." + key + ".short"));
                dispersionChoiceContent = Array.ConvertAll(dispersionLabels, value => new GUIContent(value));
                dispersionHintContent = new GUIContent(TrainerLocale.T("dispersion.game.hint.rc4"));
                dispersionSpreadLabel = new GUIContent(TrainerLocale.T("dispersion.game.spread"));
                dispersionSigmaLabel = new GUIContent(TrainerLocale.T("dispersion.game.sigma"));
                dispersionLayoutWidth = -1f;
            }
            float scrollBarWidth = Mathf.Max(20f, panel.Skin.verticalScrollbar.fixedWidth + 6f);
            float contentWidth = Mathf.Max(1f, window.width - panel.Window.padding.horizontal - scrollBarWidth - 12f);
            MeasureDispersionLayout(contentWidth);
            // An explicit preferred height lets the enclosing window grow beyond its
            // previous page height. Only clamp to available display height when needed.
            float controlMargin = Mathf.Max(panel.Skin.button.margin.vertical, panel.Skin.textField.margin.vertical);
            controlMargin = Mathf.Max(controlMargin, panel.Skin.toggle.margin.vertical);
            controlMargin = Mathf.Max(controlMargin, dispersionHintStyle.margin.vertical);
            float preferredPageHeight = dispersionGridHeight + dispersionHintHeight + 2 * panel.Row +
                dispersionSpreadLabelHeight + dispersionSigmaLabelHeight +
                10f + 7 * Mathf.Max(4f, controlMargin) + 14f;
            float statusHeight = message.Length == 0 ? 0f : 2 * panel.Row + 8f;
            float pageHeight = Mathf.Max(80f, Screen.height - panel.Window.padding.vertical -
                (panel.Row + 4f) - 6f - statusHeight - 24f);
            dispersionScroll = GUILayout.BeginScrollView(dispersionScroll, false, false,
                GUILayout.Height(Mathf.Min(Mathf.Ceil(preferredPageHeight), pageHeight)));
            ManualDispersion.Enabled = GUILayout.Toggle(ManualDispersion.Enabled, TrainerLocale.T("dispersion.game.enable"), GUILayout.Width(contentWidth));
            int next = GUILayout.SelectionGrid(dispersionProfile, dispersionChoiceContent, dispersionColumns,
                dispersionChoiceStyle, GUILayout.Width(contentWidth), GUILayout.Height(dispersionGridHeight));
            if (next >= 0 && next < dispersionLabels.Length && next != dispersionProfile)
            {
                dispersionProfile = next;
                GUI.FocusControl(null);
                ReadDispersionInputs();
            }
            if (dispersionSpreadInput == null || dispersionSigmaInput == null) ReadDispersionInputs();

            float labelWidth = dispersionSettingLabelWidth;
            float rangeWidth = Mathf.Min(96f, contentWidth * .25f);
            float inputWidth = Mathf.Max(20f, contentWidth - labelWidth - rangeWidth - 18f);
            float actionWidth = Mathf.Max(20f, (contentWidth - 10f) / 2f);
            GUILayout.Space(6);
            GUILayout.BeginHorizontal();
            GUILayout.Label(dispersionSpreadLabel, dispersionSettingLabelStyle, GUILayout.Width(labelWidth), GUILayout.Height(dispersionSpreadLabelHeight));
            GUI.SetNextControlName("TrainerTextDispersionSpread");
            dispersionSpreadInput = GUILayout.TextField(dispersionSpreadInput, 12, GUILayout.Width(inputWidth));
            GUILayout.Label("10–300 %", panel.Muted, GUILayout.Width(rangeWidth), GUILayout.MinHeight(panel.Row));
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            GUILayout.Label(dispersionSigmaLabel, dispersionSettingLabelStyle, GUILayout.Width(labelWidth), GUILayout.Height(dispersionSigmaLabelHeight));
            GUI.SetNextControlName("TrainerTextDispersionSigma");
            dispersionSigmaInput = GUILayout.TextField(dispersionSigmaInput, 12, GUILayout.Width(inputWidth));
            GUILayout.Label("0.1–4", panel.Muted, GUILayout.Width(rangeWidth), GUILayout.MinHeight(panel.Row));
            GUILayout.EndHorizontal();

            GUILayout.Label(dispersionHintContent, dispersionHintStyle, GUILayout.Width(contentWidth), GUILayout.Height(dispersionHintHeight));
            GUILayout.Space(4);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(TrainerLocale.T("dispersion.game.apply"), panel.Primary, GUILayout.Width(actionWidth)))
            {
                GUI.FocusControl(null);
                Run(delegate
                {
                    float spread = ParseDispersionValue(dispersionSpreadInput, 10, 300, "dispersion.game.invalid_spread");
                    float sigma = ParseDispersionValue(dispersionSigmaInput, 0.1f, 4, "dispersion.game.invalid_sigma");
                    ManualDispersion.ApplyProfile(dispersionProfile, spread, sigma);
                    ReadDispersionInputs();
                    return TrainerLocale.F("dispersion.game.saved", dispersionLabels[dispersionProfile]);
                });
            }
            if (GUILayout.Button(TrainerLocale.T("dispersion.game.reset"), GUILayout.Width(actionWidth)))
            {
                GUI.FocusControl(null);
                Run(delegate
                {
                    ManualDispersion.ResetProfile(dispersionProfile);
                    ReadDispersionInputs();
                    return TrainerLocale.F("dispersion.game.restored", dispersionLabels[dispersionProfile]);
                });
            }
            GUILayout.EndHorizontal();
            GUILayout.EndScrollView();
        }


        private void DrawAirWing()
        {
            MapLocation ml = LegacyTools.SelectedLocation();
            MobileMapObject fleet = FleetTools.SelectedFleet();
            if (editedAirfield != ml || (editedFleet != null && editedFleet != fleet)) panel.Close();
            if (ml != editedAirfield) { editedAirfield = ml; baseDraft = null; }
            if (fleet != editedFleet) { editedFleet = fleet; carrierSlot = -1; }
            if (fleet != null) { DrawCarrier(); return; }
            if (ml == null || ml.currentFaction != 0) { GUILayout.Label(TrainerLocale.T("carrier.select_fleet")); return; }
            if (ml.airfieldLevel <= 0) { panel.Close(); GUILayout.Label(TrainerLocale.T("base_air.no_airfield")); return; }
            DrawAirfield();
        }

        private void DrawAirfield()
        {
            if (!IsModuleActive(ModuleId.BaseAircraft)) { GUILayout.Label(TrainerLocale.T("base_air.unavailable")); return; }
            MapLocation ml = LegacyTools.SelectedLocation();
            var manager = CampaignManager.instance;
            if (!BaseAircraft.Eligible(ml) || manager == null || manager.campaignData == null)
            {
                panel.Close();
                editedAirfield = null;
                baseDraft = null;
                GUILayout.Label(TrainerLocale.T("base_air.msg.invalid"));
                return;
            }
            if (editedAirfield != ml || baseDraft == null || baseRevision != BaseAircraft.Revision)
            {
                panel.Close();
                editedAirfield = ml;
                baseRevision = BaseAircraft.Revision;
                var current = manager.GetAirTypesAtLocation(ml);
                baseDraft = current != null ? new List<string>(current) : new List<string>();
                baseAirScroll = Vector2.zero;
                baseChoices = AircraftRegistry.Choices();
            }
            GUILayout.Label(TrainerLocale.T("base_air.target_label") + " " + ml.locationName);
            GUILayout.Label(TrainerLocale.T("base_air.hint"), panel.Muted);
            if (baseDraft.Count == 0) { GUILayout.Label(TrainerLocale.T("base_air.msg.invalid")); return; }
            var capacities = manager.GetAirNumbersAtLocation(ml);
            baseAirScroll = GUILayout.BeginScrollView(baseAirScroll, GUILayout.Height(Mathf.Min(baseDraft.Count, 6) * (panel.Row + 5) + 3));
            for (int i = 0; i < baseDraft.Count; i++)
            {
                int row = i;
                var draft = baseDraft;
                GUILayout.BeginHorizontal();
                GUILayout.Label((i + 1).ToString(CultureInfo.InvariantCulture), panel.Muted, GUILayout.Width(26));
                panel.Select(TrainerCatalog.AircraftTitle(FleetTools.DisplayName(draft[i])), TrainerLocale.F("carrier.picker_slot_title", i + 1),
                    baseChoices, draft[i], delegate(string plane)
                    {
                        if (ml == LegacyTools.SelectedLocation() && BaseAircraft.Eligible(ml) && draft == baseDraft &&
                            baseRevision == BaseAircraft.Revision) draft[row] = plane;
                    }, "PlaneSearchInput");
                long index = ((long)ml.airfieldLevel - 1) * baseDraft.Count + i;
                int cap = capacities != null && index >= 0 && index < capacities.Count ? capacities[(int)index] : 0;
                GUILayout.Label(cap + " " + TrainerLocale.T("carrier.unit_aircraft"), cap == 0 ? panel.Muted : GUI.skin.label,
                    GUILayout.Width(TrainerLocale.IsCompactCjk ? 60 : 94));
                GUILayout.EndHorizontal();
            }
            GUILayout.EndScrollView();
            GUILayout.BeginHorizontal();
            GUILayout.FlexibleSpace();
            if (GUILayout.Button(TrainerLocale.T("airwing.restore"))) Run(delegate
            {
                BaseAircraft.Apply(ml, null);
                return TrainerLocale.F("base_air.msg.restored", ml.locationName);
            });
            if (GUILayout.Button(TrainerLocale.T("base_air.save_btn"), panel.Primary, GUILayout.MinWidth(235), GUILayout.ExpandWidth(false))) Run(delegate
            {
                BaseAircraft.Apply(ml, baseDraft);
                return TrainerLocale.F("base_air.msg.updated", ml.locationName);
            });
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
        }

        private void DrawCarrier()
        {
            if (!IsModuleActive(ModuleId.CarrierEditor) || !CarrierTools.Ready) { GUILayout.Label(TrainerLocale.T("carrier.patch_missing")); return; }
            MobileMapObject fleet = FleetTools.SelectedFleet();
            if (fleet == null) { GUILayout.Label(TrainerLocale.T("carrier.select_fleet")); return; }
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
