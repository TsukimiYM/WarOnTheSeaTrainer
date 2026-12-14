using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Reflection.Emit;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;

namespace WotsExtendedTrainer
{
    internal static class ManualDispersion
    {
        private static readonly string[] NationLabelKeys =
        {
            "dispersion.nation.usa", "dispersion.nation.japan", "dispersion.nation.atlantic",
            "dispersion.nation.germany", "dispersion.nation.france"
        };
        internal static int ShipCount { get { return ShipKeys.Length; } }
        private static readonly string[] NationKeys = { "USA", "Japan", "Atlantic", "Germany", "France" };
        private static readonly string[] ShipKeys = { "BB", "BC", "CA", "CL", "DD", "Other" };
        private const int Atlantic = 2;
        internal static bool Enabled;
        private static readonly ConfigEntry<float>[,] rates = new ConfigEntry<float>[NationKeys.Length, ShipKeys.Length];
        private static readonly double[,,] diameters = new double[NationKeys.Length, ShipKeys.Length, 2];
        private static readonly string[,] shapes = new string[NationKeys.Length, ShipKeys.Length];
        private static readonly List<KeyValuePair<ConfigEntryBase, EventHandler>> subscriptions = new List<KeyValuePair<ConfigEntryBase, EventHandler>>();

        internal static void Install(Harmony harmony, ConfigFile config)
        {
            MethodInfo factory = AccessTools.Method(typeof(WeaponMount), "SpawnAmmo",
                new[] { typeof(int), typeof(int), typeof(bool), typeof(float) });
            MethodInfo iterator = factory == null ? null : AccessTools.EnumeratorMoveNext(factory);
            if (iterator == null) throw new MissingMethodException("WeaponMount.SpawnAmmo iterator");
            harmony.Patch(iterator, transpiler: new HarmonyMethod(typeof(ManualDispersion), "Transpile"));

            Cleanup();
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
            finally
            {
                config.SaveOnConfigSet = autoSave;
            }
        }

        internal static void Cleanup()
        {
            Enabled = false;
            for (int i = 0; i < subscriptions.Count; i++)
            {
                ConfigEntryBase entry = subscriptions[i].Key;
                EventHandler handler = subscriptions[i].Value;
                if (entry != null && handler != null)
                {
                    if (entry is ConfigEntry<float>)
                        ((ConfigEntry<float>)entry).SettingChanged -= handler;
                }
            }
            subscriptions.Clear();
        }

        private static void BindSettings(ConfigFile config)
        {
            for (int nation = 0; nation < NationKeys.Length; nation++)
            for (int ship = 0; ship < ShipKeys.Length; ship++)
                BindProfile(config, nation, ship);
        }

        private static void BindProfile(ConfigFile config, int nation, int ship)
        {
            string section = "FilledEllipse." + NationKeys[nation];
            string key = ShipKeys[ship];
            var width = config.Bind(section, key + ".BaseWidthMetres", DispersionModel.Defaults[nation, ship, 0],
                "基准横向全宽（米），与基准纵深共同决定椭圆宽深比。");
            var depth = config.Bind(section, key + ".BaseDepthMetres", DispersionModel.Defaults[nation, ship, 1],
                "基准纵深全深（米），实际尺寸按有效率等比换算。");
            var rate = rates[nation, ship] = config.Bind(section, key + ".EffectivePercent",
                DispersionModel.DefaultRates[nation, ship], "目标有效率（%），直击加 12 米内近失。0 沿用原版，参考射程 " +
                DispersionModel.ReferenceMetres[ship] + " 米。");
            EventHandler update = delegate
            {
                double w = width.Value > 0 && !Single.IsInfinity(width.Value) ? width.Value : DispersionModel.Defaults[nation, ship, 0];
                double d = depth.Value > 0 && !Single.IsInfinity(depth.Value) ? depth.Value : DispersionModel.Defaults[nation, ship, 1];
                double factor = DispersionModel.DiameterScale(ship, w, d, ReadRate(nation, ship));
                diameters[nation, ship, 0] = w * factor;
                diameters[nation, ship, 1] = d * factor;
                shapes[nation, ship] = w < d ? "dispersion.shape.longitudinal" :
                    w / d >= 3 ? "dispersion.shape.lateral" : "dispersion.shape.ellipse";
            };
            width.SettingChanged += update;
            depth.SettingChanged += update;
            rate.SettingChanged += update;
            subscriptions.Add(new KeyValuePair<ConfigEntryBase, EventHandler>(width, update));
            subscriptions.Add(new KeyValuePair<ConfigEntryBase, EventHandler>(depth, update));
            subscriptions.Add(new KeyValuePair<ConfigEntryBase, EventHandler>(rate, update));
            update(null, EventArgs.Empty);
        }

