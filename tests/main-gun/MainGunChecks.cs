using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace UnityEngine
{
    internal enum HideFlags { DontSave }
    internal class Object
    {
        internal HideFlags hideFlags;
        internal bool WasDestroyed;
        internal bool FailClone;
        internal static int Clones, Destroyed;
        public static T Instantiate<T>(T source) where T : Object
        {
            if (source.FailClone) throw new InvalidOperationException("Fixture clone failure");
            Clones++;
            return (T)source.MemberwiseClone();
        }
        public static void Destroy(Object obj) { obj.WasDestroyed = true; Destroyed++; }
    }
    internal struct Vector2 { internal static Vector2 zero { get { return new Vector2(); } } }
    internal enum TextClipping { Overflow, Clip }
    internal class Font { }
    internal class GUIStyle
    {
        internal static int Copies;
        internal bool wordWrap = true;
        internal Font font = new Font();
        internal int fontSize = 16;
        internal TextClipping clipping = TextClipping.Overflow;
        internal GUIStyle() { }
        internal GUIStyle(GUIStyle source)
        {
            Copies++;
            wordWrap = source.wordWrap; font = source.font; fontSize = source.fontSize; clipping = source.clipping;
        }
    }
    internal enum EventType { Layout, MouseDown, MouseUp, Used, Repaint }
    internal class Event { internal static readonly Event current = new Event(); internal EventType type; }
    internal static class GUI
    {
        internal static string Next;
        internal static string Focused;
        internal static void FocusControl(string name) { Focused = name; }
        internal static string GetNameOfFocusedControl() { return Focused; }
        internal static void SetNextControlName(string name) { Next = name; }
    }
    internal static class GUILayout
    {
        internal static readonly List<string> Trace = new List<string>();
        internal static readonly Dictionary<string, string> Inputs = new Dictionary<string, string>();
        internal static readonly Dictionary<string, string> Displayed = new Dictionary<string, string>();
        internal static readonly Dictionary<string, object[]> LabelOptions = new Dictionary<string, object[]>();
        // A stronger submission invariant than Unity's Used/dummy-rect special case. Require the
        // semantic tree through Used and the old-layout Repaint, including post-panel siblings.
        internal static string Press;
        private static readonly List<string> tree = new List<string>();
        private static int cursor, depth;
        internal static int Passes, UsedClicks;
        internal static void Start(EventType type, string press)
        {
            Event.current.type = type; Press = press; cursor = depth = 0;
            if (type == EventType.Layout) tree.Clear();
            Trace.Clear(); LabelOptions.Clear(); Displayed.Clear();
        }
        internal static void Node(string token)
        {
            if (Event.current.type == EventType.Layout) tree.Add(token);
            else if (cursor >= tree.Count || tree[cursor] != token)
                throw new InvalidOperationException("IMGUI " + Event.current.type + " cursor " + cursor
                    + " expected " + (cursor >= tree.Count ? "<end>" : tree[cursor]) + " but drew " + token);
            ++cursor;
        }
        internal static void End()
        {
            if (cursor != tree.Count || depth != 0) throw new InvalidOperationException("IMGUI group/end cursor mismatch");
            ++Passes;
        }
        internal static bool Button(string text, params object[] opts) { Node("Button"); Trace.Add(text);
            if (Event.current.type != EventType.MouseUp || Press != text) return false;
            Event.current.type = EventType.Used; ++UsedClicks; return true; }
        internal static void Label(string text, params object[] opts) { Node("Label"); Trace.Add(text); LabelOptions[text] = opts; }
        internal static Vector2 BeginScrollView(Vector2 v, params object[] opts) { Node("BeginScroll"); ++depth; return v; }
        internal static void EndScrollView() { Node("EndScroll"); --depth; }
        internal static void BeginHorizontal() { Node("BeginHorizontal"); ++depth; }
        internal static void EndHorizontal() { Node("EndHorizontal"); --depth; }
        internal static void FlexibleSpace() { Node("Flex"); }
        internal static object Width(float x) { return x; }
        internal static object MaxHeight(float x) { return x; }
        internal static object ExpandWidth(bool yes) { return yes; }
        internal static string TextField(string text, int limit, params object[] opts)
        {
            Node("TextField:" + GUI.Next); Trace.Add("input:" + GUI.Next);
            Displayed[GUI.Next] = text;
            string answer;
            return Inputs.TryGetValue(GUI.Next, out answer) ? answer : text;
        }
    }
}
namespace BepInEx.Configuration
{
    public class ConfigFile
    {
        public bool SaveOnConfigSet;
        public ConfigEntry<T> Bind<T>(string section, string name, T value, string description)
        { return new ConfigEntry<T> { ConfigFile = this, Value = value }; }
        public void Save() { }
    }
    public class ConfigEntry<T> { public ConfigFile ConfigFile; public T Value; }
}
namespace HarmonyLib
{
    internal static class AccessTools
    {
        internal static MethodInfo Method(Type owner, string name, Type[] args)
        { return owner.GetMethod(name, BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, args, null); }
    }
    internal class HarmonyMethod
    {
        internal MethodInfo Method;
        internal HarmonyMethod(Type type, string name) { Method = type.GetMethod(name, BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic); }
    }
    internal class Harmony
    {
        internal static readonly Dictionary<string, MethodInfo> Prefixes = new Dictionary<string, MethodInfo>();
        internal static string Fail;
        internal Harmony(string key) { }
        internal static readonly Dictionary<MethodInfo, MethodInfo> Posts = new Dictionary<MethodInfo, MethodInfo>();
        internal void Patch(MethodInfo target, HarmonyMethod prefix = null, HarmonyMethod postfix = null)
        {
            if (target.Name == Fail) throw new InvalidOperationException("Fixture Harmony failure");
            if (postfix != null) Posts.Add(target, postfix.Method);
            if (prefix != null) Prefixes.Add(target.Name, prefix.Method);
        }
        internal void UnpatchSelf() { Prefixes.Clear(); Posts.Clear(); }
        internal static void Simulate(string method) { Prefixes[method].Invoke(null, new object[0]); }
    }
}
internal enum Faction { Player, Enemy, Neutral }
internal enum WeaponType { Primary, Secondary, Torpedo, AAA }
internal enum AmmoType { Shell, Torpedo }
internal class EngagementManager
{
    public void ClearEngagementScene() { }
    public void InitialiseEngagement(string missionPath, bool loadFromFile, bool switchSides) { }
}
internal class EngagementData { public void LoadCombat(string filepath) { } }
internal enum Difficulty { Reload }
internal static class Utilities {
    public static float DifficultyAmount = 1f;
    public static float GetDifficultyModifier(Difficulty kind, Faction faction) { return DifficultyAmount; }
    public static void ReloadMain() { }
}
internal sealed class Node { public bool activeSelf = true; public Node gameObject { get { return this; } } }
internal sealed class Picture {
    private float fill;
    internal float fillAmount { get { return fill; } set { fill = Math.Max(0f, Math.Min(1f, value)); } }
}
internal class CombatInterface
{
    public Node[] tabs = {new Node(),new Node(),new Node(),new Node()};
    public Node[] weaponMountToggles = {new Node(),new Node()};
    public Picture[] mountReloadBars = {new Picture(),new Picture()};
    public Unit currentUnit;
    public int currentWeaponIndex;
    // Simulates the stock UI first; invoke the actual registered plugin postfix afterwards.
    public void UpdateReloadBars()
    {
        if (tabs[3].activeSelf && weaponMountToggles[0].activeSelf) {
            var head = (WeaponMount)currentUnit.weapons[currentWeaponIndex];
            float scale = head.mountData.reloadTime;
            if (head is WeaponMountLinked) {
                for(int i=0; i<weaponMountToggles.Length && currentWeaponIndex+i<currentUnit.weapons.Count; ++i)
                    if(weaponMountToggles[i].activeSelf)
                        mountReloadBars[i].fillAmount = 1f-((WeaponMount)currentUnit.weapons[currentWeaponIndex+i]).actionTimers.Max()/scale;
            } else for(int i=0;i<head.actionTimers.Length;++i) mountReloadBars[i].fillAmount=1f-head.actionTimers[i]/scale;
        }
        Harmony.Posts[typeof(CombatInterface).GetMethod("UpdateReloadBars")].Invoke(null,new object[]{this});
    }
}
internal sealed class PauseMenuFixture
{
    internal bool CombatVisible = true;
    internal void Escape() { CombatVisible = false; }
    internal void Resume() { CombatVisible = true; }
}
internal class UnitData { internal string unitName; }
internal class Unit
{
    internal int Id;
    internal Faction faction;
    internal bool isDestroyed;
    internal object unitSea = new object();
    internal string unitInstanceName;
    internal UnitData unitData;
    internal readonly List<Weapon> weapons = new List<Weapon>();
}
internal class Weapon
{
    public T GetComponent<T>() where T:class { return this as T; }
    internal Unit parentUnit;
    internal WeaponType weaponType;
    internal AmmoType ammoType;
}
internal class WeaponMount : Weapon
{
    internal object[] baseTransforms = new object[2];
    internal float[] actionTimers = new float[0];
    public void UpdateMounts(float duration, int index) { ReloadHudFixture.TickCallback(this,typeof(WeaponMount)); }
    internal string weaponMountReference;
    internal MountData mountData;
    internal float actionTimer = 6f, fireTimer = 9f;
    internal int ammoRemaining = 179;
    internal readonly object QueuedSalvo = new object();
}
internal class WeaponMountLinked : WeaponMount {
}
internal static class ReloadHudFixture {
    internal static void TickCallback(WeaponMount m,Type where) {
        Harmony.Posts[where.GetMethod("UpdateMounts")].Invoke(null,new object[]{m});
    }
    internal static void Tick(WeaponMount m) {
        m.UpdateMounts(1f,0);
    }
}
internal class WeaponAAA : Weapon { }
internal class MountData : UnityEngine.Object
{
    internal float timeBetweenFiring;
    internal float reloadTime;
    internal float delayBetweenSpawn = 0.15f;
    internal float damage = 14f;
    internal readonly object fireEffect = new object();
    internal string mountID, mountName;
}
namespace WotsTrainer109A
{
    public static class TrainerPlugin
    {
        internal static readonly List<Exception> Errors = new List<Exception>();
        internal static void Report(Exception error) { Errors.Add(error); }
    }
    internal static class LegacyTools
    {
        internal static bool IsPlayer(Unit unit) { return unit != null && !unit.isDestroyed && unit.faction == Faction.Player; }
    }
    internal static class UnitBoosts
    {
        internal static bool WeaponEnhancementActive = false;
        internal static int LegacyClears;
        internal static void ClearAll() { LegacyClears++; WeaponEnhancementActive = false; }
    }
    internal sealed class TrainerPanel
    {
        internal readonly GUIStyle Muted = new GUIStyle(), Dropdown = new GUIStyle(), Heading = new GUIStyle(), Primary = new GUIStyle();
        internal readonly int Row = 44;
    }
    internal static class MainGunChecks
    {
        private static int count;
        private static void Check(bool test, string message)
        {
            if (!test) throw new InvalidOperationException(message);
            count++;
        }
        private static Unit Ship(string name, Faction side, bool sea = true)
        { return new Unit { unitInstanceName = name, unitData = new UnitData { unitName = "fallback" }, faction = side, unitSea = sea ? new object() : null, Id = name.Length }; }
        private static MountData Data(string name, float interval, float reload)
        {
            var data = new MountData { mountID = name, mountName = name, timeBetweenFiring = interval };
            data.reloadTime = reload;
            return data;
        }
        private static WeaponMount Gun(Unit owner, MountData data, WeaponType type = WeaponType.Primary,
            AmmoType ammo = AmmoType.Shell, bool linked = false)
        {
            var gun = linked ? new WeaponMountLinked() : new WeaponMount();
            gun.parentUnit = owner; gun.mountData = data; gun.weaponType = type; gun.ammoType = ammo; gun.weaponMountReference = data.mountID;
            owner.weapons.Add(gun); return gun;
        }
        private static readonly TrainerPanel skin = new TrainerPanel();

