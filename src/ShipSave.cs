// Copyright (C) 2026 TsukimiYM | GPL-3.0-only with Host Application Linking Exception (see LICENSE and LICENSE-EXCEPTION.md)
using System;
using System.Collections.Generic;

using UnityEngine;

namespace WotsTrainer109A
{
    // The game has already parsed the campaign. Slice only its top-level extension,
    // leaving all numbers, escaped embedded JSON and unknown game fields untouched.
    internal static class ShipSave
    {
        private const string Key = "\"wotsTrainer109AShips\"";

        private static int SkipSpace(string s, int i)
        {
            while (i < s.Length && Char.IsWhiteSpace(s[i])) i++;
            return i;
        }

        private static int EndString(string s, int i)
        {
            while (++i < s.Length)
            {
                if (s[i] == '\\') i++;
                else if (s[i] == '"') return i + 1;
            }
            throw new FormatException("Unterminated JSON string");
        }

        private static int FindArray(string s)
        {
            if (s.IndexOf(Key, StringComparison.Ordinal) < 0) return -1;
            int depth = 0;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '{' || c == '[') depth++;
                else if (c == '}' || c == ']') depth--;
                else if (c == '"')
                {
                    int end = EndString(s, i);
                    if (depth == 1 && end - i == Key.Length && String.CompareOrdinal(s, i, Key, 0, Key.Length) == 0)
                    {
                        int colon = SkipSpace(s, end);
                        if (colon < s.Length && s[colon] == ':') return SkipSpace(s, colon + 1);
                    }
                    i = end - 1;
                }
            }
            return -1;
        }

        private static ShipEdit Decode(string row)
        {
            var ship = new ShipEdit { instance = -1 };
            JsonUtility.FromJsonOverwrite(row, ship);
            if (String.IsNullOrEmpty(ship.prefab) || ship.instance < 0)
                throw new FormatException("Missing Trainer ship identity");
            int n = ship.aircraftTypes == null ? 0 : ship.aircraftTypes.Count;
            if (n != (ship.aircraftCapacity == null ? 0 : ship.aircraftCapacity.Count))
                throw new FormatException("Unpaired Trainer aircraft fields");
            // Unity serializes null lists as []. A name-only edit must use the hull's air wing.
            if (n == 0) { ship.aircraftTypes = null; ship.aircraftCapacity = null; }
            return ship;
        }

        internal static List<ShipEdit> Read(string json)
        {
            var ships = new List<ShipEdit>();
            if (String.IsNullOrEmpty(json)) return ships;
            int i = FindArray(json);
            if (i < 0) return ships;
            if (i >= json.Length || json[i] != '[') throw new FormatException("Expected Trainer ship array");
            i = SkipSpace(json, i + 1);
            if (i < json.Length && json[i] == ']') return ships;
            while (i < json.Length && json[i] == '{')
            {
                int start = i, depth = 1;
                while (++i < json.Length && depth > 0)
                {
                    if (json[i] == '"') i = EndString(json, i) - 1;
                    else if (json[i] == '{') depth++;
                    else if (json[i] == '}') depth--;
                }
                if (depth != 0) break;
                ships.Add(Decode(json.Substring(start, i - start)));
                i = SkipSpace(json, i);
                if (i < json.Length && json[i] == ']') return ships;
                if (i >= json.Length || json[i] != ',') break;
                i = SkipSpace(json, i + 1);
            }
            throw new FormatException("Invalid Trainer ship array");
        }

        internal static string Append(string json, List<ShipEdit> ships)
        {
            if (ships.Count == 0) return json;
            // Unity 5.6 emits {} for a plugin wrapper containing List<ShipEdit>.
            // Serialize each flat record instead. Fail before SaveCampaign opens the file.
            string root = json.Trim();
            if (root.Length < 2 || root[0] != '{' || root[root.Length-1] != '}' || FindArray(root) >= 0)
                throw new FormatException("Expected a native campaign object");
            var rows = new string[ships.Count];
            for (int i = 0; i < ships.Count; i++)
            {
                ShipEdit ship = ships[i];
                string row = JsonUtility.ToJson(ship);
                ShipEdit check = Decode(row);
                if (check.prefab != ship.prefab || check.instance != ship.instance ||
                    check.displayName != (ship.displayName ?? String.Empty) ||
                    check.paintPrefab != (ship.paintPrefab ?? String.Empty) || check.paintIndex != ship.paintIndex ||
                    !Equal(check.aircraftTypes, ship.aircraftTypes) || !Equal(check.aircraftCapacity, ship.aircraftCapacity))
                    throw new FormatException("Trainer ship failed round-trip validation");
                rows[i] = row;
            }
            int end = json.LastIndexOf('}');
            string separator = SkipSpace(root, 1) == root.Length-1 ? "" : ",";
            string result = json.Insert(end, separator + Key + ":[" + String.Join(",", rows) + "]");
            // The same parser used by SetupCampaign must accept the complete first line.
            JsonUtility.FromJsonOverwrite(result, new ShipEdit());
            return result;
        }

        private static bool Equal<T>(List<T> a, List<T> b)
        {
            if (a == null || b == null) return a == b;
            if (a.Count != b.Count) return false;
            for (int i = 0; i < a.Count; i++)
                if (!EqualityComparer<T>.Default.Equals(a[i], b[i])) return false;
            return true;
        }
    }
}
