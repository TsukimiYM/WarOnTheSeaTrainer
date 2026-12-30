// Copyright (C) 2026 TsukimiYM | GPL-3.0-only with Host Application Linking Exception (see LICENSE and LICENSE-EXCEPTION.md)
using System;
using System.Collections.Generic;
using UnityEngine;

namespace WotsTrainer109A
{
    internal static class RedCloudZones
    {
        private const int MaxActiveZones = 96;
        private const float WarmupSeconds = 0.12f;
        private const float DefaultVisualRadius = 2.1f;
        private const float MinVisualRadius = 0.8f;
        private const float MaxVisualRadius = 12.0f;
        private const float MaxSweepDistanceSq = 2500f; // 50 units (500 m) teleport guard

        internal sealed class CloudZone
        {
            internal Unit Owner;
            internal GameObject Visual;
            internal Transform VisualTransform;
            internal Vector3 Position;
            internal float Radius;
            internal float SpawnTime;
            internal float ActiveStart;
            internal float ExpireTime;
            internal float Rate;
        }

        private sealed class AirTrack
        {
            internal Vector3 LastPosition;
            internal float LastSeenTime;
            internal float Exposure;
        }

        private struct HitSegment
        {
            internal float U0;
            internal float U1;
            internal float Rate;
        }

        private static readonly List<CloudZone> zones = new List<CloudZone>(64);
        private static readonly Dictionary<Unit, AirTrack> tracks = new Dictionary<Unit, AirTrack>(32);
        private static readonly List<Unit> staleTracks = new List<Unit>(16);
        private static readonly HitSegment[] segmentBuffer = new HitSegment[MaxActiveZones];
        private static readonly float[] cutBuffer = new float[MaxActiveZones * 2];
        private static float lastSimTime = -1f;
        private static bool originHooked;

        internal static int ActiveCount { get { return zones.Count; } }

        internal static void Install()
        {
            if (originHooked) return;
            FloatingOrigin.OnReset += HandleFloatingOriginReset;
            originHooked = true;
        }

        internal static void Uninstall()
        {
            if (originHooked)
            {
                FloatingOrigin.OnReset -= HandleFloatingOriginReset;
                originHooked = false;
            }
            Reset();
        }

        internal static void Reset()
        {
            zones.Clear();
            tracks.Clear();
            staleTracks.Clear();
            lastSimTime = -1f;
        }

        private static void HandleFloatingOriginReset()
        {
            Vector3 shift = FloatingOrigin.cameraPosition;
            if (shift == Vector3.zero) return;
            for (int i = 0; i < zones.Count; i++)
                zones[i].Position -= shift;
            foreach (var pair in tracks)
                pair.Value.LastPosition -= shift;
        }

        internal static void OnVisualReused(GameObject visual)
        {
            if (visual == null || zones.Count == 0) return;
            for (int i = zones.Count - 1; i >= 0; i--)
            {
                if (ReferenceEquals(zones[i].Visual, visual))
                    zones.RemoveAt(i);
            }
        }

