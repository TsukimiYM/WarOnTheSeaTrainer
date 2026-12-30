using System;
using System.Collections.Generic;
using UnityEngine;

namespace WotsAirOps
{
    // Flight Deck & Flight Line IMGUI window.
    // All gameplay mutations flow exclusively through CampaignAirViewModel / act().
    public sealed class CampaignAirOpsWindow
    {
        enum DropdownKind { None, Platform, Aircraft, Destination, Count, Loadout, RowDivert, GameSpeed, Language }

        readonly CampaignAirViewModel vm;
        readonly Action<CampaignAirCommand> act;
        readonly Action close;
        readonly Action clock;
        readonly AirOpsTheme theme = new AirOpsTheme();

        DropdownKind openDropdown = DropdownKind.None;
        Rect dropdownAnchor;
        string dropdownTaskId = "";
        string lastSelectedPlatform = "";
        Vector2 opsScroll, lineScroll, dropdownScroll;

        bool dragging;
        Vector2 dragPointerStart;
        Vector2 dragOffsetStart;
        Vector2 windowOffset;
        float uiScale = 1f;

        // Snapshots are confined to a single IMGUI event. The click action still
        // queries the live ledger; no cached preview authorizes a mutation.
        readonly List<AirPlatformRoster> platforms = new List<AirPlatformRoster>();
        readonly List<CampaignAirTask> allTasks = new List<CampaignAirTask>();
        readonly List<CampaignAirTask> localTasks = new List<CampaignAirTask>();
        readonly List<FlightLineRow> lineRows = new List<FlightLineRow>();
        readonly List<AirPlatformRoster> menuPlatforms = new List<AirPlatformRoster>();
        readonly List<AirInventoryEntry> menuAircraft = new List<AirInventoryEntry>();
        readonly Dictionary<string,AirOpsAvailability> availability = new Dictionary<string,AirOpsAvailability>(StringComparer.Ordinal);
        bool platformsValid;
        DropdownKind menuKind;
        int menuFilter,menuCount;
        string menuSelection,menuType;
        static readonly string[] FilterKeys = { "all", "ship", "field" };

        void InvalidateSnapshot()
        {
            platformsValid=false;
            menuKind=DropdownKind.None;
            availability.Clear();
        }

        List<AirPlatformRoster> PlatformSnapshot()
        {
            if(!platformsValid){ vm.ledger.CopyPlatformsTo(platforms); platformsValid=true; }
            return platforms;
        }

        AirOpsAvailability Availability(string id)
        {
            AirOpsAvailability value;
            if(!availability.TryGetValue(id,out value)) availability[id]=value=vm.queue.Availability(id);
            return value;
        }

        void InvokeAction(CampaignAirCommand command)
        {
            act(command);
            InvalidateSnapshot();
        }

        public CampaignAirOpsWindow(CampaignAirViewModel m, Action<CampaignAirCommand> a, Action hide, Action time)
        {
            vm = m;
            act = a;
            close = hide;
            clock = time;
        }

        static string T(string k) { return AirOpsStrings.T(k); }

        static float Round(float v) { return (float)Math.Round(v); }
        float S(float logical) { return (float)Math.Round(logical * uiScale); }

        string PlatformName(string id)
        {
            AirPlatformRoster r;
            return vm.ledger.TryGetPlatform(id, out r) ? r.displayName : (id ?? "");
        }

        string AircraftDisplay(string prefab)
        {
            string name = vm.queue.AircraftName(prefab);
            return string.IsNullOrEmpty(name) ? (prefab ?? "") : name;
        }

        string CategoryTag(string prefab)
        {
            AircraftCategory category = vm.queue.Category(prefab);
            return category == AircraftCategory.Unspecified ? "" : "[" + T(category.ToString()) + "]";
        }

        string WithCategory(string name, string prefab)
        {
            string tag = CategoryTag(prefab);
            return tag.Length == 0 ? name : name + " " + tag;
        }

        static string AircraftUnit()
        {
            return (AirOpsStrings.English ? " " : "") + T("aircraft_unit");
        }

        static bool AllowedFilter(AirPlatformRoster r, int f)
        {
            return f == 0 || (f == 1 && r.Kind != AirPlatformKind.Airfield) || (f == 2 && r.Kind == AirPlatformKind.Airfield);
        }

        static string FormatDuration(float seconds)
        {
            if (seconds < 0f || float.IsNaN(seconds) || float.IsInfinity(seconds)) return "00:00";
            int total = (int)Math.Ceiling(seconds);
            int hours = total / 3600;
            int mins = (total % 3600) / 60;
            int secs = total % 60;
            if (hours > 0) return string.Format("{0:D2}:{1:D2}:{2:D2}", hours, mins, secs);
            return string.Format("{0:D2}:{1:D2}", mins, secs);
        }

        void CloseDropdown()
        {
            openDropdown = DropdownKind.None;
            dropdownTaskId = "";
            dropdownScroll = Vector2.zero;
        }

        void ToggleDropdown(DropdownKind kind, Rect anchor, string taskId = "")
        {
            if (openDropdown == kind && dropdownTaskId == (taskId ?? ""))
            {
                CloseDropdown();
                return;
            }
            openDropdown = kind;
            dropdownAnchor = anchor;
            dropdownTaskId = taskId ?? "";
            dropdownScroll = Vector2.zero;
        }

        public void Draw(Font font)
        {
            InvalidateSnapshot();
            float rawScale = Mathf.Clamp(Mathf.Min(Screen.width / 960f, Screen.height / 740f), 0.75f, 2.4f);
            uiScale = (float)Math.Round(rawScale * 20f) / 20f;
            theme.Ensure(font, uiScale);

            Matrix4x4 prevMatrix = GUI.matrix;
            int prevDepth = GUI.depth;
            bool prevEnabled = GUI.enabled;
            Color prevColor = GUI.color;
            Color prevContent = GUI.contentColor;

            GUI.depth = -1500;
            GUI.color = Color.white;
            GUI.contentColor = Color.white;
            // Render at native 1:1 physical pixels (with scaled dynamic font sizes) so glyphs stay sharp.
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(1f, 1f, 1f));

            float viewW = Screen.width;
            float viewH = Screen.height;
            float winW = Math.Min(S(940f), Round(viewW - S(20f)));
            float winH = Math.Min(S(600f), Round(viewH - S(20f)));

            float baseX = Round((viewW - winW) * 0.5f);
            float baseY = Round((viewH - winH) * 0.5f);
            float maxOffX = Math.Max(0f, baseX - S(8f));
            float maxOffY = Math.Max(0f, baseY - S(8f));
            windowOffset.x = Mathf.Clamp(windowOffset.x, -maxOffX, maxOffX);
            windowOffset.y = Mathf.Clamp(windowOffset.y, -maxOffY, maxOffY);

            Rect winRect = new Rect(Round(baseX + windowOffset.x), Round(baseY + windowOffset.y), winW, winH);
            bool closing = false;

