using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx.Configuration;
using HarmonyLib;

namespace WotsTrainer109A
{
    internal static class PlayerAirDefense
    {
        internal static bool Enabled;
        internal static ConfigEntry<float> Accuracy;

        internal static void Install(Harmony h, ConfigFile config)
        {
            Accuracy = config.Bind("Combat", "playerUSAAAccuracy", 1.8f,
                new ConfigDescription("对空随机误差的缩减倍率，不改变伤害。", new AcceptableValueRange<float>(1f, 3f)));
            h.Patch(AccessTools.Method(typeof(WeaponAAA), "UpdateMounts", new[] { typeof(float) }),
                transpiler: new HarmonyMethod(typeof(PlayerAirDefense), "ParticleAim"));
            h.Patch(ModuleProbe.ResolveSpawnAmmoIterator(),
                transpiler: new HarmonyMethod(typeof(PlayerAirDefense), "AirShells"));
            h.Patch(AccessTools.Method(typeof(EngagementManager), "ClearEngagementScene", Type.EmptyTypes),
                prefix: new HarmonyMethod(typeof(PlayerAirDefense), "ResetForBattle"));
        }

        private static void ResetForBattle() { Enabled = false; }

        private static bool AmericanHull(string id, string nation, int nationIndex)
        {
            // Country.usa is also the default value on unregistered hulls.
            if (nationIndex != (int)Country.usa) return false;
            if (!String.IsNullOrEmpty(nation))
                return String.Equals(nation, Country.usa.ToString(), StringComparison.OrdinalIgnoreCase) ||
                       String.Equals(nation, "USN", StringComparison.OrdinalIgnoreCase);
            if (String.IsNullOrEmpty(id)) return false;
            if (id.StartsWith("notw_", StringComparison.OrdinalIgnoreCase)) id = id.Substring(5);
            return id.StartsWith("usn_", StringComparison.OrdinalIgnoreCase);
        }

        private static bool Applies(Unit unit)
        {
            if (!Enabled || unit == null || unit.faction != Faction.Player || unit.unitSea == null ||
                unit.unitData == null || unit.unitData.unitType != UnitType.Sea) return false;
            var catalog = EngagementManager.instance;
            string id = unit.name;
            UnitListData entry;
            string nation = catalog != null && catalog.unitSeaDictionary != null && !String.IsNullOrEmpty(id) &&
                catalog.unitSeaDictionary.TryGetValue(id, out entry) && entry != null ? entry.nation : null;
            return AmericanHull(id, nation, unit.unitData.nationIndex);
        }

        private static float Narrow(float sample, float center)
        {
            float factor = Accuracy.Value;
            return factor > 1f ? center + (sample - center) / factor : sample;
        }

        private static float ParticleSample(float sample, WeaponAAA weapon, int index)
        {
            if (!Enabled || sample <= 0f) return sample;
            var target = weapon.targetUnits[index];
            return target != null && target.unitAir != null && Applies(weapon.parentUnit) ? Narrow(sample, 80f) : sample;
        }

        // Adjust the sample as it is copied into the aiming job, on the main thread.
        // The stored sample remains vanilla, including when tracking surface targets.
        private static IEnumerable<CodeInstruction> ParticleAim(IEnumerable<CodeInstruction> instructions)
        {
            var code = new List<CodeInstruction>(instructions);
            var offset = AccessTools.Field(typeof(WeaponAAA), "offset");
            int site = code.FindLastIndex(i => i.LoadsField(offset));
            if (site < 0 || site + 2 >= code.Count || !code[site + 1].IsLdloc() || code[site + 2].opcode != OpCodes.Ldelem_R4)
                throw new InvalidOperationException("WeaponAAA offset read changed.");
            var index = code[site + 1];
            code.InsertRange(site + 3, new[] {
                new CodeInstruction(OpCodes.Ldarg_0), new CodeInstruction(index.opcode, index.operand),
                new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(PlayerAirDefense), "ParticleSample"))
            });
            return code;
        }

        private static float ShellSample(float sample, WeaponMount mount, float center)
        {
            return Applies(mount.parentUnit) ? Narrow(sample, center) : sample;
        }

        // Match only the airTarget branch of the live SpawnAmmo iterator. Other shell
        // modes, including ManualDispersion's surface-fire adjustment, remain untouched.
        private static IEnumerable<CodeInstruction> AirShells(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            var code = new List<CodeInstruction>(instructions);
            var state = original.DeclaringType;
            var mount = AccessTools.Field(state, "<>4__this");
            var flag = AccessTools.Field(state, "airTarget");
            var mark = AccessTools.Field(typeof(Ammunition), "airTarget");
            var range = AccessTools.Method(typeof(UnityEngine.Random), "Range", new[] { typeof(float), typeof(float) });
            int start = code.FindIndex(i => i.LoadsField(flag));
            int end = code.FindIndex(i => i.StoresField(mark));
            if (start < 0 || end <= start || mount == null || mount.FieldType != typeof(WeaponMount))
                throw new InvalidOperationException("SpawnAmmo air branch changed.");
            float[] low = { -2f, -1f, 0.9f }, high = { 2f, 1f, 1.1f };
            var sites = new List<int>();
            for (int i = start + 3; i < end; ++i)
            {
                if (!code[i].Calls(range)) continue;
                int n = sites.Count;
                if (n >= 3 || !code[i - 2].LoadsConstant(low[n]) || !code[i - 1].LoadsConstant(high[n]))
                    throw new InvalidOperationException("Unexpected air dispersion sample.");
                sites.Add(i);
            }
            if (sites.Count != 3) throw new InvalidOperationException("Incomplete air dispersion branch.");
            for (int n = 2; n >= 0; --n)
                code.InsertRange(sites[n] + 1, new[] {
                    new CodeInstruction(OpCodes.Ldarg_0), new CodeInstruction(OpCodes.Ldfld, mount),
                    new CodeInstruction(OpCodes.Ldc_R4, n == 2 ? 1f : 0f),
                    new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(PlayerAirDefense), "ShellSample"))
                });
            return code;
        }
    }
}
