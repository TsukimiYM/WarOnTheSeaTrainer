// Copyright (C) 2026 TsukimiYM | GPL-3.0-only with Host Application Linking Exception (see LICENSE and LICENSE-EXCEPTION.md)
using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace WotsTrainer109A
{
    internal static class ManualDispersion
    {
        internal static readonly string[] ProfileKeys = {
            "JapanBB", "StandardBB", "USBB", "MediterraneanBB", "SovietBB",
            "LargeCruiser", "Cruiser", "Destroyer", "JapanCA", "FrenchBB"
        };
        internal static bool Enabled;
        private static readonly ConfigEntry<float>[] widths = new ConfigEntry<float>[ProfileKeys.Length];
        private static readonly ConfigEntry<float>[] sigmas = new ConfigEntry<float>[ProfileKeys.Length];
        private static ConfigFile settings;
        private static readonly string[] NationNames = Enum.GetNames(typeof(Country));
        private static readonly string[] SubtypeNames = Enum.GetNames(typeof(UnitSubType));

        internal static void Install(Harmony harmony, ConfigFile config)
        {
            Cleanup();
            harmony.Patch(ModuleProbe.ResolveSpawnAmmoIterator(),
                transpiler: new HarmonyMethod(typeof(ManualDispersion), "Transpile"));

            bool autoSave = config.SaveOnConfigSet;
            config.SaveOnConfigSet = false;
            try
            {
                BindSettings(config);
                if (autoSave) config.Save();
            }
            catch
            {
                Cleanup();
                throw;
            }
            finally { config.SaveOnConfigSet = autoSave; }
        }

        internal static void Cleanup()
        {
            Enabled = false;
            ShipSigmaOverrides.Clear();
            settings = null;
            Array.Clear(widths, 0, widths.Length);
            Array.Clear(sigmas, 0, sigmas.Length);
        }

        private static void BindSettings(ConfigFile config)
        {
            settings = config;
            ShipSigmaOverrides.Load();
            for (int i = 0; i < ProfileKeys.Length; i++)
            {
                string section = "ArcadeSpread." + ProfileKeys[i];
                widths[i] = config.Bind(section, "SpreadPercent", 100f,
                    "Size of the game footprint. 100 = the selected game preset (10-300 percent).");
                sigmas[i] = config.Bind(section, "Sigma", ArcadeSpread.DefaultSigma(i),
                    "Arcade random point concentration, independent of footprint size (0.1-4).");
            }
        }

        internal static float ReadSpreadPercent(int i)
        {
            float v = widths[i] == null ? 100f : widths[i].Value;
            return v >= 10f && v <= 300f ? v : 100f;
        }

        internal static float ReadSigma(int i)
        {
            float v = sigmas[i] == null ? ArcadeSpread.DefaultSigma(i) : sigmas[i].Value;
            return v >= .1f && v <= 4f ? v : ArcadeSpread.DefaultSigma(i);
        }

        internal static void ApplyProfile(int i, float percent, float sigma)
        {
            if (settings == null || (uint)i >= (uint)ProfileKeys.Length)
                throw new InvalidOperationException(TrainerLocale.T("dispersion.msg.not_initialized"));
            if (!(percent >= 10f && percent <= 300f && sigma >= .1f && sigma <= 4f))
                throw new ArgumentOutOfRangeException("percent/sigma");
            bool auto = settings.SaveOnConfigSet;
            float oldWidth = widths[i].Value, oldSigma = sigmas[i].Value;
            settings.SaveOnConfigSet = false;
            try { widths[i].Value = percent; sigmas[i].Value = sigma; settings.Save(); }
            catch { widths[i].Value = oldWidth; sigmas[i].Value = oldSigma; throw; }
            finally { settings.SaveOnConfigSet = auto; }
        }

        internal static void ResetProfile(int i)
        {
            ApplyProfile(i, 100f, ArcadeSpread.DefaultSigma(i));
        }

        private static IEnumerable<CodeInstruction> Transpile(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            Type state = original.DeclaringType;
            FieldInfo mount = AccessTools.Field(state, "<>4__this");
            FieldInfo index = AccessTools.Field(state, "index");
            FieldInfo airTarget = AccessTools.Field(state, "airTarget");
            FieldInfo solution = AccessTools.Field(state, "currentSolution");
            LocalVariableInfo shell = null;
            foreach (LocalVariableInfo local in original.GetMethodBody().LocalVariables)
            {
                if (local.LocalType != typeof(Ammunition)) continue;
                if (shell != null) throw new InvalidOperationException("SpawnAmmo has more than one Ammunition local.");
                shell = local;
            }
            if (mount == null || index == null || airTarget == null || solution == null || shell == null)
                throw new InvalidOperationException("SpawnAmmo iterator fields changed.");

            var code = new List<CodeInstruction>(instructions);
            MethodInfo euler = AccessTools.Method(typeof(Quaternion), "Euler", new[] { typeof(float), typeof(float), typeof(float) });
            MethodInfo setRotation = AccessTools.PropertySetter(typeof(Transform), "rotation");
            int site = -1;
            for (int i = 0; i + 1 < code.Count; i++)
            {
                if (!code[i].Calls(euler) || !code[i + 1].Calls(setRotation)) continue;
                if (site >= 0) throw new InvalidOperationException("SpawnAmmo has more than one shell rotation.");
                site = i;
            }
            if (site < 0) throw new InvalidOperationException("SpawnAmmo shell rotation was not found.");
            CodeInstruction first = new CodeInstruction(OpCodes.Ldarg_0);
            first.labels.AddRange(code[site].labels);
            first.blocks.AddRange(code[site].blocks);
            code.RemoveAt(site);
            code.InsertRange(site, new[]
            {
                first, new CodeInstruction(OpCodes.Ldfld, mount),
                new CodeInstruction(OpCodes.Ldarg_0), new CodeInstruction(OpCodes.Ldfld, index),
                new CodeInstruction(OpCodes.Ldarg_0), new CodeInstruction(OpCodes.Ldfld, airTarget),
                new CodeInstruction(OpCodes.Ldarg_0), new CodeInstruction(OpCodes.Ldfld, solution),
                new CodeInstruction(OpCodes.Ldloc, (short)shell.LocalIndex),
                new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(ManualDispersion), "ShellRotation"))
            });
            return code;
        }

        private static Quaternion ShellRotation(float pitch, float yaw, float roll, WeaponMount mount, int index,
            bool airTarget, float currentSolution, Ammunition shell)
        {
            if (!Enabled || airTarget || mount == null || mount.weaponType != WeaponType.Primary ||
                mount.ammoType != AmmoType.Shell || mount.mountData == null || shell == null ||
                mount.mountFireAtPosition == null || index < 0 || index >= mount.mountFireAtPosition.Length ||
                !mount.mountFireAtPosition[index] || mount.interceptPoints == null || mount.v0 == null ||
                index >= mount.interceptPoints.Length || index >= mount.v0.Length ||
                (shell.shellType != ShellType.AP && shell.shellType != ShellType.HE))
                return Quaternion.Euler(pitch, yaw, roll);

            Unit ship = mount.parentUnit;
            if (ship == null || ship.faction != Faction.Player || ship.unitSea == null || ship.unitData == null ||
                ship.unitAI == null || ship.unitAI.autoGunnery)
                return Quaternion.Euler(pitch, yaw, roll);

            int family = ResolveFamily(ship);
            Vector3 origin = shell.transform.position;
            Vector3 aimPoint = mount.interceptPoints[index];
            float initialSpeed = mount.v0[index];
            float baseElevation = Utilities.GetElevationToRange(origin, aimPoint, initialSpeed, 0.98f);
            Vector2 dispersion = mount.mountData.dispersion * Mathf.Lerp(1f, 0.2f, currentSolution);
            Vector3 aim = aimPoint - origin;
            DispersionModel.ScaleRotation(aim.x, aim.y, aim.z, initialSpeed + shell.additionalV,
                -Utilities.gravity.y, baseElevation, dispersion.x, dispersion.y, family,
                ReadSpreadPercent(family), ShipSigmaOverrides.Get(ship.name, ReadSigma(family)), ref pitch, ref yaw,
                mount.mountData.maxRange / 100.0);
            return Quaternion.Euler(pitch, yaw, roll);
        }

        private static int ResolveFamily(Unit ship)
        {
            string id = ship.name ?? String.Empty;
            var db = EngagementManager.instance;
            UnitListData data = null;
            bool listed = db != null && db.unitSeaDictionary != null &&
                db.unitSeaDictionary.TryGetValue(id, out data) && data != null && data.isAvailable;
            Country country = (Country)ship.unitData.nationIndex;
            // An unregistered ID may carry the uninitialized (zero) USA enum.
            int n = (int)country, k = (int)ship.unitData.unitSubtype;
            string nation = listed && !String.IsNullOrEmpty(data.nation) ? data.nation :
                (listed || country != Country.usa) && (uint)n < (uint)NationNames.Length ? NationNames[n] : String.Empty;
            return ArcadeSpread.Family(nation, (uint)k < (uint)SubtypeNames.Length ? SubtypeNames[k] : null, id);
        }
    }
}
