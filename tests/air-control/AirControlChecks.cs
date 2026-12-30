// Copyright (C) 2026 TsukimiYM | GPL-3.0-only with Host Application Linking Exception (see LICENSE and LICENSE-EXCEPTION.md)
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.UI;
using WotsTrainer109A;
using static WotsTrainer109A.AirDropMath;
using static WotsTrainer109A.AirAltitudeSlider;

internal static class AirControlChecks
{
    private static int passed;
    private static readonly float[] Six = { 0, 4, -8, 12, -4, 8 };
    private static readonly float[] Two = { 0, 4 };
    private static readonly float[] One = { 0 };

    private static void Check(bool ok, string name)
    {
        if (!ok) throw new InvalidOperationException("FAIL " + name);
        passed++;
    }

    private static void Near(float actual, float expected, string name, float tolerance = 0.0001f)
    {
        Check(Math.Abs(actual - expected) <= tolerance, $"{name} expected {expected}, got {actual}");
    }

    private static void Envelope()
    {
        Check(EvaluateTorpedoEnvelope(10, 8, 0, 10, 8, 0, 10) == DropEnvelopeState.Ready, "inclusive limits");
        Check(EvaluateTorpedoEnvelope(10.01f, 8, 0, 10, 0, 0, 10) == DropEnvelopeState.TooHigh, "ceiling");
        foreach (float height in new[] { 0f, 0.05f })
            Check(EvaluateTorpedoEnvelope(height, 8, 0, 10, 0, 0, 10) == DropEnvelopeState.TooHigh, "sea floor " + height);
        Check(EvaluateTorpedoEnvelope(0.051f, 8, 0, 10, 0, 0, 10) == DropEnvelopeState.Ready, "above floor");
        Check(EvaluateTorpedoEnvelope(2, 5.144f, 0, 10, 0, 100, 10) == DropEnvelopeState.Ready, "under 100 knots");
        Check(EvaluateTorpedoEnvelope(2, 5.145f, 0, 10, 10, 100, 10) == DropEnvelopeState.TooFast, "config wins");
        Check(EvaluateTorpedoEnvelope(2, 8.01f, 0, 10, 8, 200, 10) == DropEnvelopeState.TooFast, "host wins");
        Check(EvaluateTorpedoEnvelope(11, 9, 0, 10, 8, 0, 10) == DropEnvelopeState.TooHighAndTooFast, "combined");
        Check(EvaluateTorpedoEnvelope(2, 9, -50, 10, 0, 0, 10) == DropEnvelopeState.Ready, "dive boundary");
        Check(EvaluateTorpedoEnvelope(2, 9, -51, 10, 0, 0, 0) == DropEnvelopeState.TooFast, "steep dive");
        Check(EvaluateTorpedoEnvelope(4, 4, 0, 10, 0, 0, 0.5f) == DropEnvelopeState.TooFast, "depth risk");
        Check(EvaluateTorpedoEnvelope(4, 4, 0, 10, 0, 0, 0) == DropEnvelopeState.Ready, "missing depth");
        Check(EvaluateTorpedoEnvelope(4, 4, 0, 10, 3, 0, 0) == DropEnvelopeState.TooFast, "speed without depth");
    }

    private static float Width(DropProjection p) { return p.RightX - p.LeftX; }