            try
            {
                GUI.DrawTexture(new Rect(0f, 0f, viewW, viewH), theme.BackdropDim);
                float sh = S(4f);
                GUI.DrawTexture(new Rect(winRect.x + sh, winRect.y + sh, winRect.width, winRect.height), theme.Shadow);

                TitleLayout title = LayoutTitle(winW);
                HandleTitleDrag(winRect, title);

                GUI.BeginGroup(winRect);
                try
                {
                    if (lastSelectedPlatform != vm.selected)
                    {
                        lastSelectedPlatform = vm.selected;
                        CloseDropdown();
                    }

                    Rect localBounds = new Rect(0f, 0f, winW, winH);
                    theme.DrawBorderedRect(localBounds, theme.WindowBg, theme.BorderBright);

                    Event ev = Event.current;
                    if (ev != null && ev.type == EventType.KeyDown && ev.keyCode == KeyCode.Escape)
                    {
                        if (openDropdown != DropdownKind.None) CloseDropdown();
                        else closing = true;
                        ev.Use();
                    }
                    bool blockBackground = false;
                    Rect popRect = new Rect();
                    if (openDropdown != DropdownKind.None && ev != null)
                    {
                        popRect = ComputeDropdownRect(winW, winH);
                        bool isMouse = ev.type == EventType.MouseDown || ev.type == EventType.MouseUp ||
                                       ev.type == EventType.MouseDrag || ev.type == EventType.ScrollWheel;
                        if (isMouse && popRect.Contains(ev.mousePosition))
                        {
                            // Keep identical IMGUI control IDs while blocking background interactions on mouse events.
                            blockBackground = true;
                        }
                        else if (ev.type == EventType.MouseDown && !dropdownAnchor.Contains(ev.mousePosition))
                        {
                            CloseDropdown();
                            ev.Use();
                        }
                    }

                    bool savedEnabled = GUI.enabled;
                    if (blockBackground) GUI.enabled = false;
                    closing |= DrawTitleBar(winW, title);
                    if (vm.activeTab == 0) DrawFlightDeckTab(winW, winH);
                    else DrawFlightLineTab(winW, winH);
                    DrawStatusBar(winW, winH);
                    GUI.enabled = savedEnabled;

                    if (openDropdown != DropdownKind.None)
                    {
                        DrawDropdownOverlay(winW, winH);
                        if (blockBackground && ev != null && (ev.type == EventType.MouseDown || ev.type == EventType.ScrollWheel))
                        {
                            ev.Use();
                        }
                    }
                }
                finally
                {
                    GUI.EndGroup();
                }

                if (closing)
                {
                    dragging = false;
                    CloseDropdown();
                    close();
                }
            }
            finally
            {
                GUI.enabled = prevEnabled;
                GUI.matrix = prevMatrix;
                GUI.depth = prevDepth;
                GUI.color = prevColor;
                GUI.contentColor = prevContent;
            }
        }

        struct TitleLayout
        {
            public Rect title, platform, deck, line, language, pause, speed, close;

            public bool ContainsControl(Vector2 p)
            {
                return platform.Contains(p) || deck.Contains(p) || line.Contains(p) ||
                    language.Contains(p) || pause.Contains(p) || speed.Contains(p) || close.Contains(p);
            }
        }

        TitleLayout LayoutTitle(float winW)
        {
            float gap = S(6f), y = S(5f), h = S(26f);
            var bar = new TitleLayout();
            bar.close = new Rect(winW - S(8f) - S(28f), y, S(28f), h);
            bar.speed = new Rect(bar.close.x - gap - S(96f), y, S(96f), h);
            bar.pause = new Rect(bar.speed.x - gap - S(104f), y, S(104f), h);
            bar.language = new Rect(bar.pause.x - gap - S(92f), y, S(92f), h);

            bar.title = new Rect(S(12f), y, S(114f), h);
            float tabW = S(102f), tabGap = S(2f);
            float available = bar.language.x - bar.title.xMax - 2f * (gap + tabW) - tabGap;
            bar.platform = new Rect(bar.title.xMax, y, Mathf.Clamp(available, 0f, S(224f)), h);
            bar.deck = new Rect(bar.platform.xMax + gap, y, tabW, S(36f) - y);
            bar.line = new Rect(bar.deck.xMax + tabGap, y, tabW, bar.deck.height);
            return bar;
        }

        void HandleTitleDrag(Rect winRect, TitleLayout title)
        {
            Event ev = Event.current;
            if (ev == null) return;
            Vector2 local = ev.mousePosition - new Vector2(winRect.x, winRect.y);
            if (ev.type == EventType.MouseDown && ev.button == 0 && openDropdown == DropdownKind.None &&
                new Rect(0f, 0f, winRect.width, S(36f)).Contains(local) && !title.ContainsControl(local))
            {
                dragging = true;
                dragPointerStart = ev.mousePosition;
                dragOffsetStart = windowOffset;
                ev.Use();
            }
            else if (dragging && ev.type == EventType.MouseDrag)
            {
                Vector2 next = dragOffsetStart + (ev.mousePosition - dragPointerStart);
                windowOffset = new Vector2(Round(next.x), Round(next.y));
                ev.Use();
            }
            else if (dragging && (ev.type == EventType.MouseUp || ev.rawType == EventType.MouseUp))
            {
                dragging = false;
            }
        }

        bool DrawTitleBar(float winW, TitleLayout bar)
        {
            float titleH = S(36f);
            GUI.DrawTexture(new Rect(1f, 1f, winW - 2f, titleH - 1f), theme.TitleBarBg);
            GUI.DrawTexture(new Rect(1f, titleH, winW - 2f, 1f), theme.BorderNormal);

            GUI.Label(bar.title, T("title"), theme.TitleText);

            AirPlatformRoster cur;
            bool hasCur = vm.ledger.TryGetPlatform(vm.selected, out cur);
            string platLabel = hasCur
                ? ("[" + AirOpsStrings.KindTag(cur.Kind) + "] " + cur.displayName + " (" + cur.TotalCommittedCount() + "/" + cur.maxCapacity + ")")
                : T("switch_platform");
            if (theme.DrawComboButton(bar.platform, platLabel, openDropdown == DropdownKind.Platform, true))
                ToggleDropdown(DropdownKind.Platform, bar.platform);

            if (theme.DrawTab(bar.deck, T("flight_deck"), vm.activeTab == 0)) { vm.activeTab = 0; CloseDropdown(); }
            if (theme.DrawTab(bar.line, T("flight_line"), vm.activeTab == 1)) { vm.activeTab = 1; CloseDropdown(); }

            bool closing = theme.DrawButton(bar.close, "×", theme.CloseButtonStyle);
            var cd = CampaignManager.instance == null ? null : CampaignManager.instance.campaignData;
            int index = SpeedIndex(cd);
            string speedText = T("speed");
            if (index >= 0 && index < cd.timeCompression.Count)
            {
                string value = cd.timeCompression[index].ToString("0.##") + "×";
                speedText += " " + value;
                if (theme.ComboLabel.CalcSize(new GUIContent(speedText)).x > bar.speed.width) speedText = value;
            }
            if (theme.DrawComboButton(bar.speed, speedText, openDropdown == DropdownKind.GameSpeed, cd != null && cd.timeCompression != null))
                ToggleDropdown(DropdownKind.GameSpeed, bar.speed);
            if (theme.DrawButton(bar.pause, T("pause"), theme.ButtonCompact)) clock();
            if (theme.DrawComboButton(bar.language, AirOpsStrings.English ? "English" : "简体中文", openDropdown == DropdownKind.Language, true))
                ToggleDropdown(DropdownKind.Language, bar.language);
            return closing;
        }