        private static void Pass(MainGunReloadPanel panel, List<Unit> selection, EventType type, string press = null)
        {
            GUILayout.Start(type, press);
            GUILayout.Button("[boost before]");
            panel.Draw(selection, skin);
            GUILayout.Node("following siblings");
            GUILayout.Button("[mobility]"); GUILayout.Button("[sensor]"); GUILayout.Button("[sink]");
            GUILayout.End();
        }

        private static void Draw(MainGunReloadPanel panel, List<Unit> selection, string press = null)
        {
            Pass(panel, selection, EventType.Layout);
            if (press != null)
            {
                Pass(panel, selection, EventType.MouseDown);
                Pass(panel, selection, EventType.MouseUp, press);
                Pass(panel, selection, EventType.Repaint); // same tree even with no intervening Layout
                Pass(panel, selection, EventType.Layout); // now publish the new structure
            }
            Pass(panel, selection, EventType.Repaint);
        }

        private static void HiddenFrame(PauseMenuFixture pause)
        {
            if (!pause.CombatVisible) UnitBoosts.ClearAll(); // Legacy UI visibility still clears only its own boosts.
            MainGunReload.Sweep();
        }

        private static bool Readout(string text, int size)
        {
            object[] options;
            return GUILayout.LabelOptions.TryGetValue(text, out options) && options.OfType<GUIStyle>().Any(
                style => !style.wordWrap && style.fontSize == size) && !options.OfType<float>().Any();
        }
        private static bool Near(float a, float b) { return Math.Abs(a-b)<0.0001f; }
        private static void HudChecks()
        {
            TrainerLocale.SetLanguage("en");
            MainGunReload.ResetBattle();
            var a=Ship("HUD ship",Faction.Player); var b=Ship("Other ship",Faction.Player);
            var x=Gun(a,Data("first",30f,30f));
            var y=Gun(b,Data("other",30f,30f));
            x.actionTimers=new[]{18f,0f}; y.actionTimers=new[]{18f};
            var ui=new CombatInterface{currentUnit=a, currentWeaponIndex=0};
            var panel=new MainGunReloadPanel(); var sel=new List<Unit>{a};
            const float factor=1f;
            const string field="TrainerTextMainGunReload0magazine";
            Utilities.DifficultyAmount=factor;
            float old=30f*factor;
            Draw(panel,sel,"\u25b8 Main-gun reload time");
            // Use the label actually rendered (not a hardcoded fold arrow).
            if (!GUILayout.Trace.Any(t=>t.StartsWith("input:"))) {
                string fold=GUILayout.Trace.First(t=>t.Contains("Main-gun reload time"));
                Draw(panel,sel,fold);
            }
            ui.UpdateReloadBars(); float start=ui.mountReloadBars[0].fillAmount;
            Check(Near(start,1-18f/old), "Stock fraction/difficulty fixture");
            GUILayout.Inputs[field]="10"; Draw(panel,sel,"Turn on"); GUILayout.Inputs.Clear();
            Check(MainGunReload.Active,"HUD check did not reach trainer enable button");
            ui.UpdateReloadBars();
            Check(Near(ui.mountReloadBars[0].fillAmount,start) && x.actionTimers[0]==18f && x.actionTimers[1]==0,"Shortening reset or hid the current cycle");
            x.actionTimers[0]=13f; ReloadHudFixture.Tick(x); ui.UpdateReloadBars();
            Check(Near(ui.mountReloadBars[0].fillAmount,1-13f/old),"Held scale stopped or used wall clock");
            x.actionTimers[1]=7f; ReloadHudFixture.Tick(x); ui.UpdateReloadBars();
            Check(Near(ui.mountReloadBars[1].fillAmount,1-7f/(10f*factor)),"A previously idle slot did not start on the new scale");
            ui.currentUnit=b; ui.UpdateReloadBars();
            Check(Near(ui.mountReloadBars[0].fillAmount,1-18f/old),"Other ship inherited held scale");
            ui.currentUnit=a;
            Draw(panel,sel,"Turn off"); ui.UpdateReloadBars();
            Check(Near(ui.mountReloadBars[0].fillAmount,1-13f/old) && Near(ui.mountReloadBars[1].fillAmount,1-7f/(10f*factor)),
                "Disable did not keep the two cycles' independent denominators");
            GUILayout.Inputs[field]="60"; Draw(panel,sel,"Turn on"); GUILayout.Inputs.Clear(); ui.UpdateReloadBars();
            Check(MainGunReload.Active && Near(ui.mountReloadBars[0].fillAmount,1-13f/old) && Near(ui.mountReloadBars[1].fillAmount,1-7f/(10f*factor)),"Second toggle overwrote a live snapshot");
            ui.tabs[3].activeSelf=false; ui.mountReloadBars[0].fillAmount=.321f;
            ui.UpdateReloadBars(); Check(Near(ui.mountReloadBars[0].fillAmount,.321f),"Hidden tab touched by postfix");
            ui.currentUnit=b;
            x.actionTimers[0]=0; ReloadHudFixture.Tick(x);
            x.actionTimers[0]=56f; ReloadHudFixture.Tick(x); // new cycle while another ship is selected
            ui.currentUnit=a; ui.tabs[3].activeSelf=true; ui.UpdateReloadBars();
            Check(Near(ui.mountReloadBars[0].fillAmount,1-56f/(60f*factor)) && Near(ui.mountReloadBars[1].fillAmount,1-7f/(10f*factor)), "Hidden cross-cycle leaked into the next shot");
            MainGunReload.Disable(); // same GamePatches.SaveCombat/ExportWorldData prefix; no counter writes
            ui.UpdateReloadBars(); Check(Near(ui.mountReloadBars[0].fillAmount,1-56f/(60f*factor)) && x.actionTimers[0]==56f,"Save cleanup changed countdown/current display");
            x.actionTimers=new[]{6f};
            ui.UpdateReloadBars(); Check(Near(ui.mountReloadBars[0].fillAmount,1-6f/old),"Replaced native timer array used old cycle");
            Harmony.Simulate("LoadCombat");
            // Linked HUD measures the largest raw remaining on each member, but divides by HEAD scale.
            a=Ship("Linked",Faction.Player);sel=new List<Unit>{a};
            var head=Gun(a,Data("head",30,30),linked:true);
            var member=Gun(a,Data("member",99,99),linked:true);
            head.actionTimers=new[]{2f,9f};member.actionTimers=new[]{6f,15f};
            ui.currentUnit=a;
            var d=MainGunReload.Inspect(a);
            d.Groups[0].ReloadText="10";
            Check(MainGunReload.Enable(d,sel)==MainGunReload.Result.Enabled,"Linked setup");
            ui.UpdateReloadBars(); Check(Near(ui.mountReloadBars[0].fillAmount,1-9f/old) && Near(ui.mountReloadBars[1].fillAmount,1-15f/old),"Linked HUD used member scale or wrong timer");
            ui.weaponMountToggles[1].activeSelf=false; ui.mountReloadBars[1].fillAmount=.12f;
            ui.UpdateReloadBars(); Check(Near(ui.mountReloadBars[1].fillAmount,.12f),"Hidden linked row overwritten");
            member.actionTimers[1]=0;ReloadHudFixture.Tick(member);member.actionTimers[1]=8f;ReloadHudFixture.Tick(member);
            ui.weaponMountToggles[1].activeSelf=true;ui.UpdateReloadBars();
            Check(Near(ui.mountReloadBars[1].fillAmount,1-8f/(10f*factor)),"Linked fresh dominant slot incorrectly held");
            member.actionTimers[1]=3f;ReloadHudFixture.Tick(member);ui.UpdateReloadBars();
            Check(Near(ui.mountReloadBars[1].fillAmount,1-6f/old),"Linked max changed slots but no old-scale lookup");
            Harmony.Simulate("ClearEngagementScene");
            head.mountData=Data("reused",12,12);ui.UpdateReloadBars();
            Check(Near(ui.mountReloadBars[0].fillAmount,1-9f/(12f*factor)),"Battle exit left UI snapshots");
            // For a load, even the same live object reused with different native data must no longer be held.
            var d2=MainGunReload.Inspect(a);
            d2.Groups[0].ReloadText="5";
            Check(MainGunReload.Enable(d2,sel)==MainGunReload.Result.Enabled,"Reload test setup");
            Harmony.Simulate("LoadCombat");head.mountData=Data("reused again",50,50);ui.UpdateReloadBars();
            Check(Near(ui.mountReloadBars[0].fillAmount,1-9f/(50f*factor)), "Load retained previous ship's display");
        }

