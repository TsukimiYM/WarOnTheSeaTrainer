// Copyright (C) 2026 TsukimiYM | GPL-3.0-only with Host Application Linking Exception (see LICENSE and LICENSE-EXCEPTION.md)
using System;
using System.Collections.Generic;
using System.Text;

namespace WotsTrainer109A
{
    internal sealed class SearchCandidate
    {
        internal string PrefabId, ClassName, DesignationAbbr, DesignationName;
        internal int NationIndex;
        internal IList<string> ShipNames;
    }

    internal sealed class SearchHit
    {
        internal string PrefabId, ClassName, DesignationAbbr, MatchedShipName;
        internal int NationIndex, Score, MatchedInstanceIndex = -1;
        internal int Order;
    }

    // Build the normalized index once per catalogue, not once per keystroke.
    internal sealed class UnitSearchMatcher
    {
        private sealed class Field
        {
            internal readonly string Text;
            internal readonly bool[] Boundary;

            internal Field(string raw)
            {
                raw = raw ?? String.Empty;
                var buffer = new StringBuilder(raw.Length);
                Boundary = new bool[raw.Length];
                bool start = true;
                foreach (char c in raw)
                {
                    if (Char.IsWhiteSpace(c) || "_-.·・".IndexOf(c) >= 0) { start = true; continue; }
                    Boundary[buffer.Length] = start;
                    buffer.Append(Char.ToUpperInvariant(c));
                    start = false;
                }
                Text = buffer.ToString();
            }

            internal int Match(string term)
            {
                if (Text.Length == 0) return 0;
                if (Text == term) return 6000;
                int coverage = 300 * term.Length / Text.Length;
                int pos = Text.IndexOf(term, StringComparison.Ordinal);
                if (pos == 0) return 5000 + coverage;
                if (pos > 0)
                {
                    for (int i = pos; i >= 0; i = Text.IndexOf(term, i + 1, StringComparison.Ordinal))
                        if (Boundary[i]) return 4000 + coverage + 200 / (1 + i);
                    return 3000 + coverage + 200 / (1 + pos);
                }

                int first = -1, previous = -2, bonus = 0, matched = 0;
                for (int i = 0; i < Text.Length; i++)
                {
                    if (Text[i] != term[matched]) continue;
                    if (first < 0) first = i;
                    if (i == previous + 1) bonus += 160;
                    if (Boundary[i]) bonus += 120;
                    previous = i;
                    if (++matched == term.Length)
                        return 2000 + bonus / matched + 300 * matched / (i - first + 1);
                }
                return term.Length >= 3 && OneEdit(term, Text) ? 1000 : 0;
            }

            private static bool OneEdit(string a, string b)
            {
                if (Math.Abs(a.Length - b.Length) > 1) return false;
                int i = 0, j = 0;
                bool edited = false;
                while (i < a.Length && j < b.Length)
                {
                    if (a[i] == b[j]) { i++; j++; continue; }
                    if (edited) return false;
                    edited = true;
                    if (a.Length >= b.Length) i++;
                    if (b.Length >= a.Length) j++;
                }
                return true;
            }
        }

        private sealed class Entry
        {
            internal SearchCandidate Candidate;
            internal Field Class, Id, Abbr, Type;
            internal Field[] Ships;
        }

        private readonly List<Entry> entries = new List<Entry>();

        internal void Add(SearchCandidate item)
        {
            if (item == null || String.IsNullOrEmpty(item.PrefabId)) return;
            var ships = new Field[item.ShipNames == null ? 0 : item.ShipNames.Count];
            for (int i = 0; i < ships.Length; i++) ships[i] = new Field(item.ShipNames[i]);
            entries.Add(new Entry { Candidate = item, Class = new Field(item.ClassName),
                Id = new Field(item.PrefabId), Abbr = new Field(item.DesignationAbbr),
                Type = new Field(item.DesignationName), Ships = ships });
        }

        internal List<SearchHit> Search(string query, int nation = -1, string designation = null, int limit = 40)
        {
            var results = new List<SearchHit>();
            if (String.IsNullOrEmpty(query) || limit <= 0) return results;
            var terms = new List<string>();
            foreach (string part in query.Split((char[])null, StringSplitOptions.RemoveEmptyEntries))
            {
                string token = new Field(part).Text;
                if (token.Length > 0) terms.Add(token);
            }
            if (terms.Count == 0) return results;
            string whole = new Field(query).Text;
            var common = new int[terms.Count];
            var unique = new Dictionary<string, SearchHit>(StringComparer.OrdinalIgnoreCase);
            for (int order = 0; order < entries.Count; order++)
            {
                Entry entry = entries[order];
                SearchCandidate item = entry.Candidate;
                for (int t = 0; t < terms.Count; t++)
                {
                    string word = terms[t];
                    common[t] = Math.Max(Math.Max(entry.Class.Match(word), entry.Id.Match(word)),
                        Math.Max(entry.Abbr.Match(word), entry.Type.Match(word)));
                }
                int best = Score(terms, common, null);
                if (whole == entry.Class.Text || whole == entry.Id.Text) best = 6000;
                int shipIndex = -1;
                // All terms may share class/type metadata, but never combine two different ships.
                for (int i = 0; i < entry.Ships.Length; i++)
                {
                    Field ship = entry.Ships[i];
                    // A class and its lead ship often have the same name.
                    if (whole == ship.Text) { best = 6000; shipIndex = i; break; }
                    if (best == 6000) continue;
                    int score = Score(terms, common, ship);
                    if (score > best) { best = score; shipIndex = i; }
                }
                if (best == 0) continue;
                if (nation >= 0 && nation == item.NationIndex) best += 25;
                if (!String.IsNullOrEmpty(designation) && designation == item.DesignationAbbr) best += 15;
                SearchHit hit;
                if (!unique.TryGetValue(item.PrefabId, out hit))
                {
                    hit = new SearchHit { PrefabId = item.PrefabId, Order = order };
                    unique.Add(item.PrefabId, hit);
                    results.Add(hit);
                }
                if (best <= hit.Score) continue;
                hit.Score = best;
                hit.ClassName = item.ClassName;
                hit.NationIndex = item.NationIndex;
                hit.DesignationAbbr = item.DesignationAbbr;
                hit.MatchedInstanceIndex = shipIndex;
                hit.MatchedShipName = shipIndex < 0 ? null : item.ShipNames[shipIndex];
            }
            results.Sort(delegate(SearchHit a, SearchHit b)
            {
                return a.Score != b.Score ? b.Score.CompareTo(a.Score) : a.Order.CompareTo(b.Order);
            });
            if (results.Count > limit) results.RemoveRange(limit, results.Count - limit);
            return results;
        }

        private static int Score(List<string> terms, int[] common, Field ship)
        {
            int total = 0;
            for (int t = 0; t < terms.Count; t++)
            {
                int score = ship == null ? common[t] : Math.Max(common[t], ship.Match(terms[t]));
                if (score == 0) return 0;
                total += score;
            }
            return total / terms.Count;
        }
    }
}
