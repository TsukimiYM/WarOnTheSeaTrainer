// Copyright (C) 2026 TsukimiYM | GPL-3.0-only with Host Application Linking Exception (see LICENSE and LICENSE-EXCEPTION.md)
using System;

namespace WotsExtendedTrainer
{
    // No Unity dependencies. The figure generator calls this same model in the Release DLL.
    internal static class DispersionModel
    {
        private const double DegreesToRadians = Math.PI / 180;

        internal static void ScaleRotation(double dx, double height, double dz, double speed, double gravity,
            double baseElevation, double spreadYaw, double spreadPitch, int family, double spreadPercent, double sigma,
            ref float pitch, ref float yaw, double groupMaxKm)
        {
            double range = Math.Sqrt(dx * dx + dz * dz);
            double v2 = speed * speed;
            if (!(range > 0 && speed > 0 && gravity > 0) ||
                !TryElevation(range, height, v2, gravity, out _)) return;

            double baseYaw = Math.Atan2(dx, dz);
            double yawSpan = Math.Abs(spreadYaw) * DegreesToRadians;
            double pitchLo = (baseElevation - Math.Abs(spreadPitch)) * DegreesToRadians;
            double pitchHi = (baseElevation + Math.Abs(spreadPitch)) * DegreesToRadians;
            if (!(yawSpan > 0 && yawSpan < Math.PI / 2 && pitchLo < pitchHi &&
                  pitchLo > -Math.PI / 2 && pitchHi < Math.PI / 2)) return;
            // Use Unity's float centre angles. Include the float addition's rounding
            // in the input span, so edge draws need no component-wise clipping.
            float centre = (float)baseYaw * 57.29578f;
            double delta = Math.IEEERemainder((double)yaw - centre, 360.0);
            double ux = delta / (Math.Abs(spreadYaw) + Math.Abs(yaw) * 6e-8);
            double uz = (-pitch - baseElevation) / (Math.Abs(spreadPitch) + Math.Abs(pitch) * 6e-8);
            if (!(Math.Abs(ux) <= 1 && Math.Abs(uz) <= 1)) return;
            // WOTS display conversion (Map/Utilities): 100 scene units = 1 displayed km.
            // Sample exactly the same game-space footprint that the offline figure uses.
            double x, z;
            ArcadeSpread.SampleAtGroupRange(family, range / 100.0, groupMaxKm, ux, uz, spreadPercent, sigma, out x, out z);
            x *= .1; z *= .1; // displayed metres -> scene units

            // A transformed sample near maximum range may be unreachable.
            // In that case leave the original valid rotation intact.
            double angle;
            if (!TryElevation(Math.Sqrt(x * x + (range + z) * (range + z)), height, v2, gravity, out angle)) return;
            pitch = (float)(-angle / DegreesToRadians);
            yaw = (float)((baseYaw + Math.Atan2(x, range + z)) / DegreesToRadians);
        }

        private static bool TryElevation(double distance, double height, double speedSquared, double gravity, out double angle)
        {
            double discriminant = speedSquared * speedSquared - gravity *
                (gravity * distance * distance + 2 * height * speedSquared);
            angle = 0;
            if (!(distance > 0 && discriminant >= 0)) return false;
            angle = Math.Atan((speedSquared - Math.Sqrt(discriminant)) / (gravity * distance));
            return true;
        }

    }
}
