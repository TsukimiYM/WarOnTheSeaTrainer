// Copyright (C) 2026 TsukimiYM | GPL-3.0-only with Host Application Linking Exception (see LICENSE and LICENSE-EXCEPTION.md)
using System;

namespace WotsExtendedTrainer
{
    // Dimensionless arcade RNG + UI display quantities only. No scene/weapon dependencies.
    internal static class ArcadeSpread
    {
        private static readonly double[] Slopes = { 7.2, 10, 10, 9.8, 11.9, 8.4, 6.9, 7.5, 7.5, 9.8 };
        private static readonly double[] Intercepts = { 84, 60, 60, 66, 33, 48, 33, 15, 15, 66 };
        private static readonly float[] Sigmas = { 2.1f, 1.9f, 1.9f, 1.5f, 1.8f, 2.05f, 2.05f, 2f, 2.05f, 1.8f };
        internal static float DefaultSigma(int profile) { return Sigmas[profile]; }

        internal static int Family(string nation, string subtype, string id)
        {
            if (String.Equals(id, "agir", StringComparison.OrdinalIgnoreCase)) return 6;
            if (String.IsNullOrEmpty(nation) && !String.IsNullOrEmpty(id))
            {
                int k = id.StartsWith("notw_", StringComparison.OrdinalIgnoreCase) ? 5 : 0;
                if (Starts(id, k, "usn_")) nation = "usa";
                else if (Starts(id, k, "ijn_")) nation = "japan";
                else if (Starts(id, k, "mn_")) nation = "france";
            }
            if (Eq(subtype, "Battleship"))
            {
                if (Eq(nation, "japan")) return 0;
                if (Eq(nation, "usa")) return 2;
                if (Eq(nation, "italy")) return 3;
                if (Eq(nation, "france")) return 9;
                if (Eq(nation, "sovietUnion")) return 4;
                return 1;
            }
            if (Eq(subtype, "Battlecruiser")) return 5;
            if (Eq(subtype, "Heavy_Cruiser") && Eq(nation, "japan")) return 8;
            if (Eq(subtype, "Destroyer") || Eq(subtype, "Destroyer_Escort")) return 7;
            // Remaining surface units with an eligible manual primary use the ordinary cruiser preset.
            return 6;
        }

        private static bool Eq(string a, string b) { return String.Equals(a, b, StringComparison.OrdinalIgnoreCase); }
        private static bool Starts(string text, int at, string prefix)
        {
            return at + prefix.Length <= text.Length &&
                String.Compare(text, at, prefix, 0, prefix.Length, StringComparison.OrdinalIgnoreCase) == 0;
        }

        // Full displayed horizontal width, not an ellipse semiaxis.
        internal static double Width(int profile, double rangeKm)
        {
            if ((uint)profile >= (uint)Slopes.Length || !(rangeKm > 0) || Double.IsInfinity(rangeKm)) return 0;
            double taper = profile <= 4 || profile == 9 ? 5.0 : 4.0;
            double w = Slopes[profile] * rangeKm + Intercepts[profile] * Math.Min(rangeKm / taper, 1.0);
            return profile == 2 ? w * .89 : w;
        }

        // WG live 0.15.11.0 game-client display: max range and 3 normalized
        // vertical coefficients, split at the indicated fraction of the game range.
        // This is a FLAT arcade scatter pattern. It does not reproduce the other
        // game's 3-D projection, proprietary RNG, lock-state or accuracy buffs.
        private static readonly double[] MaxKm = { 26.6, 23.6, 23.6, 19.9, 21.3, 19.0, 15.8, 11.4, 16.2, 25.3 };
        private static readonly double[] AtZero = { .2, .2, .2, .2, .25, .2, .2, .2, .2, .2 };
        private static readonly double[] Fraction = { .5, .5, .5, .67, .60, .5, .5, .5, .5, .5 };
        private static readonly double[] AtBreak = { .6, .5, .5, .45, .4, .5, .5, .5, .5, .5 };
        private static readonly double[] AtMax = { .8, .6, .6, .9, .75, .6, .6, .6, .6, .6 };

        // Reference-only path (e.g. comparing the fixed WoWS profile offline).
        internal static double Depth(int profile, double rangeKm)
        {
            return DepthAtGroupRange(profile, rangeKm, 0);
        }

        // Current WOTS group's read-only UI range; missing/non-finite data uses the profile reference.
        internal static double DepthAtGroupRange(int profile, double rangeKm, double groupMaxKm)
        {
            double width = Width(profile, rangeKm);
            if (!(width > 0)) return 0;
            // Cap the normalized curve, not the horizontal display width.
            double maxKm = groupMaxKm > 0 && !Double.IsInfinity(groupMaxKm) ? groupMaxKm : MaxKm[profile];
            double t = Math.Min(1.0, rangeKm / maxKm), split = Fraction[profile];
            double aspect = t <= split ?
                AtZero[profile] + (AtBreak[profile] - AtZero[profile]) * (t / split) :
                AtBreak[profile] + (AtMax[profile] - AtBreak[profile]) * ((t - split) / (1 - split));
            return width * aspect;
        }

        // Concentric square -> disk (preserves independent uniform ranks); then truncate
        // a circular 2-D normal to the unit disk. Sigma changes density, not boundaries.
        // No new Unity random draws. A centred input is a centred output.
        internal static void Sample(int profile, double rangeKm, double u, double v,
            double spreadPercent, double sigma, out double x, out double y)
        {
            SampleAtGroupRange(profile, rangeKm, 0, u, v, spreadPercent, sigma, out x, out y);
        }

        internal static void SampleAtGroupRange(int profile, double rangeKm, double groupMaxKm, double u, double v,
            double spreadPercent, double sigma, out double x, out double y)
        {
            x = y = 0;
            if (!(Math.Abs(u) <= 1 && Math.Abs(v) <= 1 && spreadPercent >= 10 && spreadPercent <= 300 &&
                  sigma >= .1 && sigma <= 4) || (u == 0 && v == 0)) return;
            double w = Width(profile, rangeKm);
            if (!(w > 0)) return;
            double r, a;
            if (Math.Abs(u) > Math.Abs(v)) { r = u; a = (Math.PI / 4) * v / u; }
            else { r = v; a = Math.PI / 2 - (Math.PI / 4) * u / v; }
            double t = .5 * sigma * sigma;
            double rho = Math.Sign(r) * Math.Sqrt(Math.Min(1.0, -Math.Log(1.0 - r*r*(1.0-Math.Exp(-t))) / t));
            double scale = spreadPercent / 200;
            x = w * scale * rho * Math.Cos(a);
            y = DepthAtGroupRange(profile, rangeKm, groupMaxKm) * scale * rho * Math.Sin(a);
        }
    }
}