        internal static float ReadRate(int nation, int ship)
        {
            float value = rates[nation, ship].Value;
            return value >= 0 && value <= 100 ? value : DispersionModel.DefaultRates[nation, ship];
        }

        internal static string NationLabel(int nation) { return TrainerLocale.T(NationLabelKeys[nation]); }

        internal static string[] NationLabels()
        {
            return Array.ConvertAll(NationLabelKeys, TrainerLocale.T);
        }

        internal static string ShipTypeLabel(int ship)
        {
            return ship == 5 ? TrainerLocale.T("dispersion.ship.other") : ShipKeys[ship];
        }

        internal static string Shape(int nation, int ship) { return TrainerLocale.T(shapes[nation, ship]); }

        internal static void SaveRates(ConfigFile config, int nation, string[,] inputs)
        {
            if (nation < 0 || nation >= NationKeys.Length)
                throw new ArgumentOutOfRangeException("nation");
            if (inputs == null)
                throw new ArgumentNullException("inputs");

            var targetValues = new float[NationKeys.Length, ShipKeys.Length];
            for (int ship = 0; ship < ShipKeys.Length; ship++)
            {
                string raw = inputs[nation, ship] ?? String.Empty;
                string input = raw.Trim().TrimEnd('%', '％').Replace(',', '.');
                float value;
                if (!Single.TryParse(input, NumberStyles.Float, CultureInfo.InvariantCulture, out value) ||
                    !(value >= 0 && value <= 100))
                    throw new InvalidOperationException(TrainerLocale.F("dispersion.msg.invalid_rate", ShipTypeLabel(ship)));
                targetValues[nation, ship] = value;
            }
            WriteRates(config, nation, nation, targetValues, inputs);
        }

        internal static void ResetNationRates(ConfigFile config, int nation, string[,] inputs)
        {
            if (nation < 0 || nation >= NationKeys.Length)
                throw new ArgumentOutOfRangeException("nation");

            var targetValues = new float[NationKeys.Length, ShipKeys.Length];
            for (int ship = 0; ship < ShipKeys.Length; ship++)
                targetValues[nation, ship] = DispersionModel.DefaultRates[nation, ship];
            WriteRates(config, nation, nation, targetValues, inputs);
        }

        internal static void ResetAllRates(ConfigFile config, string[,] inputs)
        {
            var targetValues = new float[NationKeys.Length, ShipKeys.Length];
            for (int nation = 0; nation < NationKeys.Length; nation++)
            for (int ship = 0; ship < ShipKeys.Length; ship++)
                targetValues[nation, ship] = DispersionModel.DefaultRates[nation, ship];
            WriteRates(config, 0, NationKeys.Length - 1, targetValues, inputs);
        }