        static int SpeedIndex(CampaignData data){
            var ui=CampaignInterface.instance;
            return data==null||data.timeCompression==null||ui==null||ui.map==null?-1:data.timeCompression.IndexOf(ui.map.timeSpeed);
        }
        static void SelectSpeed(int index){
            var ui=CampaignInterface.instance;var cm=CampaignManager.instance;
            if(ui==null||cm==null||cm.campaignData==null)return;
            var cd=cm.campaignData;if(cd.timeCompression==null||index<0||index>=cd.timeCompression.Count)return;
            for(int step=0;step<cd.timeCompression.Count;step++){
                int old=SpeedIndex(cd);if(old<0||old==index)break;
                ui.SetTimeCompression(index>old?1:-1);if(SpeedIndex(cd)==old)break; // forced pause/edge
            }
        }
        void DrawFlightDeckTab(float winW, float winH)
        {
            float pad = S(14f);
            float innerW = winW - pad * 2f;

            AirPlatformRoster p;
            if (!vm.ledger.TryGetPlatform(vm.selected, out p))
            {
                GUI.Label(new Rect(pad, S(52f), innerW, S(28f)), T("unavailable"), theme.BodyText);
                return;
            }

            // ---- ZONE 1: Top Capacity, Deck Utilisation & Recover All ----
            float lblW = S(114f);
            float lblGap = S(8f);
            float barX = pad + lblW + lblGap;
            float recW = S(114f);
            float recGap = S(10f);
            float fullBarW = innerW - lblW - lblGap;
            float splitBarW = fullBarW - recW - recGap;

            int committed = p.TotalCommittedCount();
            int readyTotal = p.TotalReadyCount();
            int inFlightTotal = p.TotalInFlightCount();
            int busyTotal = Math.Max(0, committed - readyTotal - inFlightTotal);
            float capRatio = p.maxCapacity > 0 ? (float)committed / p.maxCapacity : 0f;

            // Row 0: Aircraft Capacity bar
            float r0Y = S(46f);
            float r0H = S(24f);
            GUI.Label(new Rect(pad, r0Y, lblW, r0H), T("aircraft_capacity"), theme.FieldLabel);
            string capRight = T("ready") + " " + readyTotal + " · " + T("flight") + " " + inFlightTotal + " · " + T("busy") + " " + busyTotal;
            theme.DrawProgressBar(new Rect(barX, r0Y, fullBarW, r0H), capRatio, theme.BarRedFill, committed + " / " + p.maxCapacity, capRight);

            // Row 1: Deck Utilisation / Lockout status
            float r1Y = r0Y + r0H + S(6f);
            float r1H = S(22f);
            AirOpsAvailability avail = Availability(p.platformId);
            var operations = vm.queue.QueryOperations(p.platformId);
            GUI.Label(new Rect(pad, r1Y, lblW, r1H), T("deck_utilisation"), theme.FieldLabel);
            Rect deckBarRect = new Rect(barX, r1Y, splitBarW, r1H);
            string deckText = operations.deckJobs + " / " + operations.DeckLanes + " " + T("group_lanes") +
                " · " + T("takeoff_short") + " " + operations.takeoffAircraft + AircraftUnit() +
                " · " + T("landing_short") + " " + operations.landingAircraft + AircraftUnit();
            float deckFill = operations.deckJobs>0?1f:0f;
            var deckColor = theme.BarAmberFill;
            if (!avail.CanLaunch || !avail.CanRecover)
            {
                AirOpsBlockReason mask = avail.launchBlocks | avail.recoveryBlocks;
                deckText += " · "+T("deck_locked")+": "+AirOpsStrings.Reason(mask.ToString());
                deckColor = theme.BarDangerFill;
            }
            else if (p.deckCooldownSeconds > 0f)
            {
                deckText += " · "+T("deck_cooldown")+" "+FormatDuration(p.deckCooldownSeconds);
            }
            theme.DrawProgressBar(deckBarRect, deckFill, deckColor, deckText);

            // Separate ground slots, shared by every preparing/supplying aircraft.
            float r2Y = r1Y + r1H + S(6f);
            float r2H = S(22f);
            GUI.Label(new Rect(pad, r2Y, lblW, r2H), T("ground_utilisation"), theme.FieldLabel);
            float groundFill = operations.groundCapacity.HasValue&&operations.groundCapacity.Value>0?
                (float)operations.GroundAircraft/operations.groundCapacity.Value:(operations.GroundAircraft>0?1f:0f);
            string groundLimit = operations.groundCapacity.HasValue ? operations.groundCapacity.Value.ToString() : T("unlimited");
            string groundText = operations.GroundAircraft + " / " + groundLimit + AircraftUnit() +
                " · " + T("stage") + " " + operations.preparingAircraft + " · " + T("supply_short") + " " + operations.supplyingAircraft;
            theme.DrawProgressBar(new Rect(barX, r2Y, splitBarW, r2H), groundFill, theme.BarBlueFill, groundText);

            // Right tall Recover All button spanning the two utilisation rows
            Rect recoverRect = new Rect(winW - pad - recW, r1Y, recW, (r2Y + r2H) - r1Y);
            bool canRecoverAll = p.isOperational && vm.queue.CanRecoverAll(p.platformId);
            if (theme.DrawButton(recoverRect, T("recover_all"), canRecoverAll ? theme.ButtonEmphasis : theme.ButtonNormal, canRecoverAll))
            {
                CloseDropdown();
                InvokeAction(CampaignAirCommand.RecoverAll);
            }

            float div1Y = r2Y + r2H + S(8f);
            GUI.DrawTexture(new Rect(pad, div1Y, innerW, 1f), theme.BorderDivider);

            // ---- ZONE 2: 2x3 Dispatch Control Grid ----
            float gap = S(14f), rowGap = S(8f);
            float lblH = S(18f), labelGap = S(2f), ctrlH = S(28f);
            float rowHeight = lblH + labelGap + ctrlH;
            float colW = Mathf.Floor((innerW - gap * 2f) / 3f);
            float col0 = pad;
            float col1 = pad + colW + gap;
            float col2 = pad + (colW + gap) * 2f;
            float col2W = winW - pad - col2;

            AirInventoryEntry selEntry = p.GetEntry(vm.aircraft);
            int maxReady = selEntry == null ? 0 : selEntry.readyCount;
            if (maxReady > 0 && vm.count > maxReady) vm.count = maxReady;
            if (vm.count < 1) vm.count = 1;

            float rowALblY = div1Y + S(8f);
            float rowACtrlY = rowALblY + lblH + labelGap;

            // Row A Labels
            GUI.Label(new Rect(col0, rowALblY, colW, lblH), T("type"), theme.FieldLabel);
            GUI.Label(new Rect(col1, rowALblY, colW, lblH), T("dest"), theme.FieldLabel);
            GUI.Label(new Rect(col2, rowALblY, col2W, lblH), T("assigned"), theme.FieldLabel);

            // Row A Col 0: Type ComboBox
            string typeText;
            if (selEntry != null)
            {
                typeText = WithCategory(AircraftDisplay(selEntry.aircraftPrefab) + " (" + selEntry.readyCount + ")", selEntry.aircraftPrefab);
            }
            else
            {
                typeText = T("no_aircraft");
            }
            Rect typeRect = new Rect(col0, rowACtrlY, colW, ctrlH);
            if (theme.DrawComboButton(typeRect, typeText, openDropdown == DropdownKind.Aircraft, p.entries.Count > 0))
            {
                ToggleDropdown(DropdownKind.Aircraft, typeRect);
            }

            // Row A Col 1: Destination ComboBox
            string destText = T("local_standby");
            bool hasTarget = !string.IsNullOrEmpty(vm.target) && vm.target != vm.selected;
            bool targetNear = false;
            AirPlatformRoster targetRoster;
            if (hasTarget && vm.ledger.TryGetPlatform(vm.target, out targetRoster) && targetRoster.isOperational)
            {
                targetNear = vm.queue.Near(vm.selected, vm.target);
                destText = "[" + T(targetNear ? "near_tag" : "far_tag") + "] " + targetRoster.displayName + " (" + T("free_slots") + " " + targetRoster.FreeCapacity() + ")";
            }
            else
            {
                hasTarget = false;
                vm.target = "";
            }
            Rect destRect = new Rect(col1, rowACtrlY, colW, ctrlH);
            if (theme.DrawComboButton(destRect, destText, openDropdown == DropdownKind.Destination, true))
            {
                ToggleDropdown(DropdownKind.Destination, destRect);
            }

            // Row A Col 2: Assigned ComboBox + ALL button
            float subGap = S(8f);
            float qtyW = Round(col2W * 0.62f);
            float allW = col2W - qtyW - subGap;
            Rect qtyRect = new Rect(col2, rowACtrlY, qtyW, ctrlH);
            if (theme.DrawComboButton(qtyRect, maxReady > 0 ? vm.count.ToString() : "0", openDropdown == DropdownKind.Count, maxReady > 0))
            {
                ToggleDropdown(DropdownKind.Count, qtyRect);
            }
            Rect allRect = new Rect(col2 + qtyW + subGap, rowACtrlY, allW, ctrlH);
            if (theme.DrawButton(allRect, T("all_qty"), maxReady > 0 ? theme.ButtonEmphasis : theme.ButtonNormal, maxReady > 0))
            {
                CloseDropdown();
                vm.AssignAll();
            }

            float rowBLblY = rowALblY + rowHeight + rowGap;
            float rowBCtrlY = rowBLblY + lblH + labelGap;

            // Row B Labels
            GUI.Label(new Rect(col0, rowBLblY, colW, lblH), T("loadout"), theme.FieldLabel);
            GUI.Label(new Rect(col1, rowBLblY, colW, lblH), T("sortie_info"), theme.FieldLabel);

            // Row B Col 0: Loadout ComboBox
            int presets = vm.Presets();
            string loadoutText = presets > 0 ? vm.PresetText() : T("default_loadout");
            Rect loadoutRect = new Rect(col0, rowBCtrlY, colW, ctrlH);
            if (theme.DrawComboButton(loadoutRect, loadoutText, openDropdown == DropdownKind.Loadout, presets > 0))
            {
                ToggleDropdown(DropdownKind.Loadout, loadoutRect);
            }

            // Row B Col 1: Recessed Sortie / Transfer Telemetry Box
            Rect infoBox = new Rect(col1, rowBCtrlY, colW, ctrlH);
            theme.DrawBorderedRect(infoBox, theme.RecessedBg, theme.BorderNormal);
            AirOpsDecision transferPreview = hasTarget
                ? vm.queue.PreviewTransferTarget(vm.selected, vm.target, vm.aircraft, vm.count)
                : AirOpsDecision.Ok();
            string infoSummary;
            Color infoColor = AirOpsTheme.TextMuted;
            if (!p.isOperational)
            {
                infoSummary = T("unavailable");
                infoColor = AirOpsTheme.TextRed;
            }
            else if (hasTarget && !transferPreview.allowed)
            {
                infoSummary = AirOpsStrings.Reason(transferPreview.reasonCode);
                infoColor = AirOpsTheme.TextRed;
            }
            else if (hasTarget && targetNear)
            {
                infoSummary = T("direct_instant");
                infoColor = AirOpsTheme.TextGreen;
            }
            else if (hasTarget)
            {
                infoSummary = T("native_transit")+" · "+T("prep_short")+" "+FormatDuration(SelectedPrepSeconds());
                infoColor = AirOpsTheme.TextPrimary;
            }
            else if (!avail.CanLaunch)
            {
                infoSummary = T("LAUNCH_BLOCKED") + ": " + AirOpsStrings.Reason(avail.launchBlocks.ToString());
                infoColor = AirOpsTheme.TextRed;
            }
            else
            {
                infoSummary=T("prep_short")+" "+FormatDuration(SelectedPrepSeconds());
                infoColor = AirOpsTheme.TextMuted;
            }
            float infoPad = S(8f);
            theme.DrawColoredLabel(new Rect(infoBox.x + infoPad, infoBox.y, infoBox.width - infoPad * 2f, infoBox.height), infoSummary, theme.SmallTintText, infoColor);

            // Row B Col 2: Dual emphasis action buttons (Prepare | Direct / Ferry Transfer)
            float actLeftW = Mathf.Floor((col2W - subGap) * 0.5f);
            float actRightW = col2W - subGap - actLeftW;
            bool canLaunch = maxReady > 0 && vm.count <= maxReady && p.isOperational && avail.CanLaunch;
            Rect launchRect = new Rect(col2, rowBCtrlY, actLeftW, ctrlH);
            if (theme.DrawButton(launchRect, T("stage"), canLaunch ? theme.ButtonEmphasis : theme.ButtonNormal, canLaunch))
            {
                CloseDropdown();
                InvokeAction(CampaignAirCommand.Launch);
            }

            string transferLabel = !hasTarget ? T("transfer_idle") : T(targetNear ? "direct" : "send");
            bool canTransfer = hasTarget && maxReady >= vm.count && p.isOperational && transferPreview.allowed && (targetNear || avail.CanLaunch);
            Rect transferRect = new Rect(col2 + actLeftW + subGap, rowBCtrlY, actRightW, ctrlH);
            if (theme.DrawButton(transferRect, transferLabel, canTransfer ? theme.ButtonEmphasis : theme.ButtonNormal, canTransfer))
            {
                CloseDropdown();
                InvokeAction(CampaignAirCommand.Transfer);
            }

            float div2Y = rowBCtrlY + ctrlH + S(10f);
            GUI.DrawTexture(new Rect(pad, div2Y, innerW, 1f), theme.BorderDivider);

            // ---- ZONE 3: 5-Column Flight Operations Table ----
            float tableTop = div2Y + S(8f);
            float statusBarH = S(28f);
            DrawFlightOperationsTable(pad, tableTop, innerW, winH - tableTop - statusBarH - S(6f));
        }

