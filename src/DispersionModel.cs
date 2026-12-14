using System;

namespace WotsExtendedTrainer
{
    // No Unity dependencies. The figure generator calls this same model in the Release DLL.
    internal static class DispersionModel
    {
        internal static readonly int[] ReferenceMetres = { 15000, 14000, 13000, 12000, 9000, 13000 };
        // Reference hull for the broadside, centre-aimed calibration in the demo.
        internal static readonly int[] HullLength = { 240, 195, 195, 195, 115, 195 };
        internal static readonly int[] HullBeam = { 35, 20, 20, 20, 11, 20 };
        internal const double NearMetres = 12;
        // Base full diameters in metres. The editable percentage scales both
        // dimensions together, preserving the character of each profile.
        internal static readonly float[,,] Defaults =
        {
            { {724,130}, {638,125}, {454,104}, {407,100}, {246,70}, {297,139} }, // USA
            { {157,434}, {420,164}, {342,135}, {305,122}, {181,77}, {302,141} }, // Japan
            { {510,198}, {451,176}, {349,138}, {315,126}, {193,83}, {308,144} }, // Atlantic
            { {800,157}, {651,133}, {487,111}, {419,101}, {249,69}, {326,153} }, // Germany
            { {170,444}, {162,355}, {149,251}, {136,217}, {81,127}, {328,153} }  // France
        };
        internal static readonly float[,] DefaultRates =
        {
            {20.6f, 21f,   25.5f, 25.5f, 35f,   29.65f},
            {18f,   24f,   26f,   27.5f, 42f,   28.83f},
            {19.2f, 21f,   25f,   26f,   37.5f, 27.78f},
            {15.9f, 19.5f, 22.5f, 24.5f, 35f,   24.97f},
            {17.5f, 20f,   23f,   25f,   36f,   24.83f}
        };

        private const double DegreesToRadians = Math.PI / 180;
        private const double FillPower = 0.55;

        // Called on configuration changes, never per shot. Trace the hull
        // (2x/L)^4 + (2z/B)^2 = 1 plus its 12 m outward normal. In normalized
        // ellipse coordinates the radial CDF is min(1, radius^(1/FillPower)).
        // Integrate it over one quadrant and invert for the requested percentage.
        internal static double DiameterScale(int kind, double width, double depth, double percent)
        {
            if (!(percent > 0 && percent <= 100 && width > 0 && depth > 0)) return 0;
            const int steps = 1024;
            double length = HullLength[kind], beam = HullBeam[kind];
            var powers = new double[steps + 1];
            var weights = new double[steps + 1];
            double previous = 0, upper = 0;
            for (int i = 0; i <= steps; i++)
            {
                double theta = i * (Math.PI / 2 / steps);
                double u = Math.Cos(theta), v = Math.Sin(theta) * Math.Sqrt(1 + u * u);
                double gx = 2 * u * u * u / length, gz = v / beam;
                double pad = NearMetres / Math.Sqrt(gx * gx + gz * gz);
                double x = (length * u + 2 * pad * gx) / width;
                double z = (beam * v + 2 * pad * gz) / depth;
                double angle = Math.Atan2(z, x);
                powers[i] = Math.Pow(x * x + z * z, 0.5 / FillPower);
                upper = Math.Max(upper, 1 / powers[i]);
                if (i > 0)
                {
                    double weight = (angle - previous) / Math.PI;
                    weights[i - 1] += weight;
                    weights[i] = weight;
                }
                previous = angle;
            }

            // Search in inverse powers of the scale so the inner loop is linear.
            double lower = 0;
            for (int pass = 0; pass < 40; pass++)
            {
                double test = (lower + upper) / 2, sum = 0;
                for (int i = 0; i <= steps; i++)
                    sum += weights[i] * Math.Min(1, powers[i] * test);
                if (sum * 100 < percent) lower = test;
                else upper = test;
            }
            return Math.Pow(upper, -FillPower);
        }

        // SpawnAmmo samples independent uniform yaw and pitch offsets. Recover their
        // percentiles before projection, which would correlate the two axes. The
        // signed uniform rank is 2*CDF-1. Convert it to a standard normal score.
        // Leave room for the inclusive endpoints of Unity Random.Range.
        private static double NormalScore(double fraction)
        {
            const double a = 0.147;
            double log = Math.Log(1 - 0.999999 * fraction * fraction);
            double b = 2 / (Math.PI * a) + log / 2;
            return Math.Sign(fraction) * Math.Sqrt(2 * (Math.Sqrt(b * b - log / a) - b));
        }

        internal static void ScaleRotation(double dx, double height, double dz, double speed, double gravity,
            double baseElevation, double spreadYaw, double spreadPitch, int kind, double fullWidth, double fullDepth,
            ref float pitch, ref float yaw)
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
            double optimalPitch = Math.Atan2(speed, Math.Sqrt(Math.Max(0, v2 - 2 * gravity * height)));
            double minRadius = Math.Min(LandingRange(pitchLo, speed, gravity, height),
                                        LandingRange(pitchHi, speed, gravity, height));
            double maxRadius = LandingRange(Math.Max(pitchLo, Math.Min(optimalPitch, pitchHi)), speed, gravity, height);

            // The native angular rectangle projects onto an annular sector. Both
            // areas are in game units squared. Each configured diameter is measured
            // in metres at the reference distance, so the metre factors cancel.
            double scale = range / (2.0 * ReferenceMetres[kind]);
            double a = fullWidth * scale, b = fullDepth * scale;
            double nativeArea = yawSpan * (maxRadius - minRadius) * (maxRadius + minRadius);
            if (!(nativeArea > Math.PI * a * b)) return;

            // Use Unity's float centre angles. Include the float addition's rounding
            // in the input span, so edge draws need no component-wise clipping.
            float centre = (float)baseYaw * 57.29578f;
            double delta = Math.IEEERemainder((double)yaw - centre, 360.0);
            double ux = delta / (Math.Abs(spreadYaw) + Math.Abs(yaw) * 6e-8);
            double uz = (-pitch - baseElevation) / (Math.Abs(spreadPitch) + Math.Abs(pitch) * 6e-8);
            if (!(Math.Abs(ux) <= 1 && Math.Abs(uz) <= 1)) return;
            double zx = NormalScore(ux), zz = NormalScore(uz);
            double r2 = zx * zx + zz * zz;
            // Rayleigh CDF followed by a slightly centre-weighted disk map.
            // No new random draws, and the centre has a well-defined zero offset.
            double u = 1 - Math.Exp(-0.5 * r2);
            double factor = r2 > 0 ? Math.Pow(u, FillPower) / Math.Sqrt(r2) : 0;
            double x = a * factor * zx;
            double z = b * factor * zz;

            // A transformed sample near maximum range may be unreachable.
            // In that case leave the original valid rotation intact.
            double angle;
            if (!TryElevation(Math.Sqrt(x * x + (range + z) * (range + z)), height, v2, gravity, out angle)) return;
            pitch = (float)(-angle / DegreesToRadians);
            yaw = (float)((baseYaw + Math.Atan2(x, range + z)) / DegreesToRadians);
        }

        private static double LandingRange(double elevation, double speed, double gravity, double height)
        {
            double vertical = speed * Math.Sin(elevation);
            double discriminant = vertical * vertical - 2 * gravity * height;
            if (discriminant < 0) return 0;
            double time = (vertical + Math.Sqrt(discriminant)) / gravity;
            return time > 0 ? speed * Math.Cos(elevation) * time : 0;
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