        private static void LayoutAndSinkChecks()
        {
            MainGunReload.ResetBattle(); TrainerLocale.SetLanguage("en");
            var uiPanel = new MainGunReloadPanel();
            var a = Ship("A", Faction.Player); var b = Ship("Other", Faction.Player);
            for (int i=0; i<3; i++) Gun(a, Data("group" + i, 30f, 30f)); // activates scroll group
            Gun(b, Data("solo", 30, 30));
            var sa=new List<Unit>{a}; var sb=new List<Unit>{b};
            const string field="TrainerTextMainGunReload0interval";
            // Exercise an Apply failure and a refresh of a stale same-owner draft through the real button.
            var notices=new MainGunReloadPanel();
            Draw(notices, sb, "▸ Main-gun reload time");
            var model=((WeaponMount)b.weapons[0]).mountData;
            model.FailClone=true; GUILayout.Inputs[field]="6";
            Draw(notices,sb,"Turn on"); GUILayout.Inputs.Clear(); model.FailClone=false;
            Check(!MainGunReload.Active && GUILayout.Trace.Contains(TrainerLocale.T("combat.main_reload.failed")),
                "Failed notice not published by next Layout");
            model.timeBetweenFiring=24; Draw(notices,sb,"Turn on");
            Check(!MainGunReload.Active && GUILayout.Trace.Contains(TrainerLocale.T("combat.main_reload.stale")) &&
                GUILayout.Trace.Contains("Original: 24 s"),"Stale notice/refresh not published after failed apply");
            model.timeBetweenFiring=30;
            int clicks=GUILayout.UsedClicks;
            Draw(uiPanel, sa, "▸ Main-gun reload time");
            GUI.Focused=field; Pass(uiPanel, sa, EventType.Layout);
            Pass(uiPanel, sb, EventType.MouseUp, "Turn on"); // live selection must reject stale draft
            Pass(uiPanel, sb, EventType.Repaint);
            Check(!MainGunReload.Active && GUILayout.Trace.Any(v=>v.Contains("group2")), "Selection changed the pre-layout tree or hit the wrong ship");
            Draw(uiPanel,sb);
            Check(GUI.Focused==null && !GUILayout.Trace.Any(v=>v.Contains("group2")), "Switch did not release old module input focus or old scroll rows");
            GUI.Focused="TrainerTextOtherTab"; Draw(uiPanel,sa);
            Check(GUI.Focused=="TrainerTextOtherTab","Selection change stole another module's keyboard focus");
            Draw(uiPanel,sa,"Turn on"); // no edits: NoChange adds a label only at the next Layout
            string noChange=TrainerLocale.T("combat.main_reload.nochange");
            Check(GUILayout.Trace.Contains(noChange),"NoChange notice missing after Layout");
            Draw(uiPanel,sa,"▾ Main-gun reload time");
            Check(!GUILayout.Trace.Contains(noChange) && !GUILayout.Trace.Any(v=>v.StartsWith("input:")), "Closing editor retained control groups");
            Draw(uiPanel, sa, "▸ Main-gun reload time");
            Pass(uiPanel, sa, EventType.Layout);
            UnitBoosts.WeaponEnhancementActive=true;
            Pass(uiPanel, sa, EventType.MouseUp, "Turn on"); Pass(uiPanel, sa, EventType.Repaint);
            Check(!MainGunReload.Active && GUILayout.Trace.Any(v=>v.StartsWith("input:")), "Concurrent boost changed old layout or activated wrong edit");
            Draw(uiPanel,sa); Check(!GUILayout.Trace.Any(v=>v.StartsWith("input:")), "New Layout didn't see boost lock");
            UnitBoosts.WeaponEnhancementActive=false;
            Draw(uiPanel,sa); Pass(uiPanel,sa,EventType.Layout);
            Harmony.Simulate("LoadCombat");
            Pass(uiPanel,sa,EventType.MouseUp,"Turn on"); Pass(uiPanel,sa,EventType.Repaint);
            Check(!MainGunReload.Active,"Stale pre-load editable tree acted across real battle boundary");
            Draw(uiPanel,sa); Check(!GUILayout.Trace.Any(v=>v.StartsWith("input:")), "New Layout not folded after battle boundary");
            Check(GUILayout.UsedClicks-clicks>=7,"Focus/layout scenarios did not actually click the buttons");

            // B starts its current cycle on an edited scale, disables; A is edited and sinks.
            var stock=b.weapons[0] as WeaponMount; stock.actionTimers=new[]{0f};
            var bd=MainGunReload.Inspect(b); var ad=MainGunReload.Inspect(a);
            bd.Groups[0].ReloadText="12"; ad.Groups[0].ReloadText="9";
            const float k=1f;
            Check(MainGunReload.Enable(bd,sb)==MainGunReload.Result.Enabled,"B setup failed");
            stock.actionTimers[0]=8f; MainGunReload.Disable();
            var bars=new CombatInterface{currentUnit=b,currentWeaponIndex=0}; bars.UpdateReloadBars();
            Check(Near(bars.mountReloadBars[0].fillAmount,1-8f/(12f*k)),"B held scale setup failed");
            Check(MainGunReload.Enable(ad,sa)==MainGunReload.Result.Enabled,"A setup failed");
            a.isDestroyed=true; MainGunReload.Sweep(); bars.UpdateReloadBars();
            Check(!MainGunReload.Active && stock.actionTimers[0]==8f && Near(bars.mountReloadBars[0].fillAmount,1-8f/(12f*k)), "A sinking erased B's ongoing cycle or changed its timer");
            MainGunReload.ResetBattle(); bars.UpdateReloadBars();
            Check(Near(bars.mountReloadBars[0].fillAmount,1-8f/(30f*k)), "True exit didn't clear B's held scale");
            Console.WriteLine("IMGUI structural passes: "+GUILayout.Passes+"; MouseUp -> Used button actions: "+GUILayout.UsedClicks);
        }