        string previewKey="";float previewSeconds;
        float SelectedPrepSeconds(){
            string key=vm.selected+"|"+vm.aircraft+"|"+vm.count+"|"+vm.preset;if(previewKey==key)return previewSeconds;
            var slots=new List<int>();string ignored;
            if(vm.queue.PresetSource!=null&&vm.Presets()>0)vm.queue.PresetSource.ReadPreset(vm.aircraft,vm.preset,out ignored,out slots);
            previewKey=key;previewSeconds=vm.queue.PreviewPreparation(vm.selected,vm.aircraft,vm.count,slots);return previewSeconds;
        }
        void DrawFlightOperationsTable(float x, float y, float width, float height)
        {
            allTasks.Clear();
            localTasks.Clear();
            for (int i = 0; i < vm.ledger.ActiveTasks.Count; i++)
            {
                CampaignAirTask t = vm.ledger.ActiveTasks[i];
                if (!CampaignAirQueue.Ours(t)) continue;
                allTasks.Add(t);
                if(vm.queue.InScope(t,vm.selected,false))
                {
                    localTasks.Add(t);
                }
            }

            List<CampaignAirTask> visible = vm.showAllOps ? allTasks : localTasks;

            // Section header + scope pills
            GUI.Label(new Rect(x, y, S(220f), S(22f)), T("flight_ops") + " (" + visible.Count + ")", theme.SectionLabel);
            float pillGap = S(4f);
            float pillAllW = S(108f);
            float pillLocalW = S(114f);
            float pillH = S(20f);
            Rect scopeLocal = new Rect(x + width - pillAllW - pillGap - pillLocalW, y + S(1f), pillLocalW, pillH);
            Rect scopeAll = new Rect(x + width - pillAllW, y + S(1f), pillAllW, pillH);
            var launchAll = new Rect(scopeLocal.x - S(96f) - pillGap, scopeLocal.y, S(96f), pillH);
            if(theme.DrawButton(launchAll,T("all_launch"),theme.ButtonEmphasis,visible.Exists(CampaignAirQueue.BeforeTakeoff))){CloseDropdown();InvokeAction(CampaignAirCommand.LaunchAll);}
            if (theme.DrawButton(scopeLocal, T("scope_current") + " (" + localTasks.Count + ")", !vm.showAllOps ? theme.ButtonSelected : theme.ButtonCompact, true))
            {
                vm.showAllOps = false;
                CloseDropdown();
            }
            if (theme.DrawButton(scopeAll, T("scope_all") + " (" + allTasks.Count + ")", vm.showAllOps ? theme.ButtonSelected : theme.ButtonCompact, true))
            {
                vm.showAllOps = true;
                CloseDropdown();
            }

            // Table frame
            float hdrOff = S(26f);
            Rect tableRect = new Rect(x, y + hdrOff, width, Math.Max(S(100f), height - hdrOff));
            theme.DrawBorderedRect(tableRect, theme.RecessedBg, theme.BorderNormal);

            // 5 columns: State | Aircraft | Platform/Route | Info | Actions
            float scrollBarReserve = 18f;
            float contentW = tableRect.width - 2f - scrollBarReserve;
            float wState = Mathf.Floor(contentW * 0.125f);
            float wAir = Mathf.Floor(contentW * 0.215f);
            float wRoute = Mathf.Floor(contentW * 0.205f);
            float wInfo = Mathf.Floor(contentW * 0.265f);
            float wAct = contentW - wState - wAir - wRoute - wInfo;

            float x0 = tableRect.x + 1f;
            float x1 = x0 + wState;
            float x2 = x1 + wAir;
            float x3 = x2 + wRoute;
            float x4 = x3 + wInfo;

            // Header bar with vertical column dividers
            float headerH = S(24f);
            float cellPad = S(8f);
            GUI.DrawTexture(new Rect(tableRect.x + 1f, tableRect.y + 1f, tableRect.width - 2f, headerH), theme.HeaderBg);
            GUI.DrawTexture(new Rect(tableRect.x + 1f, tableRect.y + 1f + headerH, tableRect.width - 2f, 1f), theme.BorderNormal);
            GUI.Label(new Rect(x0 + cellPad, tableRect.y + 1f, wState - cellPad, headerH), T("col_state"), theme.TableHeaderText);
            DrawColDivider(x1, tableRect.y + 3f, headerH - 4f);
            GUI.Label(new Rect(x1 + cellPad, tableRect.y + 1f, wAir - cellPad, headerH), T("col_aircraft"), theme.TableHeaderText);
            DrawColDivider(x2, tableRect.y + 3f, headerH - 4f);
            GUI.Label(new Rect(x2 + cellPad, tableRect.y + 1f, wRoute - cellPad, headerH), T("col_route"), theme.TableHeaderText);
            DrawColDivider(x3, tableRect.y + 3f, headerH - 4f);
            GUI.Label(new Rect(x3 + cellPad, tableRect.y + 1f, wInfo - cellPad, headerH), T("col_info"), theme.TableHeaderText);
            DrawColDivider(x4, tableRect.y + 3f, headerH - 4f);
            GUI.Label(new Rect(x4 + cellPad, tableRect.y + 1f, wAct - cellPad, headerH), T("col_actions"), theme.TableHeaderText);

            Rect bodyRect = new Rect(tableRect.x + 1f, tableRect.y + 2f + headerH, tableRect.width - 2f, tableRect.height - headerH - 3f);
            if (visible.Count == 0)
            {
                GUI.Label(new Rect(bodyRect.x, bodyRect.y + S(18f), bodyRect.width, S(24f)), T("no_ops"), theme.CellCenterText);
                return;
            }

            float rowH = S(40f);
            Rect viewRect = new Rect(0f, 0f, contentW, visible.Count * rowH);
            if(!string.IsNullOrEmpty(vm.focusRow)){
                int row=visible.FindIndex(t=>t.taskId==vm.focusRow);
                if(row>=0){opsScroll.y=Math.Max(0,Math.Min(row*rowH,viewRect.height-bodyRect.height));vm.focusRow="";}
            }
            opsScroll = GUI.BeginScrollView(bodyRect, opsScroll, viewRect);

            for (int i = 0; i < visible.Count; i++)
            {
                CampaignAirTask t = visible[i];
                float ry = i * rowH;
                bool isSel = t.taskId == vm.task;

                DrawRowBackground(ry,contentW,rowH,i,isSel,true);

                // Row click selects task (behind inline buttons)
                float c0 = 0f, c1 = wState, c2 = wState + wAir, c3 = wState + wAir + wRoute, c4 = wState + wAir + wRoute + wInfo;
                if (GUI.Button(new Rect(0f, ry, c4, rowH), "", GUIStyle.none))
                {
                    vm.task = t.taskId;
                }

                // Col 0: State
                theme.DrawColoredLabel(new Rect(c0 + cellPad, ry, wState - cellPad, rowH), (CampaignAirQueue.BeforeTakeoff(t)&&t.stagedControls?T(t.remainingSeconds<=0&&!vm.queue.GroundPending(t)&&!t.launchOrdered?"READY_HOLD":t.launchOrdered?"ordered":"stage_busy"):T(t.Phase.ToString())), theme.CellTintText, PhaseColor(t.Phase));

                // Col 1: Aircraft + count + preset/category
                string airLine = AircraftDisplay(t.aircraftPrefab) + " × " + t.count;
                string subLine = CategoryTag(t.aircraftPrefab);
                if (!string.IsNullOrEmpty(t.presetLabel))
                    subLine += (subLine.Length == 0 ? "" : " · ") + t.presetLabel;
                GUI.Label(new Rect(c1 + cellPad, ry + S(3f), wAir - cellPad, S(18f)), airLine, theme.BodyText);
                GUI.Label(new Rect(c1 + cellPad, ry + S(20f), wAir - cellPad, S(15f)), subLine, theme.SmallMutedText);

                // Col 2: Platform / Route
                string srcName = PlatformName(t.sourcePlatformId);
                string dstName = string.IsNullOrEmpty(t.targetPlatformId) ? "" : PlatformName(t.targetPlatformId);
                string routeText = string.IsNullOrEmpty(dstName) || dstName == srcName ? srcName : (srcName + " → " + dstName);
                GUI.Label(new Rect(c2 + cellPad, ry, wRoute - cellPad - S(4f), rowH), routeText, theme.CellText);

                // Col 3: Info + slim progress bar
                string infoLine;
                Color infoCol = AirOpsTheme.TextMuted;
                if (!string.IsNullOrEmpty(t.waitReason))
                {
                    infoLine = AirOpsStrings.Reason(t.waitReason);
                    infoCol = AirOpsTheme.TextRed;
                }
                else if (t.Phase == AirTaskPhase.Airborne)
                {
                    infoLine = T("await_orders_info");
                    infoCol = AirOpsTheme.TextSky;
                }
                else if (t.Phase == AirTaskPhase.Transferring)
                {
                    infoLine = T("en_route_to") + " " + dstName + " · " + (vm.queue.IsNative?T("native_transit"):FormatDuration(t.remainingSeconds));
                    infoCol = AirOpsTheme.TextPrimary;
                }
                else
                {
                    infoLine = T(t.Phase.ToString()) + " · " + T("remaining_short") + " " + FormatDuration(t.remainingSeconds);
                    infoCol = AirOpsTheme.TextPrimary;
                }
                int groundWaiting=vm.queue.GroundWaiting(t);
                if (groundWaiting > 0) infoLine += " · " + T("waiting_short") + " " + groundWaiting + AircraftUnit();
                theme.DrawColoredLabel(new Rect(c3 + cellPad, ry + S(4f), wInfo - cellPad - S(6f), S(22f)), infoLine, theme.SmallTintText, infoCol);

                if ((t.totalSeconds > 0f || vm.queue.GroundPending(t)) && t.Phase != AirTaskPhase.Airborne)
                {
                    float prog = t.groundScheduled?vm.queue.GroundProgress(t):Mathf.Clamp(1f - t.remainingSeconds / t.totalSeconds, 0f, 1f);
                    float barH = Math.Max(2f, S(3f));
                    Rect pTrack = new Rect(c3 + cellPad, ry + rowH - S(8f), wInfo - cellPad - S(10f), barH);
                    GUI.DrawTexture(pTrack, theme.TitleBarBg);
                    GUI.DrawTexture(new Rect(pTrack.x, pTrack.y, Round(pTrack.width * prog), pTrack.height), PhaseBarTex(t.Phase));
                }

                // Col 4: Inline Action Buttons
                float btnPad = S(6f);
                float btnGap = S(4f);
                float btnH = S(24f);
                float btnY = ry + Round((rowH - btnH) * 0.5f);
                if (CampaignAirQueue.BeforeTakeoff(t))
                {
                    float half = Mathf.Floor((wAct - 2f * btnPad - btnGap) * 0.5f);
                    Rect request = new Rect(c4 + btnPad, btnY, half, btnH);
                    if (theme.DrawButton(request, T("launch"), t.launchOrdered ? theme.ButtonArmed : theme.ButtonNormal))
                    {
                        vm.task=t.taskId;CloseDropdown();InvokeAction(CampaignAirCommand.ToggleLaunch);
                    }
                    Rect abortRect = new Rect(request.xMax + btnGap, btnY, half, btnH);
                    if (theme.DrawButton(abortRect, T("abort_launch"), theme.ButtonCompact, true))
                    {
                        vm.task = t.taskId;
                        CloseDropdown();
                        InvokeAction(CampaignAirCommand.Cancel);
                    }
                }
                else if (CampaignAirQueue.Flying(t))
                {
                    float availW = wAct - btnPad * 2f - btnGap;
                    float divW = Mathf.Floor(availW * 0.58f);
                    float rtbW = availW - divW;
                    Rect divRect = new Rect(c4 + btnPad, btnY, divW, btnH);
                    bool divOpen = openDropdown == DropdownKind.RowDivert && dropdownTaskId == t.taskId;
                    if (theme.DrawButton(divRect, T("divert") + " ▾", divOpen ? theme.ButtonSelected : theme.ButtonEmphasis, true))
                    {
                        vm.task = t.taskId;
                        Rect winAnchor = new Rect(Round(bodyRect.x + divRect.x - opsScroll.x), Round(bodyRect.y + divRect.y - opsScroll.y), divRect.width, divRect.height);
                        ToggleDropdown(DropdownKind.RowDivert, winAnchor, t.taskId);
                    }

                    bool alreadyReturning = t.Phase == AirTaskPhase.Transferring && t.targetPlatformId == t.homePlatformId && string.IsNullOrEmpty(t.waitReason);
                    Rect rtbRect = new Rect(c4 + btnPad + divW + btnGap, btnY, rtbW, btnH);
                    if (theme.DrawButton(rtbRect, T("home"), alreadyReturning ? theme.ButtonCompact : theme.ButtonNormal, !alreadyReturning))
                    {
                        vm.task = t.taskId;
                        vm.target = t.homePlatformId;
                        CloseDropdown();
                        InvokeAction(CampaignAirCommand.Divert);
                    }
                }
                else
                {
                    GUI.Label(new Rect(c4 + btnPad, ry, wAct - btnPad * 2f, rowH), T(t.Phase.ToString()), theme.CellCenterText);
                }
            }

            GUI.EndScrollView();
        }

