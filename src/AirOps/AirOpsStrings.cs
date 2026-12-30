using System.Collections.Generic;

namespace WotsAirOps
{
    public static class AirOpsStrings
    {
        public static bool English;
        static readonly Dictionary<string, string> dictionary = new Dictionary<string, string>();

        static AirOpsStrings()
        {
            // Chinese product UI today; vocabulary remains localizable.
            Add("stage","整备","Prepare"); Add("stage_busy","整备中","Preparing"); Add("ordered","已预约起飞","Launch armed");
            Add("READY_HOLD","已整备，等待起飞","Ready · hold"); Add("all_launch","全部起飞","Launch all"); Add("speed","倍速","Speed");Add("unlimited","不限","Unlimited");
            Add("AIR_HOURS","等待原生起飞时段","Waiting for opening time"); Add("NATIVE_GATE","等待原生放行","Waiting for game permission");
            Add("NATIVE_LINK_PENDING","等待原生编组关联","Waiting for the native group");
            Add("NATIVE_DB","原生飞机数据不可用","Aircraft unavailable"); Add("NO_PREPARATIONS","没有可起飞的整备作业","No prepared jobs");
            Add("native_transit","原生编组转场中","Native group en route"); Add("NOT_PREPARING","不是待飞作业","Not preparing");
            // Window & Navigation
            Add("title", "航空管理", "Air Ops");
            Add("map_group", "航空编队", "Air group");
            Add("flight_deck", "飞行甲板", "Flight Deck");
            Add("flight_line", "飞行线总览", "Flight Line");
            Add("close", "关闭", "Close");
            Add("pause", "暂停 / 继续", "Pause / Resume");
            Add("all", "全部", "All");
            Add("ship", "载机舰", "Ships");
            Add("field", "机场", "Airfields");
            Add("platforms", "平台", "Platforms");
            Add("switch_platform", "切换平台", "Switch Deck");
            Add("open_deck", "打开甲板", "Open Deck");

            // Top Capacity & Utilisation Bars
            Add("aircraft_capacity", "载机容量", "Aircraft Capacity");
            Add("deck_utilisation", "甲板作业", "Deck operations");
            Add("ground_utilisation","地勤槽位","Ground slots"); Add("group_lanes","组","group lanes");
            Add("aircraft_unit","架"," aircraft"); Add("supply_short","补给","Supply"); Add("landing_short","降落","Landing");
            Add("waiting_short","排队","Queued"); Add("GROUND_QUEUE","等待地勤槽位","Waiting for servicing slot");
            Add("DECK_QUEUE","等待甲板","Waiting for deck");
            Add("servicing_status", "整备与在空", "Servicing & Air");
            Add("recover_all", "全部返航", "Recover All");
            Add("deck_idle", "甲板空闲", "Deck Clear");
            Add("deck_busy", "甲板作业中", "Deck Active");
            Add("deck_cooldown", "甲板冷却", "Cooldown");
            Add("deck_locked", "甲板受限", "Deck Locked");

            // 2x3 Dispatch Control Grid
            Add("type", "类型", "Type");
            Add("dest", "目标平台", "Destination");
            Add("assigned", "指派", "Assigned");
            Add("all_qty", "全部", "ALL");
            Add("loadout", "配置", "Loadout");
            Add("sortie_info", "作业概况", "Sortie Info");
            Add("local_standby", "本平台（仅起飞待命）", "Local (Await Orders)");
            Add("default_loadout", "标准配置", "Standard Loadout");
            Add("no_aircraft", "机库无可用飞机", "No aircraft aboard");
            Add("launch", "起飞", "LAUNCH");
            Add("transfer_idle", "转场调拨", "TRANSFER");
            Add("direct", "直接调拨", "DIRECT TRANSFER");
            Add("send", "编队转场", "FERRY TRANSFER");
            Add("near_tag", "近距·直调", "Near·Direct");
            Add("far_tag", "远距·飞转", "Far·Ferry");
            Add("free_slots", "空位", "Free");
            Add("prep_short", "准备", "Prep");
            Add("takeoff_short", "起飞", "Launch");
            Add("rearm_short", "整备", "Rearm");
            Add("eta_short", "预计航程", "Est. Transit");
            Add("direct_instant", "近距直调 · 立即入库", "Nearby · Instant Transfer");

            // Flight Operations Table (5-column grid)
            Add("flight_ops", "起降作业", "Flight Operations");
            Add("scope_current", "本平台", "This Deck");
            Add("scope_all", "全部平台", "All Decks");
            Add("col_state", "状态", "State");
            Add("col_aircraft", "飞机", "Aircraft");
            Add("col_route", "平台 / 航线", "Platform / Route");
            Add("col_info", "信息", "Info");
            Add("col_actions", "行动", "Actions");
            Add("abort_launch", "中止起飞", "Abort");
            Add("divert", "改降", "Divert");
            Add("home", "返航", "RTB");
            Add("choose_divert", "选择改降目标", "Select Divert Base");
            Add("no_ops", "当前无起降或飞行作业", "No active flight operations");
            Add("await_orders_info", "在空待命 · 请点击改降或返航", "Airborne · Awaiting divert or RTB");
            Add("en_route_to", "飞往", "En route to");
            Add("remaining_short", "剩余", "ETA");

            // Flight Line Overview Table
            Add("col_host", "平台", "Host");
            Add("col_kind", "类别", "Type");
            Add("col_capacity", "容量", "Capacity");
            Add("col_total", "总计", "Total");
            Add("col_ready", "可用", "Ready");
            Add("col_busy", "作业", "Busy");
            Add("col_airborne", "在空", "Airborne");
            Add("stock", "机库", "Inventory");
            Add("groups", "编队与队列", "Groups & Queue");
            Add("ready", "可用", "Ready");
            Add("flight", "在空", "Airborne");
            Add("busy", "作业", "Busy");
            Add("capacity", "占位", "Capacity");
            Add("count", "数量", "Qty");
            Add("preset", "配置", "Loadout");
            Add("cancel", "中止起飞", "Abort");
            Add("wait", "待命", "Standby");
            Add("empty", "暂无", "None");
            Add("unavailable", "不可用", "Unavailable");
            Add("total", "全局合计", "Total");
            Add("platforms_count", "平台", "Decks");
            Add("help", "选择机型、配置与数量后点击「起飞」或选择目标平台执行「直接调拨 / 编队转场」；在下方起降作业表可直接中止、改降或返航。", "Select aircraft, loadout and quantity to Launch or Transfer; abort, divert or RTB flights directly in Flight Operations below.");

            // Platform & Aircraft Category Badges
            Add("kind_carrier", "航母", "CV");
            Add("kind_seaplane", "水机舰", "AV");
            Add("kind_airfield", "机场", "AB");
            Add("Seaplane", "水机", "Seaplane");
            Add("Land", "陆基", "Land");
            Add("Carrier", "舰载", "Carrier");
            Add("Unspecified", "通用", "General");

            // Task Phases
            Add("Preparing", "等待", "Waiting");
            Add("Launching", "起飞", "Launching");
            Add("Airborne", "在空", "Airborne");
            Add("Transferring", "转场", "Transit");
            Add("Recovering", "降落", "Landing");
            Add("Rearming", "补给", "Servicing");

            // Status / Decision / Lockout Reason Codes
            Add("OK", "命令已执行", "Order accepted");
            Add("INVALID_PRESET", "配置数据无效，请重新选择", "Invalid loadout preset");
            Add("SELECT_TARGET", "请先选择目标平台", "Select a destination platform first");
            Add("INVALID_COUNT", "请选择有效机型和数量", "Choose a valid aircraft and quantity");
            Add("INSUFFICIENT_READY_AIRCRAFT", "可用飞机数量不足", "Not enough ready aircraft");
            Add("INSUFFICIENT_CAPACITY", "目标平台机库空位不足（含预留）", "Insufficient hangar space (incl. reserved)");
            Add("TASK_NOT_FOUND", "编队已完成或未选中", "Flight not found or already settled");
            Add("ALREADY_AIRBORNE", "已离开待起飞队列，无法中止", "Already airborne; cannot abort launch");
            Add("NOT_AIRBORNE", "编队尚未升空或正在着陆", "Flight is not airborne");
            Add("SAME_PLATFORM", "来源与目标平台相同", "Source and destination are identical");
            Add("SAME_ROUTE", "该编队已在飞往此平台", "Already bound for that platform");
            Add("SOURCE_NOT_FOUND", "出发平台已不可用", "Origin platform unavailable");
            Add("TARGET_NOT_FOUND", "目标平台已不可用，请改降其他平台", "Target unavailable; divert to alternate");
            Add("PLATFORM_NOT_OPERATIONAL", "目标平台已失效", "Target platform inoperable");
            Add("DECK_BUSY", "甲板正忙或冷却中，排队等待", "Flight deck busy or cooling down");
            Add("LAUNCH_BLOCKED", "禁止起飞", "Launch blocked");
            Add("RECOVERY_BLOCKED", "禁止降落", "Recovery blocked");
            Add("AIRCRAFT_BLACKLISTED", "该平台黑名单禁止接收此机型", "Aircraft type blacklisted on target");
            Add("CATEGORY_NOT_ALLOWED", "机型类别与平台不兼容", "Aircraft category not allowed");
            Add("NO_RECALLABLE_FLIGHTS", "当前平台没有需要召回的在空编队", "No airborne flights to recall");
            Add("NOT_NEAR", "超出近距交互范围，请改用编队转场", "Too far for direct transfer");

            // AirOpsBlockReason Flags
            Add("AirfieldBombarded", "机场被轰炸压制", "Airfield suppressed");
            Add("ShipOnFire", "舰船起火", "Ship on fire");
            Add("SevereList", "舰体严重侧倾", "Severe list");
            Add("DeckDamaged", "飞行甲板受损", "Flight deck damaged");
            Add("PlatformDestroyed", "平台已损毁", "Platform destroyed");
            Add("Weather", "恶劣天气禁飞", "Weather lockout");
            Add("NightOps", "夜间禁飞", "Night lockout");
            Add("ManualOverride", "甲板已关闭", "Deck closed");
        }

        static void Add(string key, string cn, string en) { dictionary.Add(key, cn + "|" + en); }

        public static string T(string key)
        {
            if (key == null) return "";
            string pair;
            if (!dictionary.TryGetValue(key, out pair)) return key;
            int p = pair.IndexOf('|');
            return English ? pair.Substring(p + 1) : pair.Substring(0, p);
        }

        public static string KindTag(AirPlatformKind kind)
        {
            if (kind == AirPlatformKind.Carrier) return T("kind_carrier");
            if (kind == AirPlatformKind.SeaplaneShip) return T("kind_seaplane");
            if (kind == AirPlatformKind.Airfield) return T("kind_airfield");
            return "";
        }

        public static string Reason(string code)
        {
            if (string.IsNullOrEmpty(code)) return "";
            string[] parts = code.Replace(": ", ", ").Split(',');
            string result = "";
            for (int i = 0; i < parts.Length; i++)
            {
                string token = parts[i].Trim();
                if (token.Length == 0) continue;
                result += (result.Length == 0 ? "" : " · ") + T(token);
            }
            return result;
        }
    }
}
