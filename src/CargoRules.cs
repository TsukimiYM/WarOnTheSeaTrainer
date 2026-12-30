// SPDX-License-Identifier: GPL-3.0-only WITH LicenseRef-Host-Application-Linking-Exception
using System;
using System.Collections.Generic;
using System.Globalization;

namespace WotsTrainer109A
{
    // Pure transition for one native cargo-row click. Never accepts or modifies a shore inventory.
    internal static class CargoRules
    {
        internal static bool TryChange(string encoded, IList<int> limits, int row, bool partial, out List<int> after)
        {
            after = null;
            if (encoded == null || limits == null || limits.Count != 4 || row < 0 || row >= 4 || limits[row] <= 0) return false;
            string[] parts = encoded.Split('|');
            if (parts.Length != 4) return false;
            var values = new List<int>(4);
            for (int i = 0; i < parts.Length; ++i)
            {
                int value;
                if (limits[i] < 0 || !Int32.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out value)) return false;
                if (i != row && value != 0) return false;  // same single-kind rule as the native panel
                values.Add(value);
            }
            int old = values[row], capacity = limits[row];
            if (old == 0)
            {
                if (partial) return false;                 // native partial button is only available for unloading
                values[row] = capacity;
            }
            else
            {
                // Already-over-capacity modded saves: never erase an unselected quantity when partly unloading.
                int removal = partial ? Math.Min(old, capacity / 10) : old;
                if (removal == 0) return false;             // native integer-division behaviour
                values[row] = old - removal;
            }
            after = values;
            return true;
        }
    }
}