        private static void WriteRates(ConfigFile config, int startNation, int endNation, float[,] targetValues, string[,] inputs)
        {
            if (config == null) throw new ArgumentNullException("config");
            if (targetValues == null) throw new ArgumentNullException("targetValues");
            if (startNation < 0 || endNation >= NationKeys.Length || startNation > endNation)
                throw new ArgumentOutOfRangeException("startNation");

            var previous = new float[NationKeys.Length, ShipKeys.Length];
            for (int nation = startNation; nation <= endNation; nation++)
            for (int ship = 0; ship < ShipKeys.Length; ship++)
            {
                if (rates[nation, ship] == null)
                    throw new InvalidOperationException(TrainerLocale.T("dispersion.msg.not_initialized"));
                previous[nation, ship] = rates[nation, ship].Value;
            }

            bool saveOnSet = config.SaveOnConfigSet;
            config.SaveOnConfigSet = false;
            try
            {
                for (int nation = startNation; nation <= endNation; nation++)
                for (int ship = 0; ship < ShipKeys.Length; ship++)
                    rates[nation, ship].Value = targetValues[nation, ship];
                config.Save();
            }
            catch
            {
                for (int nation = startNation; nation <= endNation; nation++)
                for (int ship = 0; ship < ShipKeys.Length; ship++)
                    rates[nation, ship].Value = previous[nation, ship];
                throw;
            }
            finally { config.SaveOnConfigSet = saveOnSet; }

            if (inputs != null)
            {
                for (int nation = startNation; nation <= endNation; nation++)
                for (int ship = 0; ship < ShipKeys.Length; ship++)
                    inputs[nation, ship] = targetValues[nation, ship].ToString(CultureInfo.InvariantCulture);
            }
        }