    private static void Torpedo()
    {
        var full = ComputeTorpedoProjection(2, 10, 0, 0, 500, 4, Six, 1);
        var pair = ComputeTorpedoProjection(2, 10, 0, 25, 100, 4, Two, 1);
        var solo = ComputeTorpedoProjection(2, 10, 0, 35, 20, 4, One, 1);
        Check(full.LaneCount == 6 && full.LaneOffsetsX.SequenceEqual(new float[] { -8, -4, 0, 4, 8, 12 }),
            "one sorted track per aircraft");
        Check(Six[0] == 0 && Six[2] == -8, "input order preserved");
        Check(pair.LaneCount == 2 && solo.LaneCount == 1, "survivor counts");
        Check(Width(full) > Width(pair) && Width(pair) > Width(solo), "torpedo width after losses");
        Near(full.LeftX, -10.2f, "port wing clearance");
        Near(full.RightX, 14.2f, "starboard wing clearance");
        foreach (var p in new[] { full, pair, solo })
            Check(p.ZEntry < p.ZArm && p.ZArm < p.ZFar, "ordered segments " + p.LaneCount);
        Near(full.ZEntry, 20, "two-second fall");
        Near(full.ZArm - full.ZEntry, 20, "default arming distance");
        Near(pair.ZArm - pair.ZEntry, 25, "prefab arming distance");
        Near(full.ZFar - full.ZEntry, 220, "range cap");
        Near(solo.ZFar - solo.ZArm, 40, "minimum armed length");
        var column = ComputeTorpedoProjection(1, 1, -80, 0, 0, 1, new[] { 0.14f, 0, 0, 0.01f });
        Check(column.LaneCount == 1 && column.LaneOffsetsX.Length == 1, "merge overlapping tracks");
        Check(column.LeftX <= -1.8f && column.RightX >= 1.8f, "minimum half width");
        Near(column.ZEntry, 1.5f, "minimum entry");
        Check(ComputeTorpedoProjection(1, 9, 0, 0, 0, 1, new[] { 0f, 0.15f }).LaneCount == 2,
            "do not merge tracks at threshold");
    }

    private static void Bomb()
    {
        var full = ComputeSkipBombProjection(2, 10, 0, 4, Six, 1);
        var pair = ComputeSkipBombProjection(2, 10, 0, 4, Two, 1);
        var solo = ComputeSkipBombProjection(2, 10, 0, 4, One, 1);
        Check(Width(full) > Width(pair) && Width(pair) > Width(solo), "bomb width after losses");
        Check(full.LaneCount == 6 && pair.LaneCount == 2 && solo.LaneCount == 1, "bomb ticks");
        Check(full.ImpactCount == 4 && full.ImpactsZ.Length == 4, "three skips");
        Near(full.ImpactsZ[0], 20, "first impact");
        float step = 40;
        for (int i = 1; i < full.ImpactCount; i++)
        {
            step *= 0.875f * 0.875f * 0.55f;
            float distance = full.ImpactsZ[i] - full.ImpactsZ[i - 1];
            Near(distance, step, "reflected step " + i);
            Check(distance >= 1.5f && full.ImpactsZ[i] <= 240, "valid skip " + i);
        }
        Check(ComputeSkipBombProjection(2, 2.01f, 0, 4, Six, 1).ImpactCount == 2, "short skips omitted");
        Check(ComputeSkipBombProjection(2, 60, 0, 4, Six, 1).ImpactCount == 2, "long skips omitted");
        foreach (var p in new[] {
            ComputeSkipBombProjection(2, 2, 0, 4, One, 1),
            ComputeSkipBombProjection(100, 10, 0, 4, One, 1),
            ComputeSkipBombProjection(2, 10, -60, 4, One, 1) })
            Check(p.ImpactCount == 1 && p.ImpactsZ.Length == 1 && p.ImpactsZ[0] > 0, "single steep impact");
    }

    private static void Altitude()
    {
        float Rate(float y, float target, float pitch = 0, float rotation = 0, float floor = 1)
        {
            return ComputeAltitudeHoldPitchRate(y, target, pitch, rotation, floor, 30, 1, 30);
        }
        Near(Rate(10, 20), -100, "upright climb");
        Near(Rate(20, 10), 100, "upright descent");
        Near(Rate(10, 20, 0, 180), 100, "inverted pitch");
        Near(Rate(10, 10), 0, "level");
        Near(Rate(10, 10.005f, 0.04f), 0, "dead band");
        Check(Rate(10, 10.2f) < Rate(10, 10.05f) && Rate(10, 10.05f) < 0, "soft approach");
        Check(Rate(10, 10, 1) > 0 && Rate(10, 10, -1) < 0, "level out at target");
        Check(Rate(4, 1, floor: 5) < 0, "recover below floor");
        Near(Rate(5, 1, floor: 5), 0, "hold at floor");
        Near(Rate(5.5f, 1, floor: 5), 20, "shallow descent near floor");
        Near(ComputeAltitudeHoldPitchRate(10, 20, 0, 0, 1, 30, 1, 0), 0, "no authority");
        Check(FormatAltitudeLabel(12.3f, true, "高度", "米") == "高度 123 米", "metric label");
        Check(FormatAltitudeLabel(12.3f, false, "Alt", "ft") == "Alt 404 ft", "imperial label");
        foreach (bool metric in new[] { true, false })
            foreach (float height in new[] { 1.5f, 33.3f, 333f, 1800f })
            {
                string label = FormatAltitudeLabel(height, metric, "Alt", metric ? "m" : "ft");
                float units = float.Parse(label.Split(' ')[1], CultureInfo.InvariantCulture);
                float scale = metric ? 10f : 32.8084f;
                Near(units / scale, height, label, 0.5f / scale + 0.0002f);
            }
    }

