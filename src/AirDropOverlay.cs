// Copyright (C) 2026 TsukimiYM | GPL-3.0-only with Host Application Linking Exception (see LICENSE and LICENSE-EXCEPTION.md)
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using Object = UnityEngine.Object;

namespace WotsTrainer109A
{
    internal static class AirDropOverlay
    {
        private static readonly List<Unit> formation = new List<Unit>(64);
        private static readonly List<float> lanes = new List<float>(64);
        private static float[] sorted = new float[64];
        private static readonly float[] impacts = new float[4];
        private static readonly byte[] impactAlpha = { 210, 235, 195, 130 };
        private static GameObject root, cachedPrefab;
        private static AmmunitionMoveTorpedo torpedo;
        private static float hostSpeed;
        private static Texture2D softLine, stripes;
        private static Layer fill, lines;
        private static Unit displayedUnit;
        private static Vector3 origin, right, forward;

        internal static bool SuppressNativeGroundCrosshair
        {
            get
            {
                var ui = CombatInterface.instance;
                return displayedUnit != null && ui != null && ui.currentUnit == displayedUnit;
            }
        }

        internal static void UpdateOverlay()
        {
            var ui = CombatInterface.instance;
            var input = InputManager.instance;
            Unit current = ui != null ? ui.currentUnit : null;
            if (!AirControlState.Enabled || !LoadScreen.loadComplete || !Manual(current) ||
                (ui.lastSelectedMapUnit != null && ui.lastSelectedMapUnit.thisUnit != null &&
                    ui.lastSelectedMapUnit.thisUnit != current) ||
                input == null || TrainerInput.SuppressKeys || !input.GetButtonHeld("PayLoad"))
            {
                Hide();
                return;
            }

            bool direct = AirControlState.SquadronDirectActive;
            IList<Unit> group;
            if (direct) group = AirControlState.Squadron;
            else
            {
                if (AirControlState.ChaseOn(ui))
                {
                    formation.Clear();
                    formation.Add(current);
                }
                else AirControlState.CollectSquadron(current, formation);
                group = formation;
            }

            Unit anchor = direct ? AirControlState.SquadronLeader : (group.Count > 0 ? group[0] : null);
            if (!AirControlState.IsPlayerAir(anchor))
            {
                Hide();
                return;
            }
            Weapon primary = CollectLanes(group, anchor, direct, WeaponType.Aerial_Torpedo);
            bool torpedoes = primary != null;
            bool available = torpedoes ? ReadTorpedo(primary) :
                direct && CollectLanes(group, anchor, true, WeaponType.Bomb) != null;
            if (!available || !EnsureRenderer())
            {
                Hide();
                return;
            }

            origin = anchor.transform.position;
            float altitude = origin.y;
            origin.y = 0.24f;
            forward = anchor.transform.forward;
            forward.y = 0f;
            forward = forward.sqrMagnitude > 0.0001f ? forward.normalized : Vector3.forward;
            right = Vector3.Cross(Vector3.up, forward);
            float pitch = anchor.unitAir.currentPitch;
            float speed = anchor.currentActualSpeed;
            float span = anchor.unitData != null ? anchor.unitData.width * 0.1f : 0f;
            float gravity = -Utilities.gravity.y > 0.01f ? -Utilities.gravity.y : 0.981f;
            if (lanes.Count > sorted.Length) sorted = new float[lanes.Capacity];
            fill.Clear();
            lines.Clear();
            if (torpedoes)
            {
                float range = torpedo.runDistances != null && torpedo.runDistances.Length > 0 ? torpedo.runDistances[0] : 0f;
                var limit = AirControlState.TorpedoMaxDropSpeedKnots;
                var state = AirDropMath.EvaluateTorpedoEnvelope(altitude, speed, pitch, torpedo.dropHeight,
                    hostSpeed, limit != null ? limit.Value : 0f, torpedo.maxDepth, gravity);
                DrawTorpedoes(AirDropMath.ComputeTorpedoProjection(altitude, speed, pitch,
                    torpedo.initialRunDistance, range, span, lanes, gravity, sorted), state);
            }
            else DrawBombs(AirDropMath.ComputeSkipBombProjection(altitude, speed, pitch, span,
                lanes, gravity, sorted, impacts));
            fill.Upload();
            lines.Upload();
            if (!root.activeSelf) root.SetActive(true);
            displayedUnit = current;
        }