        private static IEnumerable<CodeInstruction> Transpile(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            Type state = original.DeclaringType;
            FieldInfo mount = AccessTools.Field(state, "$this") ?? AccessTools.Field(state, "<>4__this");
            FieldInfo index = AccessTools.Field(state, "index");
            FieldInfo airTarget = AccessTools.Field(state, "airTarget");
            LocalVariableInfo ballistic = null;
            MethodBody body = original.GetMethodBody();
            if (body != null)
            {
                foreach (LocalVariableInfo local in body.LocalVariables)
                {
                    if (local.LocalType != typeof(AmmunitionMoveBallistic)) continue;
                    if (ballistic != null) throw new InvalidOperationException("SpawnAmmo has more than one AmmunitionMoveBallistic local.");
                    ballistic = local;
                }
            }
            if (mount == null || mount.FieldType != typeof(WeaponMount) ||
                index == null || index.FieldType != typeof(int) ||
                airTarget == null || airTarget.FieldType != typeof(bool) ||
                ballistic == null)
                throw new InvalidOperationException("SpawnAmmo iterator fields changed.");

            var code = new List<CodeInstruction>(instructions);
            MethodInfo euler = AccessTools.Method(typeof(Quaternion), "Euler", new[] { typeof(Vector3) });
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
                GameCapabilities.CreateLocalLoad(code, ballistic.LocalIndex),
                new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(ManualDispersion), "ShellRotation"))
            });
            return code;
        }

        private static Quaternion ShellRotation(Vector3 euler, WeaponMount mount, int index,
            bool airTarget, AmmunitionMoveBallistic ballistic)
        {
            if (!Enabled || airTarget || mount == null || mount.weaponType != WeaponType.Primary ||
                mount.ammoType != AmmoType.Shell || mount.mountData == null ||
                ballistic == null || ballistic.parentAmmunition == null)
                return Quaternion.Euler(euler);

            if (mount.mountFireAtPosition == null || mount.interceptPoints == null || mount.v0 == null ||
                mount.elevationToFireOn == null || mount.shellSpread == null ||
                index < 0 || index >= mount.mountFireAtPosition.Length ||
                index >= mount.interceptPoints.Length || index >= mount.v0.Length ||
                index >= mount.elevationToFireOn.Length || index >= mount.shellSpread.Length ||
                !mount.mountFireAtPosition[index])
                return Quaternion.Euler(euler);

            Ammunition shell = ballistic.parentAmmunition;
            if (shell.shellType != ShellType.AP && shell.shellType != ShellType.HE)
                return Quaternion.Euler(euler);

            Unit ship = mount.parentUnit;
            if (ship == null || ship.faction != Faction.Player || ship.unitSea == null || ship.unitData == null ||
                ship.unitAI == null || ship.unitAI.autoGunnery)
                return Quaternion.Euler(euler);

            int nation = NationOf(ship);
            int kind = ShipTypeOf(ship.unitData.unitSubtype);
            if (diameters[nation, kind, 0] <= 0 || diameters[nation, kind, 1] <= 0)
                return Quaternion.Euler(euler);

            Config cfg = Config.instance;
            if (cfg == null || cfg.shellSpreadDeltaAngles == null)
                return Quaternion.Euler(euler);
            int spreadIndex = mount.shellSpread[index];
            if (spreadIndex < 0 || spreadIndex >= cfg.shellSpreadDeltaAngles.Length)
                return Quaternion.Euler(euler);

            Vector2 spreadAngles = cfg.shellSpreadDeltaAngles[spreadIndex];
            float baseElevation = mount.elevationToFireOn[index];
            float spreadYaw = spreadAngles.x;
            float spreadPitch = spreadAngles.y * Mathf.Clamp01(baseElevation / 22.5f);
            if (!(spreadYaw > 0f) || !(spreadPitch > 0f))
                return Quaternion.Euler(euler);

            Vector3 origin = ballistic.transform.position;
            Vector3 aimPoint = mount.interceptPoints[index];
            float initialSpeed = mount.v0[index];
            float gravity = -Physics.gravity.y;
            if (!(gravity > 0f) || Single.IsNaN(gravity) || Single.IsInfinity(gravity))
                gravity = 0.98f;
            Vector3 aim = aimPoint - origin;
            float pitch = euler.x;
            float yaw = euler.y;
            DispersionModel.ScaleRotation(aim.x, aim.y, aim.z, initialSpeed + shell.additionalV,
                gravity, baseElevation, spreadYaw, spreadPitch, kind,
                diameters[nation, kind, 0], diameters[nation, kind, 1], ref pitch, ref yaw);
            return Quaternion.Euler(new Vector3(pitch, yaw, euler.z));
        }

        private static int NationOf(Unit ship)
        {
            string id = ship.name ?? String.Empty;
            var database = EngagementManager.instance;
            UnitListData entry;
            bool listed = database != null && database.unitSeaDictionary != null &&
                database.unitSeaDictionary.TryGetValue(id, out entry) && entry != null && entry.isAvailable;
            Country country = (Country)ship.unitData.nationIndex;
            if (listed || country != Country.usa)
            {
                switch (country)
                {
                    case Country.usa: return 0;
                    case Country.japan: return 1;
                    case Country.britain: return Atlantic;
                    case Country.germany: return 3;
                    case Country.france: return 4;
                }
            }
            if (id.StartsWith("notw_", StringComparison.OrdinalIgnoreCase)) id = id.Substring(5);
            if (id.StartsWith("usn_", StringComparison.OrdinalIgnoreCase)) return 0;
            if (id.StartsWith("ijn_", StringComparison.OrdinalIgnoreCase)) return 1;
            if (id.StartsWith("rn_", StringComparison.OrdinalIgnoreCase)) return Atlantic;
            if (id.StartsWith("km_", StringComparison.OrdinalIgnoreCase)) return 3;
            if (id.StartsWith("mn_", StringComparison.OrdinalIgnoreCase)) return 4;
            return Atlantic;
        }

        private static int ShipTypeOf(UnitSubType kind)
        {
            switch (kind)
            {
                case UnitSubType.Battleship: return 0;
                case UnitSubType.Battlecruiser: return 1;
                case UnitSubType.Heavy_Cruiser: return 2;
                case UnitSubType.Light_Cruiser: return 3;
                case UnitSubType.Destroyer: return 4;
                default: return 5;
            }
        }
    }
}