        internal static float MeasureVisualRadius(GameObject fx)
        {
            if (fx == null) return DefaultVisualRadius;
            var systems = fx.GetComponentsInChildren<ParticleSystem>(true);
            if (systems == null || systems.Length == 0) return DefaultVisualRadius;
            Transform root = fx.transform;
            Vector3 rootPos = root != null ? root.position : Vector3.zero;
            float best = 0f;
            for (int i = 0; i < systems.Length; i++)
            {
                ParticleSystem ps = systems[i];
                if (ps == null) continue;
                var main = ps.main;
                float startSize = CurveMax(main.startSize);
                float startSpeed = CurveMax(main.startSpeed);
                float startLife = CurveMax(main.startLifetime);
                float shapeRadius = 0f;
                var shape = ps.shape;
                if (shape.enabled && shape.radius > 0f && !float.IsNaN(shape.radius) && !float.IsInfinity(shape.radius))
                    shapeRadius = shape.radius;
                float sizeMult = 1f;
                var sol = ps.sizeOverLifetime;
                if (sol.enabled && sol.sizeMultiplier > 0f && !float.IsNaN(sol.sizeMultiplier) && !float.IsInfinity(sol.sizeMultiplier))
                    sizeMult = Mathf.Clamp(sol.sizeMultiplier, 0.5f, 2f);
                float offset = 0f;
                float scale = 1f;
                Transform t = ps.transform;
                if (t != null)
                {
                    offset = (t.position - rootPos).magnitude;
                    Vector3 s = t.lossyScale;
                    scale = Mathf.Max(Mathf.Abs(s.x), Mathf.Max(Mathf.Abs(s.y), Mathf.Abs(s.z)));
                    if (scale <= 0.001f || float.IsNaN(scale) || float.IsInfinity(scale)) scale = 1f;
                }
                float extent = offset + (shapeRadius + 0.5f * startSize * sizeMult + startSpeed * Mathf.Min(startLife, 0.5f)) * scale;
                if (!float.IsNaN(extent) && !float.IsInfinity(extent) && extent > best)
                    best = extent;
            }
            return best > 0.05f ? Mathf.Clamp(best, MinVisualRadius, MaxVisualRadius) : DefaultVisualRadius;
        }

        private static float CurveMax(ParticleSystem.MinMaxCurve curve)
        {
            float v;
            switch (curve.mode)
            {
                case ParticleSystemCurveMode.Constant:
                    v = curve.constant;
                    break;
                case ParticleSystemCurveMode.TwoConstants:
                    v = Mathf.Max(curve.constantMin, curve.constantMax);
                    break;
                default:
                    v = curve.curveMultiplier;
                    break;
            }
            return float.IsNaN(v) || float.IsInfinity(v) || v < 0f ? 0f : v;
        }

        internal static void Spawn(Unit owner, int calibre, GameObject visual, Vector3 position, float now, float lifetime, float visualRadius)
        {
            if (owner == null || owner.faction != Faction.Player) return;
            if (float.IsNaN(now) || float.IsInfinity(now) || lifetime <= 0.05f || float.IsNaN(lifetime) || float.IsInfinity(lifetime)) return;
            if (visual != null) OnVisualReused(visual);
            float baseRate = PlayerAirDefense.RedCloudDotRateValue;
            if (baseRate <= 0f) return;
            float calibreScale = calibre > 0 ? Mathf.Clamp(calibre / 127f, 0.5f, 1.5f) : 1f;
            float radiusScale = PlayerAirDefense.RedCloudRadiusScaleValue;
            float radius = Mathf.Clamp((visualRadius > 0.05f ? visualRadius : DefaultVisualRadius) * radiusScale, 0.5f, 20f);
            float warmup = Mathf.Min(WarmupSeconds, lifetime * 0.25f);
            if (zones.Count >= MaxActiveZones) zones.RemoveAt(0);
            zones.Add(new CloudZone
            {
                Owner = owner,
                Visual = visual,
                VisualTransform = visual != null ? visual.transform : null,
                Position = visual != null && visual.transform != null ? visual.transform.position : position,
                Radius = radius,
                SpawnTime = now,
                ActiveStart = now + warmup,
                ExpireTime = now + lifetime,
                Rate = baseRate * calibreScale
            });
        }

        internal static void Tick(float now)
        {
            if (float.IsNaN(now) || float.IsInfinity(now)) return;
            if (lastSimTime < 0f || now < lastSimTime)
            {
                lastSimTime = now;
                SyncZonePositionsAndRetire(now);
                return;
            }
            float dt = now - lastSimTime;
            float t0 = lastSimTime;
            lastSimTime = now;

            SyncZonePositionsAndRetire(t0);
            if (dt <= 1e-6f || zones.Count == 0)
            {
                SyncZonePositionsAndRetire(now);
                return;
            }

            List<Unit> enemyAir = ResolveEnemyAirList();
            if (enemyAir != null && enemyAir.Count > 0)
            {
                for (int i = 0; i < enemyAir.Count; i++)
                {
                    Unit u = enemyAir[i];
                    if (!IsEligibleEnemyAir(u)) continue;
                    ProcessAircraft(u, t0, now, dt);
                }
            }

            // Retire zones whose visual expired at or before `now` and prune dead tracks.
            SyncZonePositionsAndRetire(now);
            PruneTracks(now);
        }