        private static int Main(string[] args)
        {
            if (args.Length == 0)
            {
                try { Run(); return 0; }
                catch (Exception e) { Console.Error.WriteLine(e.ToString()); return 1; }
            }
            if (args.Length != 1 || args[0] != "--expect-rc6-fold-mismatch") return 2;
            try { Run(); }
            catch (InvalidOperationException e) when (e.Message == "IMGUI Used cursor 2 expected following siblings but drew Label")
            {
                Console.WriteLine("Observed RC6 fold mismatch: " + e.Message);
                return 0;
            }
            catch (Exception e) { Console.Error.WriteLine(e.ToString()); return 1; }
            Console.Error.WriteLine("Negative control failed: RC6 did not expose the fold mismatch.");
            return 1;
        }
        private static void Run()
        {
            Harmony.Fail = "ReloadMain";
            MainGunReload.Install("fixture");
            Check(!MainGunReload.Ready && Harmony.Prefixes.Count == 0 && TrainerPlugin.Errors.Count == 1, "Partial hook install not rolled back");
            Harmony.Fail = null;
            MainGunReload.Install("fixture");
            Check(MainGunReload.Ready && Harmony.Prefixes.Count == 4 &&
                new[] { "LoadCombat", "ClearEngagementScene", "InitialiseEngagement", "ReloadMain" }.All(Harmony.Prefixes.ContainsKey),
                "Missing a true battle transition or hooked transient pause");

            var player = Ship("Selected", Faction.Player);
            var friend = Ship("Identical friend", Faction.Player);
            var enemy = Ship("Enemy", Faction.Enemy);
            var air = Ship("Aircraft", Faction.Player, false);
            var unarmed = Ship("Unarmed", Faction.Player);
            var stock = Data("Example main", 12f, 24f);
            var zero = Data("No long load", 8f, 0f);
            var main = Gun(player, stock);
            var linked = Gun(player, stock, linked: true);
            player.weapons.Add(linked); // Duplicate references must not take a second clone.
            var noLong = Gun(player, zero);
            var secondary = Gun(player, stock, WeaponType.Secondary);
            var torpedo = Gun(player, stock, WeaponType.Torpedo, AmmoType.Torpedo);
            var wrongAmmo = Gun(player, stock, WeaponType.Primary, AmmoType.Torpedo);
            var aaa = new WeaponAAA { parentUnit = player, weaponType = WeaponType.AAA, ammoType = AmmoType.Shell };
            player.weapons.Add(aaa);
            var sameShipOther = Gun(friend, stock);
            var opposing = Gun(enemy, stock);
            player.weapons.Add(opposing); // Some malformed lists can contain non-owned components.

            var chosen = new List<Unit> { player };
            var many = new List<Unit> { player, friend };
            var draft = MainGunReload.Inspect(player);
            Check(MainGunReload.SelectedShip(chosen) == player && MainGunReload.SelectedShip(many) == null, "Single/multi selection");
            Check(MainGunReload.SelectedShip(new List<Unit> { enemy }) == null && MainGunReload.Inspect(air) == null, "Enemy or aircraft accepted");
            Check(MainGunReload.Inspect(unarmed).Groups.Count == 0, "Unarmed unit got an editable gun");
            Check(draft.Groups.Count == 2 && draft.Groups[0].Mounts.SequenceEqual(new[] { main, linked }) &&
                draft.Groups[1].Mounts.SequenceEqual(new[] { noLong }), "Mount/shell/owner filtering or linked dedup broken");
            Check(draft.Groups[0].Reload == 24f && draft.Groups[1].Reload == 0f, "Extended long reload compatibility");
            Check(MainGunReload.Enable(draft, chosen) == MainGunReload.Result.NoChange, "Blank fields must not activate");
            draft.Groups[0].IntervalText = "5.5";
            draft.Groups[1].IntervalText = "bad";
            Check(MainGunReload.Enable(draft, chosen) == MainGunReload.Result.Invalid && ReferenceEquals(main.mountData, stock), "Validation must be atomic");
            draft.Groups[1].IntervalText = "";
            draft.Groups[1].ReloadText = "7";
            Check(MainGunReload.Enable(draft, chosen) == MainGunReload.Result.Invalid, "Created a nonexistent long reload");
            draft.Groups[1].ReloadText = "";
            draft.Groups[0].ReloadText = "19";
            UnitBoosts.WeaponEnhancementActive = true;
            Check(MainGunReload.Enable(draft, chosen) == MainGunReload.Result.Blocked && ReferenceEquals(main.mountData, stock), "Weapon enhancement must block globally");
            UnitBoosts.WeaponEnhancementActive = false;
            Check(MainGunReload.Enable(draft, many) == MainGunReload.Result.Stale, "Multiselection accepted at click time");
            Check(MainGunReload.Enable(draft, new List<Unit> { friend }) == MainGunReload.Result.Stale, "Selection switched since inspection");
            stock.timeBetweenFiring = 13;
            Check(MainGunReload.Enable(draft, chosen) == MainGunReload.Result.Stale, "Stale mount baseline accepted");
            stock.timeBetweenFiring = 12;
            var pending = main.QueuedSalvo;
            Check(MainGunReload.Enable(draft, chosen) == MainGunReload.Result.Enabled, "Failed valid override");
            Check(MainGunReload.Active && MainGunReload.ActiveDraft.Owner == player, "Active scope");
            Check(main.mountData.timeBetweenFiring == 5.5f && linked.mountData.timeBetweenFiring == 5.5f &&
                !ReferenceEquals(main.mountData, linked.mountData), "Per-component clones");
            Check(main.mountData.reloadTime == 19f && linked.mountData.reloadTime == 19f, "Extended long reload not applied");
            Check(stock.timeBetweenFiring == 12f && ReferenceEquals(noLong.mountData, zero) &&
                ReferenceEquals(secondary.mountData, stock) && ReferenceEquals(sameShipOther.mountData, stock) &&
                ReferenceEquals(opposing.mountData, stock) && ReferenceEquals(torpedo.mountData, stock) &&
                ReferenceEquals(wrongAmmo.mountData, stock), "Shared data or non-main scopes changed");
            Check(main.mountData.damage == 14f && main.mountData.delayBetweenSpawn == .15f &&
                main.mountData.fireEffect == stock.fireEffect && main.actionTimer == 6f && main.fireTimer == 9f &&
                main.QueuedSalvo == pending && main.ammoRemaining == 179, "Changed damage, current timer, ammo or queued salvo");
            Check(MainGunReload.Enable(draft, chosen) == MainGunReload.Result.Blocked, "Re-enable should not create clones");
            main.ammoRemaining -= 4;
            MainGunReload.Disable();
            Check(!MainGunReload.Active && ReferenceEquals(stock, main.mountData) && ReferenceEquals(stock, linked.mountData) &&
                main.ammoRemaining == 175 && main.actionTimer == 6f, "Disable did not restore the reference losslessly");
            MainGunReload.Disable();
            Check(UnityEngine.Object.Clones == UnityEngine.Object.Destroyed, "Clone leaked after repeated disable");

            var failing = new MountData { mountID = stock.mountID, mountName = stock.mountName, timeBetweenFiring = 12, FailClone = true };
            failing.reloadTime = 24;
            linked.mountData = failing;
            int oldErrors = TrainerPlugin.Errors.Count;
            Check(MainGunReload.Enable(draft, chosen) == MainGunReload.Result.Failed && !MainGunReload.Active &&
                ReferenceEquals(main.mountData, stock) && ReferenceEquals(linked.mountData, failing) &&
                TrainerPlugin.Errors.Count == oldErrors + 1 && UnityEngine.Object.Clones == UnityEngine.Object.Destroyed,
                "Failed second clone did not roll back first mount transaction");
            linked.mountData = stock;

            for (int i = 0; i < 3; i++)
            {
                Check(MainGunReload.Enable(draft, chosen) == MainGunReload.Result.Enabled, "Reactivation failed");
                MainGunReload.Disable();
                Check(main.mountData == stock && main.ammoRemaining == 175, "Repeated toggles drifted");
            }
            Check(MainGunReload.Enable(draft, chosen) == MainGunReload.Result.Enabled, "Activate before foreign change");
            var other = Data("Another plugin", 33, 44);
            main.mountData = other;
            MainGunReload.Disable();
            Check(ReferenceEquals(main.mountData, other), "Overwrote third-party replacement on restore");
            main.mountData = stock;

            Check(MainGunReload.Enable(draft, chosen) == MainGunReload.Result.Enabled, "Activate before loads");
            int epoch = MainGunReload.BattleEpoch;
            Harmony.Simulate("LoadCombat");
            Check(!MainGunReload.Active && MainGunReload.BattleEpoch > epoch && main.mountData == stock, "Load hook did not restore");
            Check(MainGunReload.Enable(draft, chosen) == MainGunReload.Result.Enabled, "Activate before exit");
            epoch = MainGunReload.BattleEpoch;
            Harmony.Simulate("ClearEngagementScene");
            Check(!MainGunReload.Active && MainGunReload.BattleEpoch > epoch && main.mountData == stock, "Exit hook did not restore");
            foreach (string boundary in new[] { "InitialiseEngagement", "ReloadMain" })
            {
                Check(MainGunReload.Enable(draft, chosen) == MainGunReload.Result.Enabled, "Enable before " + boundary);
                epoch = MainGunReload.BattleEpoch;
                Harmony.Simulate(boundary);
                Check(!MainGunReload.Active && MainGunReload.BattleEpoch > epoch && main.mountData == stock, boundary + " did not restore");
            }
            Check(MainGunReload.Enable(draft, chosen) == MainGunReload.Result.Enabled, "Activate before sinking");
            player.isDestroyed = true;
            MainGunReload.Sweep();
            Check(!MainGunReload.Active && main.mountData == stock, "Destroyed owner kept edits or lock");
            player.isDestroyed = false;
            Check(UnityEngine.Object.Clones == UnityEngine.Object.Destroyed, "Clones leaked during lifecycle resets");

            float seconds;
            foreach (string input in new[] { "NaN", "Infinity", "-Inf", "0", "-0.1", "0.09", "600.1", "1e3", "10..02", "1,2,3", "汉字", "1,024.00" })
                Check(!MainGunReload.TrySeconds(input, 33, out seconds), "Bad seconds accepted: " + input);
            Check(MainGunReload.TrySeconds("1,2", 33, out seconds) && seconds == 1.2f, "Decimal comma");
            Check(MainGunReload.TrySeconds("0.1", 33, out seconds) && seconds == 0.1f, "Min seconds");
            Check(MainGunReload.TrySeconds("600", 33, out seconds) && seconds == 600f, "Max seconds");
            Check(MainGunReload.TrySeconds("  ", 33, out seconds) && seconds == 33f, "Blank baseline");
            Check(!MainGunReload.TryIntervalSeconds("0.06", 12f, out seconds) &&
                !MainGunReload.TrySeconds("0.06", .6f, out seconds), "Ordinary intervals or long reloads were loosened");
            Check(!MainGunReload.TryIntervalSeconds("0.05999", .06f, out seconds) &&
                !MainGunReload.TryIntervalSeconds("0.01", .06f, out seconds) &&
                !MainGunReload.TryIntervalSeconds("-1", .06f, out seconds) &&
                !MainGunReload.TryIntervalSeconds("NaN", .06f, out seconds) &&
                !MainGunReload.TryIntervalSeconds("Infinity", .06f, out seconds), "Fast interval accepted unsafe input");
            var rapid = Ship("Rapid", Faction.Player);
            var rapidData = Data("3in70Mark26", .06f, .6f);
            var rapidMount = Gun(rapid, rapidData);
            var rapidList = new List<Unit> { rapid };
            var rapidDraft = MainGunReload.Inspect(rapid);
            rapidDraft.Groups[0].IntervalText = "0.06";
            Check(MainGunReload.TryIntervalSeconds("0.06", .06f, out seconds) && seconds == .06f, "Native fast interval cannot be explicitly retained");
            Check(MainGunReload.Enable(rapidDraft, rapidList) == MainGunReload.Result.NoChange, "Unchanged fast input should not be invalid");
            rapidDraft.Groups[0].ReloadText = "0.5";
            Check(MainGunReload.Enable(rapidDraft, rapidList) == MainGunReload.Result.Enabled &&
                rapidMount.mountData.timeBetweenFiring == .06f && rapidMount.mountData.reloadTime == .5f,
                "Explicit native 0.06 blocked a valid long-reload edit");
            MainGunReload.Disable();
            Check(rapidMount.mountData == rapidData, "Fast mount rollback");

            TrainerLocale.BindConfig(new ConfigFile());
            const string key = "combat.main_reload.title";
            Check(TrainerLocale.T(key) == "主炮装填时间" && TrainerLocale.T("combat.main_reload.magazine") == "装填时间" &&
                TrainerLocale.T("combat.main_reload.interval") == "开火间隔", "Chinese wording wrong");
            TrainerLocale.SetLanguage("en");
            Check(TrainerLocale.T(key) == "Main-gun reload time" && TrainerLocale.T("combat.main_reload.magazine") == "Reload time" &&
                TrainerLocale.T("combat.main_reload.interval") == "Firing interval", "English wording wrong");
            foreach (string lang in new[] { "de", "es", "fr", "ja", "ko", "ru" })
            {
                TrainerLocale.SetLanguage(lang);
                Check(TrainerLocale.CurrentCode == lang && TrainerLocale.T(key) == "Main-gun reload time", "English fallback: " + lang);
            }

            var panel = new MainGunReloadPanel();
            Draw(panel, chosen);
            Check(!GUILayout.Trace.Any(s => s.StartsWith("input:")), "Fold not initially closed");
            Draw(panel, many, "▸ Main-gun reload time");
            Check(GUILayout.Trace.Contains("Select exactly one friendly ship.") && !GUILayout.Trace.Any(s => s.StartsWith("input:")),
                "Multi selected panel exposes fields");
            UnitBoosts.WeaponEnhancementActive = true;
            Draw(panel, chosen);
            Check(GUILayout.Trace.Any(s => s.StartsWith("Turn off Fire rate + ammo")), "Mutual exclusion hint missing");
            UnitBoosts.WeaponEnhancementActive = false;
            Draw(panel, chosen);
            Check(GUILayout.Trace.Contains("Original: 12 s") && GUILayout.Trace.Contains("input:TrainerTextMainGunReload0interval"), "Original or input missing");
            Check(GUILayout.Trace.Any(line => line.EndsWith("(1 mount set)")) &&
                GUILayout.Trace.Any(line => line.EndsWith("(2 mount sets)")), "Group singular/plural not rendered");
            const string field = "TrainerTextMainGunReload0interval";
            GUILayout.Inputs[field] = "invalid";
            Draw(panel, chosen, "Turn on");
            Check(GUILayout.Trace.Any(line => line.StartsWith("Enter seconds in")), "UI did not report invalid input");
            GUILayout.Inputs.Clear();
            UnitBoosts.WeaponEnhancementActive = true;
            Draw(panel, chosen);
            UnitBoosts.WeaponEnhancementActive = false;
            Draw(panel, chosen);
            Check(!GUILayout.Trace.Any(line => line.StartsWith("Enter seconds in")) && GUILayout.Displayed[field] == "", "Old invalid notice/draft survived boost lock");
            GUILayout.Inputs[field] = "invalid";
            Draw(panel, chosen, "Turn on");
            GUILayout.Inputs.Clear();
            Draw(panel, new List<Unit> { friend });
            Check(!GUILayout.Trace.Any(line => line.StartsWith("Enter seconds in")), "Old invalid notice survived a direct selection change");
            Draw(panel, chosen);

            var pause = new PauseMenuFixture();
            GUILayout.Inputs[field] = "34.28";
            Draw(panel, chosen);
            GUILayout.Inputs.Clear();
            int beforePause = MainGunReload.BattleEpoch;
            int clears = UnitBoosts.LegacyClears;
            pause.Escape();
            HiddenFrame(pause);
            pause.Resume();
            Draw(panel, chosen);
            string typed;
            Check(MainGunReload.BattleEpoch == beforePause && UnitBoosts.LegacyClears == clears + 1 &&
                GUILayout.Displayed.TryGetValue(field, out typed) && typed == "34.28" && !MainGunReload.Active,
                "ESC/Resume discarded the expanded draft or changed legacy cleanup");

            // Cache survives ordinary GUI redraws, but refreshes with the panel's style/size.
            int copies = GUIStyle.Copies;
            Draw(panel, chosen);
            Check(GUIStyle.Copies == copies, "Style reallocated on redraw");
            skin.Muted.font = new Font();
            skin.Muted.fontSize = 21;
            Draw(panel, chosen);
            Check(GUIStyle.Copies == copies + 2 &&
                Readout("Original: 12 s", 21), "Style did not refresh for font/size change");

            foreach (var sample in new[] { new[] { "+5", "5" }, new[] { "00005.00", "5" }, new[] { "1,2", "1.2" } })
            {
                GUILayout.Inputs[field] = sample[0];
                Draw(panel, chosen, "Turn on");
                GUILayout.Inputs.Clear();
                Check(MainGunReload.Active, "Display fixture could not enable " + sample[0]);
                Draw(panel, chosen);
                Check(Readout("Set: " + sample[1] + " s", 21), "Set label wrapped, fixed its width or did not normalize " + sample[0]);
                Draw(panel, chosen, "Turn off");
            }

            GUILayout.Inputs[field] = "34.28";
            Draw(panel, chosen, "Turn on");
            GUILayout.Inputs.Clear();
            beforePause = MainGunReload.BattleEpoch;
            pause.Escape();
            HiddenFrame(pause);
            pause.Resume();
            TrainerLocale.SetLanguage("zh-CN");
            Draw(panel, chosen);
            Check(MainGunReload.Active && MainGunReload.BattleEpoch == beforePause &&
                Math.Abs(main.mountData.timeBetweenFiring - 34.28f) < 0.001f &&
                Readout("设定：34.28 秒", 21), "ESC/Resume lost active override or CJK no-wrap label");
            TrainerLocale.SetLanguage("en");
            MainGunReload.Disable(); // Same method invoked in GamePatches' verified save/export prefix.
            Draw(panel, chosen);
            Check(!MainGunReload.Active && main.mountData == stock &&
                GUILayout.Displayed.TryGetValue(field, out typed) && typed == "34.28", "Save cleanup did not restore or changed live draft");
            Harmony.Simulate("ClearEngagementScene");
            Draw(panel, chosen);
            Check(!GUILayout.Trace.Any(line => line.StartsWith("input:")), "True exit did not collapse the editor");
            Draw(panel, chosen, "▸ Main-gun reload time");
            Check(GUILayout.Displayed.TryGetValue(field, out typed) && typed == "", "True exit kept stale draft");
            Check(GUILayout.Trace.Contains("Original: 24 s") && GUILayout.Trace.Contains("input:TrainerTextMainGunReload0magazine") &&
                !GUILayout.Trace.Contains("input:TrainerTextMainGunReload1magazine"), "Extended should only show existing magazine resets");
            GUILayout.Inputs["TrainerTextMainGunReload0interval"] = "9";
            Draw(panel, chosen, "Turn on");
            GUILayout.Inputs.Clear();
            Check(main.mountData.timeBetweenFiring == 9f && MainGunReload.Active, "UI did not enable edit");
            Draw(panel, new List<Unit> { friend });
            Check(GUILayout.Trace.Any(s => s.StartsWith("Applies only to Selected")) && GUILayout.Trace.Contains("Set: 9 s") &&
                !GUILayout.Trace.Any(s => s.StartsWith("input:")) && sameShipOther.mountData == stock, "Active selection or presentation migrated");
            Draw(panel, new List<Unit> { friend }, "Turn off");
            Check(!MainGunReload.Active && main.mountData == stock && sameShipOther.mountData == stock, "UI did not disable edit");
            HudChecks();
            LayoutAndSinkChecks();
            MainGunReload.Uninstall();
            Check(!MainGunReload.Ready && Harmony.Prefixes.Count == 0, "Unload left active hooks");
            Check(Harmony.Posts.Count == 0, "Unload left UI observers");
            Console.WriteLine("PASS " + count + " behavior and UI-contract checks (stubbed Unity/Harmony).");
        }
    }
}
