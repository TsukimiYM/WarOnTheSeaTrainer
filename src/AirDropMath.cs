// Copyright (C) 2026 TsukimiYM | GPL-3.0-only with Host Application Linking Exception (see LICENSE and LICENSE-EXCEPTION.md)
using System;
using System.Collections.Generic;

namespace WotsTrainer109A
{
    internal enum DropEnvelopeState { Ready, TooHigh, TooFast, TooHighAndTooFast }

    internal struct DropProjection
    {
        internal float LeftX, RightX;
        // Only the first LaneCount and ImpactCount entries are used with caller-owned buffers.
        internal float[] LaneOffsetsX, ImpactsZ;
        internal int LaneCount, ImpactCount;
        internal float ZEntry, ZArm, ZFar;
    }

    internal static class AirDropMath
    {
        private const float DegToRad = (float)(Math.PI / 180.0);

        private struct Fall
        {
            internal float Horizontal, Time, ImpactY;

            internal Fall(float altitude, float speed, float pitch, float gravity)
            {
                float radians = pitch * DegToRad;
                Horizontal = Math.Max(0f, speed * (float)Math.Cos(radians));
                float vertical = speed * (float)Math.Sin(radians);
                float discriminant = vertical * vertical + 2f * gravity * altitude;
                Time = -1f;
                if (discriminant >= 0f)
                {
                    float root = (float)Math.Sqrt(discriminant);
                    // Use the first nonnegative intersection, including release at sea level.
                    float first = (vertical - root) / gravity;
                    float last = (vertical + root) / gravity;
                    if (first >= 0f) Time = first;
                    else if (last >= 0f) Time = last;
                }
                ImpactY = vertical - gravity * Time;
            }
        }

        internal static DropEnvelopeState EvaluateTorpedoEnvelope(float altitudeUnits, float speedUnitsPerSec,
            float pitchDeg, float dropHeightUnits, float hostMaxDropSpeedUnits, float configMaxDropSpeedKnots,
            float maxDepthRaw, float gravity = 0.981f)
        {
            bool high = altitudeUnits > dropHeightUnits || altitudeUnits <= 0.05f;
            var fall = new Fall(altitudeUnits, speedUnitsPerSec, pitchDeg, gravity);
            bool fast = (hostMaxDropSpeedUnits > 0f && speedUnitsPerSec > hostMaxDropSpeedUnits) ||
                (configMaxDropSpeedKnots > 0f && speedUnitsPerSec > configMaxDropSpeedKnots * 0.514444f * 0.1f) ||
                (maxDepthRaw > 0f && Math.Abs(fall.ImpactY) * 0.02f > maxDepthRaw * 0.1f) ||
                (pitchDeg < -50f && speedUnitsPerSec > 8f);
            if (high) return fast ? DropEnvelopeState.TooHighAndTooFast : DropEnvelopeState.TooHigh;
            return fast ? DropEnvelopeState.TooFast : DropEnvelopeState.Ready;
        }

        internal static DropProjection ComputeTorpedoProjection(float altitudeUnits, float speedUnitsPerSec,
            float pitchDeg, float initialRunDistance, float runDistance, float wingSpanUnits,
            IList<float> laneOffsetsX, float gravity = 0.981f, float[] laneBuffer = null)
        {
            var result = Lanes(laneOffsetsX, wingSpanUnits, laneBuffer, true);
            var fall = new Fall(altitudeUnits, speedUnitsPerSec, pitchDeg, gravity);
            result.ZEntry = Math.Max(1.5f, fall.Horizontal * fall.Time);
            result.ZArm = result.ZEntry + (initialRunDistance > 1f ? initialRunDistance : 20f);
            float range = Math.Min(runDistance > 10f ? runDistance : 250f, 220f);
            result.ZFar = Math.Max(result.ZArm + 40f, result.ZEntry + range);
            return result;
        }

        internal static DropProjection ComputeSkipBombProjection(float altitudeUnits, float speedUnitsPerSec,
            float pitchDeg, float wingSpanUnits, IList<float> laneOffsetsX, float gravity = 0.981f,
            float[] laneBuffer = null, float[] impactBuffer = null)
        {
            var result = Lanes(laneOffsetsX, wingSpanUnits, laneBuffer, false);
            var fall = new Fall(altitudeUnits, speedUnitsPerSec, pitchDeg, gravity);
            result.ImpactsZ = impactBuffer != null && impactBuffer.Length >= 4 ? impactBuffer : new float[4];
            float vx = fall.Horizontal, vy = -fall.ImpactY;
            float z = vx * Math.Max(0f, fall.Time);
            result.ImpactsZ[0] = z;
            result.ImpactCount = 1;
            float impactPitch = (float)Math.Atan2(vy, Math.Max(vx, 0.001f)) / DegToRad;
            if (Math.Abs(impactPitch) < 45f)
            {
                // Mean reflection factors. Vertical velocity also loses the normal component.
                for (int i = 1; i <= 3; i++)
                {
                    vx *= 0.875f;
                    vy *= 0.875f * 0.55f;
                    float step = vx * (2f * vy / gravity);
                    if (step < 1.5f || z + step > 240f) break;
                    z += step;
                    result.ImpactsZ[result.ImpactCount++] = z;
                }
            }
            if (impactBuffer == null) Array.Resize(ref result.ImpactsZ, result.ImpactCount);
            return result;
        }

        private static DropProjection Lanes(IList<float> offsets, float span, float[] buffer, bool merge)
        {
            int count = offsets == null ? 0 : offsets.Count;
            float[] lanes = buffer != null && buffer.Length >= count ? buffer : new float[count];
            // Small formations. Sort a copy without allocating a comparer or touching the roster.
            for (int i = 0; i < count; i++)
            {
                float x = offsets[i];
                int j = i;
                while (j > 0 && lanes[j - 1] > x)
                {
                    lanes[j] = lanes[j - 1];
                    j--;
                }
                lanes[j] = x;
            }
            float pad = Math.Max(span * 0.55f, 1.8f);
            float left = (count == 0 ? 0f : lanes[0]) - pad;
            float right = (count == 0 ? 0f : lanes[count - 1]) + pad;
            int used = 0;
            for (int i = 0; i < count; i++)
                if (!merge || used == 0 || lanes[i] - lanes[used - 1] >= 0.15f)
                    lanes[used++] = lanes[i];
            if (buffer == null && used != count) Array.Resize(ref lanes, used);
            return new DropProjection { LaneOffsetsX = lanes, LaneCount = used, LeftX = left, RightX = right };
        }
    }
}