        private static List<Unit> ResolveEnemyAirList()
        {
            var ai = EngagementAI.instance;
            if (ai != null && ai.otherAir != null && ai.otherAir.Count > 0)
                return ai.otherAir;
            var em = EngagementManager.instance;
            return em != null ? em.otherUnits : null;
        }

        private static bool IsEligibleEnemyAir(Unit u)
        {
            return u != null && u.faction == Faction.Enemy && !u.isDestroyed && !u.isParked &&
                u.unitAir != null && !u.unitAir.shootDown && u.unitAir.damageableAir != null &&
                u.gameObject != null && u.gameObject.activeInHierarchy;
        }

        private static void SyncZonePositionsAndRetire(float now)
        {
            for (int i = zones.Count - 1; i >= 0; i--)
            {
                CloudZone z = zones[i];
                if (now >= z.ExpireTime)
                {
                    zones.RemoveAt(i);
                    continue;
                }
                if (z.Visual != null)
                {
                    if (!z.Visual.activeInHierarchy)
                    {
                        zones.RemoveAt(i);
                        continue;
                    }
                    if (z.VisualTransform != null)
                        z.Position = z.VisualTransform.position;
                }
            }
        }

        private static void PruneTracks(float now)
        {
            if (tracks.Count == 0) return;
            staleTracks.Clear();
            foreach (var pair in tracks)
            {
                Unit u = pair.Key;
                if (!IsEligibleEnemyAir(u) || now - pair.Value.LastSeenTime > 15f)
                    staleTracks.Add(u);
            }
            for (int i = 0; i < staleTracks.Count; i++)
                tracks.Remove(staleTracks[i]);
        }

        private static float AircraftHalfSpan(Unit u)
        {
            UnitData data = u.unitData;
            if (data == null) return 0.7f;
            float spanMeters = Mathf.Max(data.length, data.width);
            if (spanMeters <= 0f || float.IsNaN(spanMeters) || float.IsInfinity(spanMeters)) return 0.7f;
            // 1 Unity unit = 10 meters; half-span = spanMeters * 0.1f * 0.5f.
            return Mathf.Clamp(spanMeters * 0.05f, 0.4f, 1.5f);
        }

        private static float AircraftToughness(Unit u)
        {
            UnitData data = u.unitData;
            if (data == null || data.armorAbsorbProbability <= 0f || float.IsNaN(data.armorAbsorbProbability))
                return 1f;
            return Mathf.Clamp(data.armorAbsorbProbability / 50f, 0.6f, 2.5f);
        }