        void DrawFlightLineTab(float winW, float winH)
        {
            float pad = S(14f);
            float innerW = winW - pad * 2f;

            // Filter bar
            float fx = pad;
            float filterY = S(46f);
            float filterH = S(24f);
            float filterGap = S(6f);
            for (int i = 0; i < 3; i++)
            {
                float bw = i == 1 ? S(82f) : S(68f);
                if (theme.DrawButton(new Rect(fx, filterY, bw, filterH), T(FilterKeys[i]), vm.filter == i ? theme.ButtonSelected : theme.ButtonCompact, true))
                {
                    vm.filter = i;
                }
                fx += bw + filterGap;
            }

            List<AirPlatformRoster> visiblePlatforms = PlatformSnapshot();
            int opPlatforms = 0;
            for (int i = 0; i < visiblePlatforms.Count; i++) if (visiblePlatforms[i].isOperational && AllowedFilter(visiblePlatforms[i], vm.filter)) opPlatforms++;
            GUI.Label(new Rect(pad, filterY, innerW, filterH),
                T("total") + ": " + vm.ledger.GetGlobalAircraftTotal() + " · " + T("platforms_count") + ": " + opPlatforms,
                theme.BodyRightText);

            // Build rows (platform x aircraft, or 1 empty row if hangar is empty)
            lineRows.Clear();
            List<FlightLineRow> rows = lineRows;
            for (int i = 0; i < visiblePlatforms.Count; i++)
            {
                AirPlatformRoster r = visiblePlatforms[i];
                if (!r.isOperational || !AllowedFilter(r, vm.filter)) continue;
                bool added = false;
                for (int j = 0; j < r.entries.Count; j++)
                {
                    AirInventoryEntry e = r.entries[j];
                    if (e.TotalCommitted <= 0) continue;
                    rows.Add(new FlightLineRow { roster = r, entry = e });
                    added = true;
                }
                if (!added) rows.Add(new FlightLineRow { roster = r, entry = null });
            }

            float tableY = S(78f);
            float statusBarH = S(28f);
            Rect tableRect = new Rect(pad, tableY, innerW, Math.Max(S(120f), winH - tableY - statusBarH - S(6f)));
            theme.DrawBorderedRect(tableRect, theme.RecessedBg, theme.BorderNormal);

            float contentW = tableRect.width - 2f - 18f;
            float wHost = Mathf.Floor(contentW * 0.20f);
            float wKind = Mathf.Floor(contentW * 0.07f);
            float wCap = Mathf.Floor(contentW * 0.135f);
            float wAir = Mathf.Floor(contentW * 0.20f);
            float wNum = Mathf.Floor(contentW * 0.072f);
            float wAct = contentW - wHost - wKind - wCap - wAir - wNum * 4f;

            float headerH = S(24f);
            float cellPad = S(8f);
            float tightPad = S(6f);
            GUI.DrawTexture(new Rect(tableRect.x + 1f, tableRect.y + 1f, tableRect.width - 2f, headerH), theme.HeaderBg);
            GUI.DrawTexture(new Rect(tableRect.x + 1f, tableRect.y + 1f + headerH, tableRect.width - 2f, 1f), theme.BorderNormal);

            float cx = tableRect.x + 1f;
            GUI.Label(new Rect(cx + cellPad, tableRect.y + 1f, wHost - cellPad, headerH), T("col_host"), theme.TableHeaderText); cx += wHost;
            DrawColDivider(cx, tableRect.y + 3f, headerH - 4f);
            GUI.Label(new Rect(cx + tightPad, tableRect.y + 1f, wKind - tightPad, headerH), T("col_kind"), theme.TableHeaderText); cx += wKind;
            DrawColDivider(cx, tableRect.y + 3f, headerH - 4f);
            GUI.Label(new Rect(cx + tightPad, tableRect.y + 1f, wCap - tightPad, headerH), T("col_capacity"), theme.TableHeaderText); cx += wCap;
            DrawColDivider(cx, tableRect.y + 3f, headerH - 4f);
            GUI.Label(new Rect(cx + cellPad, tableRect.y + 1f, wAir - cellPad, headerH), T("col_aircraft"), theme.TableHeaderText); cx += wAir;
            DrawColDivider(cx, tableRect.y + 3f, headerH - 4f);
            GUI.Label(new Rect(cx, tableRect.y + 1f, wNum, headerH), T("col_total"), theme.CellCenterText); cx += wNum;
            GUI.Label(new Rect(cx, tableRect.y + 1f, wNum, headerH), T("col_ready"), theme.CellCenterText); cx += wNum;
            GUI.Label(new Rect(cx, tableRect.y + 1f, wNum, headerH), T("col_busy"), theme.CellCenterText); cx += wNum;
            GUI.Label(new Rect(cx, tableRect.y + 1f, wNum, headerH), T("col_airborne"), theme.CellCenterText); cx += wNum;
            DrawColDivider(cx, tableRect.y + 3f, headerH - 4f);
            GUI.Label(new Rect(cx + tightPad, tableRect.y + 1f, wAct - tightPad, headerH), T("col_actions"), theme.TableHeaderText);

            Rect bodyRect = new Rect(tableRect.x + 1f, tableRect.y + 2f + headerH, tableRect.width - 2f, tableRect.height - headerH - 3f);
            float rowH = S(30f);
            float barH = S(18f);
            float barOffY = Round((rowH - barH) * 0.5f);
            float actBtnH = S(22f);
            float actBtnOffY = Round((rowH - actBtnH) * 0.5f);

            lineScroll = GUI.BeginScrollView(bodyRect, lineScroll, new Rect(0f, 0f, contentW, rows.Count * rowH));
            for (int i = 0; i < rows.Count; i++)
            {
                FlightLineRow row = rows[i];
                float ry = i * rowH;
                bool selPlat = row.roster.platformId == vm.selected;
                DrawRowBackground(ry,contentW,rowH,i,selPlat,false);

                float rx = 0f;
                GUI.Label(new Rect(rx + cellPad, ry, wHost - cellPad, rowH), row.roster.displayName, theme.CellText); rx += wHost;
                GUI.Label(new Rect(rx + tightPad, ry, wKind - tightPad, rowH), AirOpsStrings.KindTag(row.roster.Kind), theme.SmallMutedText); rx += wKind;

                int used = row.roster.TotalCommittedCount();
                float ratio = row.roster.maxCapacity > 0 ? (float)used / row.roster.maxCapacity : 0f;
                theme.DrawProgressBar(new Rect(rx + S(4f), ry + barOffY, wCap - S(10f), barH), ratio, theme.BarRedFill, used + "/" + row.roster.maxCapacity);
                rx += wCap;

                if (row.entry != null)
                {
                    string airName = WithCategory(AircraftDisplay(row.entry.aircraftPrefab), row.entry.aircraftPrefab);
                    int busy = row.entry.launchingCount + row.entry.recoveringCount + row.entry.rearmingCount;
                    GUI.Label(new Rect(rx + cellPad, ry, wAir - cellPad, rowH), airName, theme.CellText); rx += wAir;
                    GUI.Label(new Rect(rx, ry, wNum, rowH), row.entry.TotalCommitted.ToString(), theme.CellCenterText); rx += wNum;
                    theme.DrawColoredLabel(new Rect(rx, ry, wNum, rowH), row.entry.readyCount.ToString(), theme.CellCenterTintText, row.entry.readyCount > 0 ? AirOpsTheme.TextGreen : AirOpsTheme.TextMuted); rx += wNum;
                    theme.DrawColoredLabel(new Rect(rx, ry, wNum, rowH), busy.ToString(), theme.CellCenterTintText, busy > 0 ? AirOpsTheme.TextAmber : AirOpsTheme.TextMuted); rx += wNum;
                    theme.DrawColoredLabel(new Rect(rx, ry, wNum, rowH), row.entry.inFlightCount.ToString(), theme.CellCenterTintText, row.entry.inFlightCount > 0 ? AirOpsTheme.TextSky : AirOpsTheme.TextMuted); rx += wNum;
                }
                else
                {
                    GUI.Label(new Rect(rx + cellPad, ry, wAir - cellPad, rowH), T("empty"), theme.SmallMutedText); rx += wAir + wNum * 4f;
                }

                if (theme.DrawButton(new Rect(rx + tightPad, ry + actBtnOffY, wAct - tightPad * 2f, actBtnH), T("open_deck"), theme.ButtonEmphasis, true))
                {
                    vm.Select(row.roster.platformId);
                    if (row.entry != null) vm.ChooseType(row.entry.aircraftPrefab);
                    vm.activeTab = 0;
                    CloseDropdown();
                }
            }
            GUI.EndScrollView();
        }