        private static bool Manual(Unit u)
        {
            return AirControlState.IsPlayerAir(u) && !u.unitAI.autoGunnery;
        }

        private static Weapon CollectLanes(IList<Unit> group, Unit anchor, bool direct, WeaponType type)
        {
            lanes.Clear();
            Weapon first = null;
            for (int i = 0; i < group.Count; i++)
            {
                Unit u = group[i];
                if (!Manual(u) || u.unitAir.hasDroppedPayload || u.weapons == null) continue;
                for (int j = 0; j < u.weapons.Count; j++)
                {
                    Weapon w = u.weapons[j];
                    if (w == null || w.weaponKnockedOut || w.weaponType != type || !w.CheckIfHaveAmmo()) continue;
                    if (first == null) first = w;
                    float x = 0f;
                    if (direct) x = AirControlState.SquadronOffset(u).x;
                    else
                    {
                        // CollectSquadron has already validated the chain. Single chase uses itself as origin.
                        Unit link = u;
                        for (int depth = 0; link != anchor && AirControlState.IsPlayerAir(link) && depth < 32; depth++)
                        {
                            x += link.unitAI.followOffset.x;
                            link = link.unitAI.followingUnit;
                        }
                    }
                    lanes.Add(x);
                    break;
                }
            }
            return first;
        }

        private static bool ReadTorpedo(Weapon weapon)
        {
            var battle = EngagementManager.instance;
            var names = weapon.ammunitionPrefabString;
            if (names == null || battle == null || battle.ammunitionDictionary == null) return false;
            for (int i = 0; i < names.Length; i++)
            {
                if (string.IsNullOrEmpty(names[i])) continue;
                GameObject prefab;
                if (!battle.ammunitionDictionary.TryGetValue(names[i], out prefab) || prefab == null) return false;
                if (prefab != cachedPrefab || torpedo == null)
                {
                    cachedPrefab = prefab;
                    torpedo = prefab.GetComponent<AmmunitionMoveTorpedo>();
                    if (torpedo == null) return false;
                    hostSpeed = SpeedLimit(torpedo, torpedoLimits);
                    if (hostSpeed <= 0f) hostSpeed = SpeedLimit(prefab.GetComponent<Ammunition>(), ammoLimits);
                }
                return true;
            }
            return false;
        }

        private static readonly FieldInfo[] torpedoLimits = LimitFields(typeof(AmmunitionMoveTorpedo));
        private static readonly FieldInfo[] ammoLimits = LimitFields(typeof(Ammunition));

        private static FieldInfo[] LimitFields(Type type)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            return new[] { type.GetField("dropSpeed", flags), type.GetField("maxDropSpeed", flags),
                type.GetField("launchSpeed", flags) };
        }

        private static float SpeedLimit(Component component, FieldInfo[] fields)
        {
            if (component == null) return 0f;
            for (int i = 0; i < fields.Length; i++)
            {
                var field = fields[i];
                if (field == null || field.FieldType != typeof(float)) continue;
                float speed = (float)field.GetValue(component);
                if (speed > 0f && !float.IsInfinity(speed)) return speed;
            }
            return 0f;
        }

        private static void Hide()
        {
            displayedUnit = null;
            formation.Clear();
            if (root != null && root.activeSelf) root.SetActive(false);
        }

        internal static void Dispose()
        {
            Hide();
            lanes.Clear();
            cachedPrefab = null;
            torpedo = null;
            hostSpeed = 0f;
            if (fill != null) fill.Dispose();
            if (lines != null) lines.Dispose();
            if (root != null) Object.Destroy(root);
            if (softLine != null) Object.Destroy(softLine);
            if (stripes != null) Object.Destroy(stripes);
            root = null;
            fill = lines = null;
            softLine = stripes = null;
        }