    private static void Locales()
    {
        var assembly = typeof(AirControlChecks).Assembly;
        string[] names = { "de", "en", "es", "fr", "ja", "ko", "ru", "zh-CN" };
        var keys = new HashSet<string>(StringComparer.Ordinal)
        {
            "airctrl.mode.auto", "airctrl.mode.manual", "airctrl.mode.squadron",
            "airctrl.msg.manual_on", "airctrl.msg.auto_on", "airctrl.alt_slider.prefix"
        };
        var resources = assembly.GetManifestResourceNames();
        if (!new HashSet<string>(resources).SetEquals(names.Select(n => "locales." + n + ".lang")))
            throw new InvalidDataException("Unexpected locale file set");
        var tables = new Dictionary<string, HashSet<string>>();
        foreach (string file in resources)
        {
            var found = new HashSet<string>(StringComparer.Ordinal);
            tables.Add(file, found);
            using (var reader = new StreamReader(assembly.GetManifestResourceStream(file), new UTF8Encoding(false, true)))
            {
                string raw;
                while ((raw = reader.ReadLine()) != null)
                {
                    string line = raw.Trim();
                    if (!line.StartsWith("airctrl.", StringComparison.Ordinal)) continue;
                    int split = line.IndexOf('=');
                    if (split < 0) throw new InvalidDataException(file + " malformed " + line);
                    string key = line.Substring(0, split).Trim();
                    if (key.Any(char.IsWhiteSpace) || !found.Add(key) || string.IsNullOrWhiteSpace(line.Substring(split + 1)))
                        throw new InvalidDataException(file + " invalid, duplicate or empty " + key);
                    keys.Add(key);
                }
            }
        }
        foreach (var table in tables)
            foreach (string key in keys)
                Check(table.Value.Contains(key), table.Key + " missing " + key);
    }

    private static void Main()
    {
        foreach (Action group in new Action[] { Envelope, Torpedo, Bomb, Altitude, Locales })
        {
            int start = passed;
            group();
            Console.WriteLine($"PASS {group.Method.Name} {passed - start}");
        }
        Console.WriteLine($"PASS {passed} air control checks");
    }
}

// Compile the complete production slider. These declarations only satisfy its unused UI paths.
public enum Maneuvre { None }
public enum AIAction { Nothing, Follow_Nav_Points }
public class Unit
{
    public UnitAir unitAir;
    public UnitData unitData;
    public UnitAI unitAI, unitAIAir;
    public bool lockSliderInput;
    public float wantedHeight, currentActualSpeed;
}
public class UnitAI
{
    public bool autoGunnery;
    public Maneuvre currentManeuvre;
    public AIAction currentAIAction;
    public float minAltitudeTerrain;
    public UnitData customAirAttack;
}
public class UnitData { public float weight, displacement_weight, climb, acceleration, payloadWeight, payloadTurn, maxSpeed; }
public class UnitAir : Component
{
    public bool hitWater, isLanded, isTakeOff, hasDroppedPayload;
    public float currentPitch, pitching, pitchRate, waterLevel;
}
public class CombatInterface
{
    public Unit currentUnit, thisUnit;
    public CombatInterface lastSelectedMapUnit;
    public Toggle[] cameraModeToggles;
    public Slider heightChange, turnChange, speedChange;
    public Text heightOutput;
}
public static class AirControlState { public static bool Enabled; public static bool IsPlayerAir(Unit u) => false; }
public class InputManager { public static InputManager instance; public bool GetButtonHeld(string key) => false; }
public class OptionsManager { public static OptionsManager instance; public OptionsManager optionsData; public bool useMetric; }
public class LanguageManager
{
    public static LanguageManager instance;
    public static object generalDictionary;
    public string GetDictionaryString(object table, string key) => null;
}
public static class TrainerLocale { public static string T(string key) => key; }