        void DrawStatusBar(float winW, float winH)
        {
            float barH = S(28f);
            float barY = winH - barH;
            GUI.DrawTexture(new Rect(1f, barY, winW - 2f, barH - 1f), theme.TitleBarBg);
            GUI.DrawTexture(new Rect(1f, barY, winW - 2f, 1f), theme.BorderDivider);

            string msg = string.IsNullOrEmpty(vm.feedback) ? T("help") : AirOpsStrings.Reason(vm.feedback);
            Color col = string.IsNullOrEmpty(vm.feedback)
                ? AirOpsTheme.TextMuted
                : (vm.feedback == "OK" ? AirOpsTheme.TextGreen : AirOpsTheme.TextRed);
            float totalW = S(104f);
            float pad = S(14f);
            theme.DrawColoredLabel(new Rect(pad, barY + S(2f), winW - totalW - pad * 2f, barH - S(4f)), msg, theme.SmallTintText, col);
            GUI.Label(new Rect(winW - totalW - pad, barY + S(2f), totalW, barH - S(4f)), T("total") + ": " + vm.ledger.GetGlobalAircraftTotal(), theme.BodyRightText);
        }

        Rect ComputeDropdownRect(float winW, float winH)
        {
            float itemH = S(26f);
            float extraTop = openDropdown == DropdownKind.Platform ? S(28f) : (openDropdown == DropdownKind.RowDivert ? S(24f) : 0f);
            int count = CountDropdownItems();
            float desiredW = openDropdown == DropdownKind.RowDivert ? S(280f) : Math.Max(dropdownAnchor.width, S(140f));
            if (openDropdown == DropdownKind.Platform) desiredW = Math.Max(desiredW, S(224f));
            float desiredH = Math.Min(S(230f), extraTop + Math.Max(1, count) * itemH + S(6f));
            float margin = S(8f);
            float x = Round(Mathf.Clamp(dropdownAnchor.x, margin, winW - desiredW - margin));
            float y = Round(dropdownAnchor.y + dropdownAnchor.height + 2f);
            if(openDropdown==DropdownKind.GameSpeed&&dropdownAnchor.y-desiredH>=margin)y=Round(dropdownAnchor.y-desiredH-2f);
            if (y + desiredH > winH - margin)
            {
                y = Round(Math.Max(S(36f), dropdownAnchor.y - desiredH - 2f));
            }
            return new Rect(x, y, Round(desiredW), Round(desiredH));
        }