        private static bool EnsureRenderer()
        {
            if (root != null) return true;
            Shader shader = Shader.Find("Sprites/Default");
            if (shader == null) shader = Shader.Find("Hidden/Internal-Colored");
            if (shader == null) return false;
            root = new GameObject("Trainer_AirDropOverlay");
            Object.DontDestroyOnLoad(root);
            root.SetActive(false);
            softLine = new Texture2D(1, 16, TextureFormat.RGBA32, false)
            {
                name = "SoftLineTex", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear
            };
            for (int y = 0; y < 16; y++)
            {
                float a = Mathf.SmoothStep(0f, 1f, Mathf.Min(y, 15 - y) / 7f);
                softLine.SetPixel(0, y, new Color(1f, 1f, 1f, a));
            }
            softLine.Apply(false, true);
            stripes = new Texture2D(64, 64, TextureFormat.RGBA32, false)
            {
                name = "HazardStripeTex", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear
            };
            Color amber = new Color32(232, 160, 56, 255), red = new Color32(232, 67, 62, 255);
            for (int y = 0; y < 64; y++)
                for (int x = 0; x < 64; x++)
                {
                    float wave = Mathf.Sin((x + y) * (2f * Mathf.PI / 64f));
                    stripes.SetPixel(x, y, Color.Lerp(amber, red, Mathf.SmoothStep(0f, 1f, 0.5f + wave * 2f)));
                }
            stripes.Apply(false, true);
            fill = new Layer("FillObj", shader, Texture2D.whiteTexture, 0, 1);
            lines = new Layer("LineObj", shader, softLine, 1, 512);
            return true;
        }

        private sealed class Layer
        {
            private readonly Mesh mesh;
            private readonly Material material;
            private readonly List<Vector3> vertices;
            private readonly List<Vector2> uv;
            private readonly List<Color32> colors;
            private readonly List<int> triangles;
            private Texture2D texture;

            internal Layer(string name, Shader shader, Texture2D initial, int order, int quads)
            {
                var child = new GameObject(name);
                child.transform.SetParent(root.transform, false);
                mesh = new Mesh { name = name };
                mesh.MarkDynamic();
                child.AddComponent<MeshFilter>().sharedMesh = mesh;
                material = new Material(shader) { renderQueue = 3100 + order };
                material.SetInt("_SrcBlend", 5);
                material.SetInt("_DstBlend", 10);
                material.SetInt("_ZWrite", 0);
                material.SetInt("_ZTest", 4);
                SetTexture(initial);
                var renderer = child.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = material;
                renderer.sortingOrder = order;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                vertices = new List<Vector3>(quads * 4);
                uv = new List<Vector2>(quads * 4);
                colors = new List<Color32>(quads * 4);
                triangles = new List<int>(quads * 6);
            }

            internal void SetTexture(Texture2D next)
            {
                if (texture == next) return;
                texture = next;
                if (material.HasProperty("_MainTex")) material.mainTexture = next;
            }

            internal void Clear()
            {
                vertices.Clear();
                uv.Clear();
                colors.Clear();
                triangles.Clear();
            }

            internal void Quad(float x0, float x1, float z0, float z1, Color32 near, Color32 far, bool along = false)
            {
                int n = vertices.Count;
                Vertex(x0, z0, near, 0f);
                Vertex(x0, z1, far, along ? 0f : 1f);
                Vertex(x1, z1, far, 1f);
                Vertex(x1, z0, near, along ? 1f : 0f);
                triangles.Add(n);
                triangles.Add(n + 1);
                triangles.Add(n + 2);
                triangles.Add(n);
                triangles.Add(n + 2);
                triangles.Add(n + 3);
            }

            private void Vertex(float x, float z, Color32 color, float v)
            {
                Vector3 point = origin + right * x + forward * z;
                vertices.Add(point);
                colors.Add(color);
                uv.Add(texture == stripes ? new Vector2(x / 12f, z / 12f) : new Vector2(0.5f, v));
            }

            internal void Upload()
            {
                mesh.Clear();
                if (vertices.Count == 0) return;
                mesh.SetVertices(vertices);
                mesh.SetUVs(0, uv);
                mesh.SetColors(colors);
                mesh.SetTriangles(triangles, 0);
                mesh.RecalculateBounds();
            }

            internal void Dispose()
            {
                Object.Destroy(mesh);
                Object.Destroy(material);
            }
        }

        private static Color32 Alpha(Color32 color, byte alpha)
        {
            color.a = alpha;
            return color;
        }