namespace UnityEngine
{
    public class Object
    {
        public static GameObject Instantiate(GameObject source, Transform parent, bool world) => throw new NotSupportedException();
        public static void Destroy(Object obj) { }
    }
    public class Component : Object
    {
        public GameObject gameObject;
        public Transform transform;
        public T GetComponent<T>() => default(T);
        public T GetComponentInParent<T>() => default(T);
    }
    public class MonoBehaviour : Component { }
    public class GameObject : Component
    {
        public string name;
        public bool activeSelf;
        public void SetActive(bool value) { activeSelf = value; }
        public T AddComponent<T>() => default(T);
        public T[] GetComponentsInChildren<T>(bool inactive) => Array.Empty<T>();
    }
    public struct Vector2
    {
        public float x, y;
        public Vector2(float x, float y) { this.x = x; this.y = y; }
        public static Vector2 operator +(Vector2 a, Vector2 b) => throw new NotSupportedException();
        public static implicit operator Vector3(Vector2 v) => throw new NotSupportedException();
    }
    public struct Vector3
    {
        public float x, y;
        public static Vector3 up;
        public static Vector3 operator +(Vector3 a, Vector3 b) => throw new NotSupportedException();
        public static Vector3 operator *(Vector3 v, float s) => throw new NotSupportedException();
    }
    public class Transform : Component
    {
        public Transform parent;
        public Vector3 position, localPosition;
        public Transform GetChild(int i) => null;
        public int GetSiblingIndex() => 0;
        public bool IsChildOf(Transform t) => false;
        public void SetAsLastSibling() { }
        public Vector3 InverseTransformPoint(Vector3 v) => v;
        public Vector3 TransformVector(Vector3 v) => v;
    }
    public struct Rect { public float height, yMin; }
    public class RectTransform : Transform
    {
        public Vector2 anchoredPosition;
        public Rect rect;
        public void GetWorldCorners(Vector3[] corners) { }
    }
    public static class RectTransformUtility
    {
        public static bool RectangleContainsScreenPoint(RectTransform r, Vector2 p, Camera c) => false;
    }
    public class Camera { }
    public enum RenderMode { ScreenSpaceOverlay }
    public enum HorizontalWrapMode { Overflow }
    public class Canvas : Component { public RenderMode renderMode; public Camera worldCamera; public Canvas rootCanvas; }
    public static class Input { public static Vector2 mousePosition; public static bool GetMouseButton(int i) => false; }
    public static class Mathf
    {
        public static float Max(float a, float b) => Math.Max(a, b);
        public static float Min(float a, float b) => Math.Min(a, b);
        public static float Clamp(float x, float min, float max) => Math.Clamp(x, min, max);
        public static float Round(float x) => MathF.Round(x);
        public static float Ceil(float x) => MathF.Ceiling(x);
        public static float Log(float x) => MathF.Log(x);
        public static float Sqrt(float x) => MathF.Sqrt(x);
    }
}
namespace UnityEngine.UI
{
    public class Toggle { public bool isOn; }
    public class Slider : Component
    {
        public class SliderEvent
        {
            public void AddListener(Action<float> listener) { }
            public void RemoveListener(Action<float> listener) { }
        }
        public SliderEvent onValueChanged;
        public bool interactable, wholeNumbers;
        public float minValue, maxValue, value;
    }
    public class Text : Component
    {
        public string text;
        public RectTransform rectTransform;
        public bool raycastTarget;
        public HorizontalWrapMode horizontalOverflow;
    }
    public class LayoutGroup { public bool isActiveAndEnabled; }
}
namespace UnityEngine.EventSystems
{
    public interface IPointerDownHandler { void OnPointerDown(PointerEventData data); }
    public interface IPointerUpHandler { void OnPointerUp(PointerEventData data); }
    public class PointerEventData { public enum InputButton { Left } public InputButton button; }
    public class EventSystem { public static EventSystem current; public GameObject currentSelectedGameObject; }
    public class EventTrigger : Component { public bool enabled; }
}