        int CountDropdownItems()
        {
            if(menuKind==openDropdown && menuFilter==vm.filter && menuSelection==vm.selected && menuType==vm.aircraft)
                return menuCount;

            menuKind=openDropdown;
            menuFilter=vm.filter;
            menuSelection=vm.selected;
            menuType=vm.aircraft;
            menuCount=0;
            menuPlatforms.Clear();
            menuAircraft.Clear();
            switch(menuKind)
            {
                case DropdownKind.Language: menuCount=2; break;
                case DropdownKind.GameSpeed:
                    var cd=CampaignManager.instance==null?null:CampaignManager.instance.campaignData;
                    menuCount=cd==null||cd.timeCompression==null?0:cd.timeCompression.Count;
                    break;
                case DropdownKind.Platform:
                case DropdownKind.Destination:
                case DropdownKind.RowDivert:
                    foreach(AirPlatformRoster r in PlatformSnapshot())
                        if(r.isOperational &&
                           (menuKind!=DropdownKind.Platform || AllowedFilter(r,vm.filter)) &&
                           (menuKind!=DropdownKind.Destination || r.platformId!=vm.selected))
                            menuPlatforms.Add(r);
                    menuCount=menuPlatforms.Count+(menuKind==DropdownKind.Destination?1:0);
                    break;
                case DropdownKind.Aircraft:
                    AirPlatformRoster p;
                    if(vm.ledger.TryGetPlatform(vm.selected,out p))
                        foreach(AirInventoryEntry e in p.entries)
                            if(e.TotalCommitted>0)menuAircraft.Add(e);
                    menuCount=menuAircraft.Count;
                    break;
                case DropdownKind.Count:
                    menuCount=Math.Max(1,vm.SelectedReadyCount());break;
                case DropdownKind.Loadout:
                    menuCount=vm.Presets();break;
            }
            return menuCount;
        }