        private static void ProcessAircraft(Unit u, float t0, float t1, float dt)
        {
            Vector3 currPos = u.transform.position;
            AirTrack track;
            Vector3 prevPos;
            if (!tracks.TryGetValue(u, out track))
            {
                Vector3 vel = u.transform.forward * u.currentActualSpeed;
                vel.y -= u.unitAir.verticalSpeed;
                prevPos = currPos - vel * dt;
                track = new AirTrack { LastPosition = currPos, LastSeenTime = t1, Exposure = 0f };
                tracks.Add(u, track);
            }
            else
            {
                prevPos = track.LastPosition;
                if ((currPos - prevPos).sqrMagnitude > MaxSweepDistanceSq || t1 - track.LastSeenTime > 2f)
                    prevPos = currPos;
                track.LastPosition = currPos;
                track.LastSeenTime = t1;
            }

            float halfSpan = AircraftHalfSpan(u);
            int count = 0;
            for (int i = 0; i < zones.Count; i++)
            {
                CloudZone z = zones[i];
                float s0 = Mathf.Max(t0, z.ActiveStart);
                float s1 = Mathf.Min(t1, z.ExpireTime);
                if (s1 <= s0) continue;
                float uTime0 = (s0 - t0) / dt;
                float uTime1 = (s1 - t0) / dt;
                float uSpace0, uSpace1;
                if (!TrySegmentSphereInterval(prevPos, currPos, z.Position, z.Radius + halfSpan, out uSpace0, out uSpace1))
                    continue;
                float u0 = Mathf.Max(uTime0, uSpace0);
                float u1 = Mathf.Min(uTime1, uSpace1);
                if (u1 <= u0) continue;
                if (count < segmentBuffer.Length)
                {
                    segmentBuffer[count++] = new HitSegment { U0 = u0, U1 = u1, Rate = z.Rate };
                }
            }
            if (count == 0) return;

            float rawExposure = IntegrateMaxRateSegments(segmentBuffer, count, dt);
            if (rawExposure <= 0f) return;
            track.Exposure += rawExposure / AircraftToughness(u);

            while (track.Exposure >= 1f && !u.isDestroyed && !u.unitAir.shootDown)
            {
                track.Exposure -= 1f;
                Vector3 hitPos = currPos;
                u.unitAir.damageableAir.ApplySmallCalibreDamageToAir(0f, hitPos, false, false, false);
            }
        }

        // Exact analytic intersection of segment P(u) = A + u*(B - A), u in [0, 1], with sphere (C, R).
        internal static bool TrySegmentSphereInterval(Vector3 a, Vector3 b, Vector3 center, float radius, out float u0, out float u1)
        {
            u0 = 0f;
            u1 = 0f;
            if (radius <= 0f) return false;
            Vector3 d = b - a;
            Vector3 f = a - center;
            float rSq = radius * radius;
            float aa = Vector3.Dot(d, d);
            if (aa < 1e-8f)
            {
                if (Vector3.Dot(f, f) <= rSq)
                {
                    u0 = 0f;
                    u1 = 1f;
                    return true;
                }
                return false;
            }
            float bb = 2f * Vector3.Dot(f, d);
            float cc = Vector3.Dot(f, f) - rSq;
            float disc = bb * bb - 4f * aa * cc;
            if (disc < 0f) return false;
            float sqrtDisc = Mathf.Sqrt(disc);
            float inv2a = 0.5f / aa;
            float r0 = (-bb - sqrtDisc) * inv2a;
            float r1 = (-bb + sqrtDisc) * inv2a;
            if (r1 <= 0f || r0 >= 1f) return false;
            u0 = r0 < 0f ? 0f : r0;
            u1 = r1 > 1f ? 1f : r1;
            return u1 > u0;
        }

        // Non-stacking max-rate integration across any number of overlapping or sequential zone intervals.
        private static float IntegrateMaxRateSegments(HitSegment[] segs, int count, float dt)
        {
            if (count == 1)
                return (segs[0].U1 - segs[0].U0) * dt * segs[0].Rate;

            int cutCount = 0;
            for (int i = 0; i < count; i++)
            {
                cutBuffer[cutCount++] = segs[i].U0;
                cutBuffer[cutCount++] = segs[i].U1;
            }
            Array.Sort(cutBuffer, 0, cutCount);

            float total = 0f;
            for (int k = 0; k + 1 < cutCount; k++)
            {
                float a = cutBuffer[k];
                float b = cutBuffer[k + 1];
                float span = b - a;
                if (span <= 1e-6f) continue;
                float mid = 0.5f * (a + b);
                float maxRate = 0f;
                for (int i = 0; i < count; i++)
                {
                    if (segs[i].U0 <= mid && mid <= segs[i].U1 && segs[i].Rate > maxRate)
                        maxRate = segs[i].Rate;
                }
                if (maxRate > 0f)
                    total += span * dt * maxRate;
            }
            return total;
        }
    }
}