        private static void Bar(float left, float rightX, float z, float width, Color32 color)
        {
            lines.Quad(left, rightX, z - width * 0.5f, z + width * 0.5f, color, color);
        }

        private static void Rail(float x, float start, float end, float width, Color32 color, bool fade = false)
        {
            lines.Quad(x - width * 0.5f, x + width * 0.5f, start, end, color, fade ? Alpha(color, 0) : color, true);
        }

        private static void DrawTorpedoes(DropProjection p, DropEnvelopeState state)
        {
            Color32 area, edge, lane;
            bool hazard = state == DropEnvelopeState.TooHighAndTooFast;
            switch (state)
            {
                case DropEnvelopeState.TooHigh:
                    area = new Color32(232, 160, 56, 78);
                    edge = new Color32(255, 194, 92, 235);
                    lane = new Color32(255, 212, 132, 125);
                    break;
                case DropEnvelopeState.TooFast:
                    area = new Color32(232, 67, 62, 78);
                    edge = new Color32(255, 110, 104, 235);
                    lane = new Color32(255, 146, 140, 125);
                    break;
                case DropEnvelopeState.TooHighAndTooFast:
                    area = new Color32(255, 255, 255, 88);
                    edge = new Color32(255, 198, 92, 240);
                    lane = new Color32(255, 178, 104, 130);
                    break;
                default:
                    area = new Color32(74, 227, 168, 72);
                    edge = new Color32(124, 247, 199, 235);
                    lane = new Color32(146, 250, 210, 120);
                    break;
            }
            fill.SetTexture(hazard ? stripes : Texture2D.whiteTexture);
            fill.Quad(p.LeftX, p.RightX, p.ZArm, p.ZFar, area, Alpha(area, 0));
            Bar(p.LeftX, p.RightX, p.ZEntry, 0.26f, edge);
            Track(p, p.LeftX, 0.26f, edge);
            Track(p, p.RightX, 0.26f, edge);
            for (int i = 0; i < p.LaneCount; i++) Track(p, p.LaneOffsetsX[i], 0.18f, lane);

            int parts = hazard ? Mathf.Clamp(Mathf.CeilToInt((p.RightX - p.LeftX) / 2f), 2, 64) : 1;
            for (int i = 0; i < parts; i++)
            {
                float x0 = Mathf.Lerp(p.LeftX, p.RightX, (float)i / parts);
                float x1 = Mathf.Lerp(p.LeftX, p.RightX, (float)(i + 1) / parts);
                Color32 color = (i & 1) == 0 ? edge : new Color32(255, 92, 86, 240);
                Bar(x0, x1, p.ZArm, 1.25f, Alpha(color, 64));
                Bar(x0, x1, p.ZArm, 0.42f, color);
            }
        }

        private static void Track(DropProjection p, float x, float width, Color32 color)
        {
            Rail(x, p.ZEntry, p.ZArm, width, color);
            Rail(x, p.ZArm, p.ZFar, width, color, true);
        }

        private static void DrawBombs(DropProjection p)
        {
            Color32 green = new Color32(108, 245, 192, 210);
            float first = p.ImpactsZ[0];
            if (p.ImpactCount > 1)
            {
                float last = p.ImpactsZ[p.ImpactCount - 1];
                Rail(p.LeftX, first, last, 0.16f, Alpha(green, 36));
                Rail(p.RightX, first, last, 0.16f, Alpha(green, 36));
            }
            for (int i = 0; i < p.ImpactCount; i++)
            {
                float z = p.ImpactsZ[i];
                Color32 bar = Alpha(green, impactAlpha[i]);
                Bar(p.LeftX, p.RightX, z, 1.15f, new Color32(68, 224, 166, (byte)(bar.a / 3)));
                Bar(p.LeftX, p.RightX, z, 0.38f, bar);
                Rail(p.LeftX, z - 0.48f, z + 0.48f, 0.22f, bar);
                Rail(p.RightX, z - 0.48f, z + 0.48f, 0.22f, bar);
            }
            for (int i = 0; i < p.LaneCount; i++)
                Rail(p.LaneOffsetsX[i], first - 0.32f, first + 0.32f, 0.18f, green);
        }
    }
}