        void DrawDropdownOverlay(float winW, float winH)
        {
            Rect rect = ComputeDropdownRect(winW, winH);
            float sh = S(3f);
            GUI.DrawTexture(new Rect(rect.x + sh, rect.y + sh, rect.width, rect.height), theme.Shadow);
            theme.DrawBorderedRect(rect, theme.DropdownBg, theme.BorderBright);

            float topOffset = S(3f);
            if (openDropdown == DropdownKind.Platform)
            {
                float bGap = S(3f);
                float pad = S(4f);
                float bw = Mathf.Floor((rect.width - pad * 2f - bGap * 2f) / 3f);
                for (int i = 0; i < 3; i++)
                {
                    if (theme.DrawButton(new Rect(rect.x + pad + i * (bw + bGap), rect.y + pad, bw, S(20f)), T(FilterKeys[i]), vm.filter == i ? theme.ButtonSelected : theme.ButtonCompact, true))
                    {
                        vm.filter = i;
                    }
                }
                topOffset = S(28f);
            }
            else if (openDropdown == DropdownKind.RowDivert)
            {
                float hdrH = S(22f);
                GUI.DrawTexture(new Rect(rect.x + 1f, rect.y + 1f, rect.width - 2f, hdrH), theme.HeaderBg);
                GUI.Label(new Rect(rect.x + S(8f), rect.y + 1f, rect.width - S(16f), hdrH), T("choose_divert"), theme.TableHeaderText);
                topOffset = S(24f);
            }

            float itemH = S(26f);
            int itemCount = CountDropdownItems();
            Rect listArea = new Rect(rect.x + 2f, rect.y + topOffset, rect.width - 4f, rect.height - topOffset - S(3f));
            float contentH = Math.Max(itemH, itemCount * itemH);
            float innerW = contentH > listArea.height ? listArea.width - 18f : listArea.width;

            dropdownScroll = GUI.BeginScrollView(listArea, dropdownScroll, new Rect(0f, 0f, innerW, contentH));
            DropdownKind kind=openDropdown;
            string rowTaskId=dropdownTaskId;
            for(int i=0;i<itemCount;i++)
            {
                string id="",label="";
                bool selected=false,enabled=true;
                switch(kind)
                {
                    case DropdownKind.Language: label=i==0?"English":"简体中文"; selected=AirOpsStrings.English==(i==0); break;
                    case DropdownKind.GameSpeed:
                        var cd=CampaignManager.instance.campaignData;
                        label=cd.timeCompression[i].ToString("0.##")+"×";
                        selected=i==SpeedIndex(cd);
                        break;
                    case DropdownKind.Platform:
                        AirPlatformRoster r=menuPlatforms[i];
                        id=r.platformId;
                        AirOpsAvailability av=Availability(id);
                        label="["+AirOpsStrings.KindTag(r.Kind)+"] "+r.displayName+" ("+r.TotalCommittedCount()+"/"+r.maxCapacity+")";
                        if(!av.CanLaunch||!av.CanRecover)label+=" ["+T("deck_locked")+"]";
                        selected=id==vm.selected;
                        break;
                    case DropdownKind.Aircraft:
                        AirInventoryEntry e=menuAircraft[i];id=e.aircraftPrefab;
                        label=WithCategory(AircraftDisplay(id), id)+" · "+T("ready")+" "+e.readyCount+"/"+e.TotalCommitted;
                        selected=id==vm.aircraft;
                        break;
                    case DropdownKind.Destination:
                        if(i==0)label=T("local_standby");
                        else{
                            AirPlatformRoster d=menuPlatforms[i-1];id=d.platformId;
                            bool near=vm.queue.Near(vm.selected,id);
                            AirOpsDecision check=vm.queue.PreviewTransferTarget(vm.selected,id,vm.aircraft,vm.count);
                            label="["+T(near?"near_tag":"far_tag")+"] "+d.displayName+" ("+T("free_slots")+" "+d.FreeCapacity()+")";
                            if(!check.allowed)label+=" ["+AirOpsStrings.Reason(check.reasonCode)+"]";
                        }
                        selected=id==(vm.target??"");
                        break;
                    case DropdownKind.Count:
                        label=(i+1).ToString();selected=vm.count==i+1;break;
                    case DropdownKind.Loadout:
                        string name;List<int> slots;
                        label=vm.queue.PresetSource!=null&&vm.queue.PresetSource.ReadPreset(vm.aircraft,i,out name,out slots)?name:("#"+i);
                        selected=vm.preset==i;break;
                    case DropdownKind.RowDivert:
                        AirPlatformRoster dest=menuPlatforms[i];id=dest.platformId;
                        AirOpsDecision decision=vm.queue.PreviewDivertTarget(rowTaskId,id);
                        label="→ "+dest.displayName+" ("+dest.TotalCommittedCount()+"/"+dest.maxCapacity+")";
                        if(!decision.allowed)label+=" ["+AirOpsStrings.Reason(decision.reasonCode)+"]";
                        enabled=decision.allowed;
                        break;
                }

                bool prev=GUI.enabled;
                GUI.enabled=prev&&enabled;
                bool clicked=GUI.Button(new Rect(0f,i*itemH,innerW,itemH),label,
                    selected?theme.DropdownItemSelected:theme.DropdownItem);
                GUI.enabled=prev;
                if(!clicked)continue;

                if(kind==DropdownKind.RowDivert){
                    // Capture the task id before CloseDropdown clears it.
                    vm.task=rowTaskId;vm.target=id;CloseDropdown();
                    InvokeAction(CampaignAirCommand.Divert);
                }else{
                    switch(kind){
                        case DropdownKind.Language: SteamAirHooks.Language(i==0); break;
                        case DropdownKind.GameSpeed:
                            SelectSpeed(i);break;
                        case DropdownKind.Platform:vm.Select(id);break;
                        case DropdownKind.Aircraft:vm.ChooseType(id);break;
                        case DropdownKind.Destination:vm.target=id;break;
                        case DropdownKind.Count:vm.count=i+1;break;
                        case DropdownKind.Loadout:vm.preset=i;break;
                    }
                    CloseDropdown();
                    if(kind==DropdownKind.GameSpeed)break;
                }
            }

            GUI.EndScrollView();
        }

        void DrawRowBackground(float y,float width,float height,int row,bool selected,bool accent)
        {
            GUI.DrawTexture(new Rect(0f,y,width,height),selected?theme.RowSelectedBg:((row&1)==0?theme.RowEvenBg:theme.RowOddBg));
            if(selected&&accent)GUI.DrawTexture(new Rect(0f,y,Math.Max(2f,S(3f)),height),theme.AccentAmber);
            GUI.DrawTexture(new Rect(0f,y+height-1f,width,1f),theme.BorderDivider);
        }

        void DrawColDivider(float x, float y, float h)
        {
            GUI.DrawTexture(new Rect(x, y, 1f, h), theme.BorderDivider);
        }

        static Color PhaseColor(AirTaskPhase phase)
        {
            switch (phase)
            {
                case AirTaskPhase.Preparing: return AirOpsTheme.TextAmber;
                case AirTaskPhase.Launching: return new Color(0.98f, 0.78f, 0.45f, 1f);
                case AirTaskPhase.Airborne: return AirOpsTheme.TextSky;
                case AirTaskPhase.Transferring: return AirOpsTheme.TextSky;
                case AirTaskPhase.Recovering: return AirOpsTheme.TextGreen;
                case AirTaskPhase.Rearming: return AirOpsTheme.TextMuted;
                default: return AirOpsTheme.TextPrimary;
            }
        }

        Texture2D PhaseBarTex(AirTaskPhase phase)
        {
            switch (phase)
            {
                case AirTaskPhase.Preparing:
                case AirTaskPhase.Launching:
                    return theme.BarAmberFill;
                case AirTaskPhase.Transferring:
                    return theme.BarBlueFill;
                case AirTaskPhase.Recovering:
                    return theme.BarGreenFill;
                default:
                    return theme.BarRedFill;
            }
        }

        struct FlightLineRow
        {
            public AirPlatformRoster roster;
            public AirInventoryEntry entry;
        }

        public void Dispose()
        {
            theme.Dispose();
        }
    }
}
