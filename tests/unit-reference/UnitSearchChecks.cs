// Copyright (C) 2026 TsukimiYM | GPL-3.0-only with Host Application Linking Exception (see LICENSE and LICENSE-EXCEPTION.md)
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using WotsTrainer109A;

internal static class UnitSearchChecks
{
    private static int passed;

    private static void Check(bool ok, string label)
    {
        if (!ok) throw new Exception("FAIL " + label);
        passed++;
    }

    private static void Main()
    {
        var index = new UnitSearchMatcher();
        var names = new[] { "Belfast Castle", "Edinburgh", "Belfast", "谢菲尔德", "纽·卡斯尔", "New Castle" };
        index.Add(new SearchCandidate { PrefabId = "uk_cl_town", ClassName = "Town-class", ShipNames = names,
            NationIndex = 1, DesignationAbbr = "CL", DesignationName = "Light Cruiser" });
        index.Add(new SearchCandidate { PrefabId = "jp_A6M.2", ClassName = "零式・舰上 战斗机", NationIndex = 3,
            DesignationAbbr = "F", DesignationName = "Fighter" });
        index.Add(null);
        index.Add(new SearchCandidate { PrefabId = "" });
        Check(index.Search("TOWN CLASS").Single().MatchedInstanceIndex == -1, "class");
        for (int i = 0; i < names.Length; i++)
        {
            var hit = index.Search(names[i]).Single();
            Check(hit.MatchedInstanceIndex == i && hit.MatchedShipName == names[i], "ship " + i);
        }
        Check(index.Search("贝尔法斯特").Count == 0, "no invented alias");
        Check(index.Search("纽-卡　斯.尔").Single().MatchedInstanceIndex == 4, "CJK separators");
        Check(index.Search("new_caSTle").Single().MatchedInstanceIndex == 5, "English separators");
        Check(index.Search("零式舰上战斗机").Single().NationIndex == 3, "aircraft");
        Check(index.Search("jp-a6m_2").Single().PrefabId == "jp_A6M.2", "prefab");
        Check(index.Search("fighter").Single().DesignationAbbr == "F", "designation");
        Check(index.Search("belfast CL town").Single().MatchedInstanceIndex == 2, "multi-field");
        Check(index.Search("edinburgh belfast").Count == 0, "no cross-ship joins");
        Check(index.Search("town nonexistent").Count == 0, "all words required");
        Check(index.Search("edbrg").Single().MatchedInstanceIndex == 1, "subsequence");
        Check(index.Search("Belfost").Single().MatchedInstanceIndex == 2, "one replacement");
        Check(index.Search("Belfaast").Single().MatchedInstanceIndex == 0, "subsequence outranks typo");
        Check(index.Search("Belfaxst").Single().MatchedInstanceIndex == 2, "one insertion");
        Check(index.Search("Belfozt").Count == 0, "two replacements");
        Check(index.Search("CX").Count == 0, "no short approximate matches");
        foreach (string query in new string[] { null, "", "   ", "_-·.・", "　" })
            Check(index.Search(query).Count == 0, "empty query");
        Check(index.Search("town", limit: 0).Count == 0, "zero limit");

        index.Add(new SearchCandidate { PrefabId = "us_bb", ClassName = "North Carolina",
            ShipNames = new[] { "Washington", "North Carolina" } });
        Check(index.Search("north-carolina").Single().MatchedInstanceIndex == 1, "namesake ship");
        Check(index.Search("Washington").Single().MatchedInstanceIndex == 0, "same class, different ship");

        var ranked = new UnitSearchMatcher();
        string[] classes = { "abcd", "abcde", "abcdefg", "x-abcd", "xabcd", "xabxcd", "abxd" };
        foreach (string item in classes.Reverse())
            ranked.Add(new SearchCandidate { PrefabId = "id" + item, ClassName = item });
        var ordered = ranked.Search("abcd");
        Check(ordered.Select(h => h.ClassName).SequenceEqual(classes), "tier ordering and compactness");
        for (int i = 1; i < ordered.Count; i++)
            Check(ordered[i - 1].Score > ordered[i].Score, "descending " + i);
        ranked.Add(new SearchCandidate { PrefabId = "idabxd", ClassName = "abcd" });
        Check(ranked.Search("abcd").Count == classes.Length && ranked.Search("abcd")[0].ClassName == "abcd",
            "one highest-scoring hit per ID");

        var ties = new UnitSearchMatcher();
        for (int i = 0; i < 50; i++)
            ties.Add(new SearchCandidate { PrefabId = "item" + i, ClassName = "shared", NationIndex = i % 2,
                DesignationAbbr = i % 3 == 0 ? "DD" : "CA" });
        var stable = ties.Search("shared");
        Check(stable.Count == 40 && stable.Select(h => h.PrefabId).SequenceEqual(
            Enumerable.Range(0, 40).Select(i => "item" + i)), "default limit and stable ties");
        var boosted = ties.Search("shared", 1, "DD", 55);
        Check(boosted.Count == 50 && boosted[0].PrefabId == "item3", "cross-filter full pool");
        foreach (int i in new[] { 0, 1, 2, 3 })
            Check(boosted.Single(h => h.PrefabId == "item" + i).Score == stable[i].Score +
                (i % 2 == 1 ? 25 : 0) + (i % 3 == 0 ? 15 : 0), "boost " + i);
        Console.WriteLine("PASS {0} matcher checks", passed);
        int before = passed;
        Locales();
        Console.WriteLine("PASS {0} locale checks; {1} total", passed - before, passed);
    }

    private static void Locales()
    {
        var assembly = Assembly.GetExecutingAssembly();
        var expected = ("placeholder empty all usa britain australia japan germany italy france " +
            "sovietUnion netherlands canada poland finland thailand").Split(' ');
        foreach (string lang in "de en es fr ja ko ru zh-CN".Split(' '))
        {
            var seen = new HashSet<string>();
            using (var stream = assembly.GetManifestResourceStream("locales." + lang + ".lang"))
            using (var reader = new StreamReader(stream, new UTF8Encoding(false, true)))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    string[] pair = line.Split(new[] { '=' }, 2);
                    string key = pair[0].Trim();
                    if (!key.StartsWith("unitref.", StringComparison.Ordinal)) continue;
                    Check(pair.Length == 2 && pair[1].Trim().Length != 0 && seen.Add(key), lang + " " + key);
                }
            }
            Check(seen.SetEquals(expected.Select(key => "unitref." + key)), lang + " keys");
        }
    }
}
