using System;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Configuration;
using UnityEngine;

namespace WotsTrainer109A
{
    internal enum BoostKind { Weapon, Mobility, Sensor }
    internal enum GroupState { NoneSelected, AllOff, Partial, AllOn }

    internal static class UnitBoosts
    {
        internal static ConfigEntry<float> WeaponFireRateMultiplier;
        internal static ConfigEntry<float> WeaponMinReloadSeconds;
        internal static ConfigEntry<float> WeaponAmmoMultiplier;
        internal static ConfigEntry<float> SpeedMultiplier;
        internal static ConfigEntry<float> AccelerationMultiplier;
        internal static ConfigEntry<float> TurnMultiplier;
        internal static ConfigEntry<float> SensorMultiplier;
        internal static ConfigEntry<float> VisualMultiplier;
        internal static ConfigEntry<float> RadarFloorKm;
        internal static ConfigEntry<float> SonarFloorKm;
        internal static ConfigEntry<float> VisualFloorKm;
        internal static ConfigEntry<float> EsmFloor;

        private static readonly List<ConfigEntry<float>> settings = new List<ConfigEntry<float>>();
        private static readonly Dictionary<int, UnitRecord> records = new Dictionary<int, UnitRecord>();
        private static readonly FieldInfo[] mountFields = typeof(MountData).GetFields(
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly);

        private static ConfigEntry<float> Bind(ConfigFile config, string name, float value, float min, float max, string description)
        {
            var entry = config.Bind("CombatBoost", name, value,
                new ConfigDescription(description, new AcceptableValueRange<float>(min, max)));
            settings.Add(entry);
            return entry;
        }

        internal static void BindConfig(ConfigFile config)
        {
            bool autoSave = config.SaveOnConfigSet;
            config.SaveOnConfigSet = false;
            try
            {
                settings.Clear();
                WeaponFireRateMultiplier = Bind(config, nameof(WeaponFireRateMultiplier), 3f, 1f, 20f, "武器射速倍率");
                WeaponMinReloadSeconds = Bind(config, nameof(WeaponMinReloadSeconds), 0.25f, 0.1f, 5f, "最短装填时间（秒）");
                WeaponAmmoMultiplier = Bind(config, nameof(WeaponAmmoMultiplier), 5f, 1f, 50f, "弹量倍率");
                SpeedMultiplier = Bind(config, nameof(SpeedMultiplier), 2f, 1f, 10f, "航速倍率");
                AccelerationMultiplier = Bind(config, nameof(AccelerationMultiplier), 4f, 1f, 20f, "加减速倍率");
                TurnMultiplier = Bind(config, nameof(TurnMultiplier), 2.5f, 1f, 10f, "转向倍率");
                SensorMultiplier = Bind(config, nameof(SensorMultiplier), 3f, 1f, 10f, "雷达、声呐及 ESM 倍率");
                VisualMultiplier = Bind(config, nameof(VisualMultiplier), 2f, 1f, 10f, "目视距离倍率");
                RadarFloorKm = Bind(config, nameof(RadarFloorKm), 60f, 0f, 300f, "雷达距离下限（公里）");
                SonarFloorKm = Bind(config, nameof(SonarFloorKm), 25f, 0f, 150f, "声呐距离下限（公里）");
                VisualFloorKm = Bind(config, nameof(VisualFloorKm), 35f, 0f, 150f, "目视距离下限（公里）");
                EsmFloor = Bind(config, nameof(EsmFloor), 60f, 0f, 300f, "ESM 强度下限");
                if (autoSave) config.Save();
            }
            finally { config.SaveOnConfigSet = autoSave; }
        }

        internal static void ResetDefaults(ConfigFile config)
        {
            bool autoSave = config.SaveOnConfigSet;
            config.SaveOnConfigSet = false;
            try
            {
                foreach (ConfigEntry<float> entry in settings) entry.Value = (float)entry.DefaultValue;
                config.Save();
            }
            finally { config.SaveOnConfigSet = autoSave; }
            ReapplyActiveUnits();
        }

        private sealed class UnitRecord
        {
            internal readonly Unit Unit;
            internal bool WeaponActive, MobilityActive, SensorActive;
            internal WeaponSnapshot Weapons;
            internal MobilitySnapshot Mobility;
            internal SensorSnapshot Sensors;

            internal UnitRecord(Unit unit) { Unit = unit; }

            internal bool Active(BoostKind kind)
            {
                return kind == BoostKind.Weapon ? WeaponActive :
                    kind == BoostKind.Mobility ? MobilityActive : SensorActive;
            }
        }

        private static UnitRecord RecordFor(Unit unit, bool create)
        {
            if (unit == null || (create && !LegacyTools.IsPlayer(unit))) return null;
            int id = unit.GetInstanceID();
            UnitRecord record;
            if (records.TryGetValue(id, out record) && ReferenceEquals(record.Unit, unit)) return record;
            if (!create) return null;
            return records[id] = new UnitRecord(unit);
        }

        internal static GroupState GetGroupState(List<Unit> targets, BoostKind kind)
        {
            bool on = false, off = false;
            if (targets == null) return GroupState.NoneSelected;
            foreach (Unit unit in targets)
            {
                if (!LegacyTools.IsPlayer(unit)) continue;
                UnitRecord record = RecordFor(unit, false);
                if (record != null && record.Active(kind)) on = true;
                else off = true;
                if (on && off) return GroupState.Partial;
            }
            return on ? GroupState.AllOn : off ? GroupState.AllOff : GroupState.NoneSelected;
        }

        internal static void ReapplyActiveUnits()
        {
            foreach (UnitRecord record in records.Values)
            {
                Unit unit = record.Unit;
                if (!LegacyTools.IsPlayer(unit)) continue;
                if (record.WeaponActive) record.Weapons.Apply(true);
                if (record.MobilityActive) SetMobility(record, true);
                if (record.SensorActive) SetSensors(record, true);
            }
        }

        internal static void RestoreAllUnits()
        {
            foreach (UnitRecord record in records.Values)
            {
                if (record.Unit == null) continue;
                if (record.WeaponActive) ApplyWeapon(record.Unit, false);
                if (record.MobilityActive) ApplyMobility(record.Unit, false);
                if (record.SensorActive) ApplySensors(record.Unit, false);
            }
        }

        internal static void ClearAll()
        {
            RestoreAllUnits();
            records.Clear();
        }

        internal static void ApplyWeapon(Unit unit, bool enabled)
        {
            UnitRecord record = RecordFor(unit, enabled);
            if (record == null || record.WeaponActive == enabled) return;
            if (record.Weapons == null) record.Weapons = new WeaponSnapshot(unit);
            // Keep the snapshot available for rollback even if a component fails mid-apply.
            if (enabled) record.WeaponActive = true;
            record.Weapons.Apply(enabled);
            record.WeaponActive = enabled;
        }

        private static float Reload(float original)
        {
            return Mathf.Max(WeaponMinReloadSeconds.Value, original / WeaponFireRateMultiplier.Value);
        }

        private static int AdjustRounds(int current, int cap, bool enabled, float previousMultiplier)
        {
            if (!enabled) return Math.Min(current, cap);
            float multiplier = WeaponAmmoMultiplier.Value;
            if (multiplier == previousMultiplier) return current;
            int target = Math.Min(9999, Math.Max((int)(cap * multiplier), cap + 200));
            return multiplier > previousMultiplier ? Math.Max(current, target) : Math.Min(current, Math.Max(cap, target));
        }

        private sealed class WeaponSnapshot
        {
            private readonly Unit owner;
            private float previousMultiplier;
            private readonly List<MountSnapshot> mounts = new List<MountSnapshot>();
            private readonly List<TubeSnapshot> tubes = new List<TubeSnapshot>();
            private readonly List<RepeatSnapshot> repeats = new List<RepeatSnapshot>();
            private readonly Dictionary<WeaponParticle, ParticleSnapshot> guns = new Dictionary<WeaponParticle, ParticleSnapshot>();
            private readonly List<AaaSnapshot> batteries = new List<AaaSnapshot>();

            internal WeaponSnapshot(Unit unit)
            {
                owner = unit;
                if (unit.weapons != null)
                {
                    var seen = new HashSet<Weapon>();
                    foreach (Weapon weapon in unit.weapons)
                    {
                        if (weapon == null || weapon.parentUnit != unit || !seen.Add(weapon)) continue;
                        // WeaponMountLinked and WeaponAAAMount inherit their respective base types.
                        if (weapon is WeaponMount mount) mounts.Add(new MountSnapshot(mount));
                        else if (weapon is WeaponTorpedoTube tube) tubes.Add(new TubeSnapshot(tube));
                        else if (weapon is WeaponRepeat repeat) repeats.Add(new RepeatSnapshot(repeat));
                        else if (weapon is WeaponAAA aaa) batteries.Add(new AaaSnapshot(aaa));
                    }
                }
                CaptureGun(unit.weaponParticle);
                foreach (WeaponParticle gun in unit.GetComponentsInChildren<WeaponParticle>(true)) CaptureGun(gun);
            }

            private void CaptureGun(WeaponParticle gun)
            {
                if (gun != null && gun.parentUnit == owner && !guns.ContainsKey(gun))
                    guns.Add(gun, new ParticleSnapshot(gun));
            }

            internal void Apply(bool enabled)
            {
                foreach (MountSnapshot mount in mounts) mount.Apply(owner, enabled, previousMultiplier);
                foreach (TubeSnapshot tube in tubes) tube.Apply(owner, enabled);
                foreach (RepeatSnapshot repeat in repeats) repeat.Apply(owner, enabled, previousMultiplier);
                foreach (var pair in guns)
                    if (pair.Key != null && pair.Key.parentUnit == owner)
                        pair.Value.Apply(pair.Key, enabled, previousMultiplier);
                foreach (AaaSnapshot battery in batteries) battery.Apply(owner, enabled);
                previousMultiplier = enabled ? WeaponAmmoMultiplier.Value : 0f;
            }
        }

        private sealed class ParticleSnapshot
        {
            private readonly float secondsFiring, dps;
            private readonly float[] intervals;

            internal ParticleSnapshot(WeaponParticle gun)
            {
                secondsFiring = gun.secondsFiring;
                dps = gun.dps;
                intervals = (float[])gun.emissionInterval?.Clone();
            }

            internal void Apply(WeaponParticle gun, bool enabled, float previousMultiplier)
            {
                float multiplier = WeaponAmmoMultiplier.Value;
                float capacity = Mathf.Max(30f, secondsFiring);
                if (!enabled) gun.secondsFiring = Mathf.Min(gun.secondsFiring, capacity);
                else if (multiplier > previousMultiplier)
                    gun.secondsFiring = Mathf.Max(gun.secondsFiring, capacity * multiplier);
                else if (multiplier < previousMultiplier)
                    gun.secondsFiring = Mathf.Min(gun.secondsFiring, capacity * multiplier);

                float rate = WeaponFireRateMultiplier.Value;
                gun.dps = enabled ? dps * rate : dps;
                if (intervals == null || gun.emissionInterval == null) return;
                int count = Math.Min(intervals.Length, gun.emissionInterval.Length);
                for (int i = 0; i < count; i++)
                {
                    gun.emissionInterval[i] = enabled ? Mathf.Max(0.01f, intervals[i] / rate) : intervals[i];
                    if (enabled && gun.emissionTimer != null && i < gun.emissionTimer.Length)
                        gun.emissionTimer[i] = Mathf.Min(gun.emissionTimer[i], gun.emissionInterval[i]);
                }
            }
        }

        private sealed class AaaSnapshot
        {
            private static readonly FieldInfo isReloading = typeof(WeaponAAA).GetField("isReloading",
                BindingFlags.Instance | BindingFlags.NonPublic);
            private readonly WeaponAAA aaa;
            private readonly Dictionary<ParticleSystem, float> emissions = new Dictionary<ParticleSystem, float>();
            private readonly float[] reload;

            internal AaaSnapshot(WeaponAAA weapon)
            {
                aaa = weapon;
                reload = (float[])weapon.reload?.Clone();
                if (aaa.aaaParticles == null) return;
                foreach (ParticleSystem system in aaa.aaaParticles)
                    if (system != null) emissions[system] = system.emission.rateOverTimeMultiplier;
            }

            internal void Apply(Unit owner, bool enabled)
            {
                if (aaa == null || aaa.parentUnit != owner) return;
                foreach (var pair in emissions)
                {
                    if (pair.Key == null) continue;
                    ParticleSystem.EmissionModule emission = pair.Key.emission;
                    emission.rateOverTimeMultiplier = enabled ? pair.Value * WeaponFireRateMultiplier.Value : pair.Value;
                }
                if (reload == null || aaa.reload == null) return;
                float[] timers = enabled ? isReloading?.GetValue(aaa) as float[] : null;
                int count = Math.Min(reload.Length, aaa.reload.Length);
                for (int i = 0; i < count; i++)
                {
                    aaa.reload[i] = enabled ? Reload(reload[i]) : reload[i];
                    // Negative values represent firing, not a reload in progress.
                    if (timers != null && i < timers.Length && timers[i] > 0f)
                        timers[i] = Mathf.Min(timers[i], aaa.reload[i]);
                }
            }
        }

        private sealed class MountSnapshot
        {
            private static readonly FieldInfo fireTimers = typeof(WeaponMount).GetField("fireTimers",
                BindingFlags.Instance | BindingFlags.NonPublic);
            private readonly WeaponMount mount;
            private readonly MountData data;
            private readonly float firingInterval, reloadTime, delay;
            private readonly int[,] caps;

            internal MountSnapshot(WeaponMount weapon)
            {
                mount = weapon;
                caps = MagazineCaps(weapon);
                MountData source = mount.mountData;
                if (source == null) return;
                firingInterval = source.timeBetweenFiring;
                reloadTime = source.reloadTime;
                delay = source.delayBetweenSpawn;
                data = ScriptableObject.CreateInstance<MountData>();
                mount.gameObject.AddComponent<ClonedMount>().Data = data;
                foreach (FieldInfo field in mountFields)
                    if (!field.IsInitOnly) field.SetValue(data, field.GetValue(source));
                mount.mountData = data;
            }

            private static void ClampTimers(float[] timers, float limit)
            {
                if (timers == null) return;
                for (int i = 0; i < timers.Length; i++)
                    timers[i] = Mathf.Min(timers[i], limit);
            }

            private static int[,] MagazineCaps(WeaponMount weapon)
            {
                if (weapon.ammoRemaining == null) return null;
                int[,] result = (int[,])weapon.ammoRemaining.Clone();
                int[] counts = weapon.numberToFire;
                string[] magazines = weapon.useMagazine;
                int total = 0;
                var grouped = new Dictionary<string, int>();
                if (weapon.weaponType == WeaponType.Primary && counts != null)
                {
                    for (int i = 0; i < counts.Length; i++)
                    {
                        total += counts[i];
                        if (magazines == null || i >= magazines.Length || magazines[i] == null) continue;
                        int count;
                        grouped.TryGetValue(magazines[i], out count);
                        grouped[magazines[i]] = count + counts[i];
                    }
                }

                for (int r = 0; r < result.GetLength(0); r++)
                {
                    int barrels = counts != null && r < counts.Length ? counts[r] : 0;
                    // Primary mounts without a magazine ID share the full battery.
                    if (weapon.weaponType == WeaponType.Primary &&
                        (magazines == null || r >= magazines.Length || magazines[r] == null ||
                        !grouped.TryGetValue(magazines[r], out barrels))) barrels = total;

                    for (int c = 0; c < result.GetLength(1); c++)
                    {
                        int rounds = 0;
                        if (weapon.ammoType == AmmoType.Torpedo)
                            rounds = counts != null && c < counts.Length ? counts[c] : weapon.torpedoMountNumber;
                        else if (weapon.weaponType == WeaponType.Torpedo)
                            rounds = weapon.torpedoMountNumber;
                        else if (weapon.isLinked && r == 0 && weapon.baseTransforms != null &&
                            counts != null && counts.Length > 0 && weapon.ammunition != null && c < weapon.ammunition.Length)
                            rounds = weapon.ammunition[c] * weapon.baseTransforms.Length * counts[0];
                        else if (weapon.ammunition != null && c < weapon.ammunition.Length)
                            rounds = weapon.ammunition[c] * barrels;
                        result[r, c] = Math.Max(result[r, c], rounds);
                    }
                }
                return result;
            }

            internal void Apply(Unit owner, bool enabled, float previousMultiplier)
            {
                if (mount == null || mount.parentUnit != owner) return;
                if (data != null)
                {
                    data.timeBetweenFiring = enabled ? Reload(firingInterval) : firingInterval;
                    data.reloadTime = enabled && reloadTime > 0f ? Reload(reloadTime) : reloadTime;
                    data.delayBetweenSpawn = enabled ? Mathf.Max(0.05f, delay / WeaponFireRateMultiplier.Value) : delay;
                    if (enabled)
                    {
                        ClampTimers(mount.actionTimers, reloadTime > 0f ? data.reloadTime : data.timeBetweenFiring);
                        ClampTimers(fireTimers?.GetValue(mount) as float[], data.timeBetweenFiring);
                    }
                }
                int[,] ammo = mount.ammoRemaining;
                if (ammo == null || caps == null) return;
                int rows = Math.Min(ammo.GetLength(0), caps.GetLength(0));
                int cols = Math.Min(ammo.GetLength(1), caps.GetLength(1));
                for (int r = 0; r < rows; r++)
                    for (int c = 0; c < cols; c++)
                        ammo[r, c] = AdjustRounds(ammo[r, c], caps[r, c], enabled, previousMultiplier);
            }
        }

        private sealed class TubeSnapshot
        {
            private readonly WeaponTorpedoTube tube;
            private readonly float reload;
            private readonly int origMaxTorps;
            private int appliedBonus;

            internal TubeSnapshot(WeaponTorpedoTube weapon)
            {
                tube = weapon;
                reload = tube.timeBetweenUses;
                origMaxTorps = tube.maxTorps;
            }

            internal void Apply(Unit owner, bool enabled)
            {
                if (tube == null || tube.parentUnit != owner) return;
                tube.timeBetweenUses = enabled ? Reload(reload) : reload;
                int ready = tube.numberTubesReady;
                if (enabled)
                {
                    int index = tube.loadingTube;
                    if (tube.reloadTimers != null && index >= 0 && index < tube.reloadTimers.Length)
                        tube.reloadTimers[index] = Mathf.Min(tube.reloadTimers[index], tube.timeBetweenUses);
                    int delta = Math.Max(20, (int)(origMaxTorps * (WeaponAmmoMultiplier.Value - 1f)));
                    // Only apply the change in bonus on a settings refresh.
                    tube.totalNumberAvailable = Math.Max(0, tube.totalNumberAvailable + delta - appliedBonus);
                    tube.maxTorps = ready + tube.totalNumberAvailable;
                    appliedBonus = delta;
                }
                else
                {
                    tube.maxTorps = Math.Max(ready, Math.Min(tube.maxTorps, origMaxTorps));
                    tube.totalNumberAvailable = Math.Max(0, tube.maxTorps - ready);
                    appliedBonus = 0;
                }
            }
        }

        private sealed class RepeatSnapshot
        {
            private readonly WeaponRepeat repeat;
            private readonly float reload, interval;
            private readonly int available;
            private readonly bool external;

            internal RepeatSnapshot(WeaponRepeat weapon)
            {
                repeat = weapon;
                reload = repeat.timeBetweenUses;
                interval = repeat.repeatInterval;
                available = repeat.totalNumberAvailable;
                external = repeat.usePositions && repeat.destroyBaseTransforms;
            }

            internal void Apply(Unit owner, bool enabled, float previousMultiplier)
            {
                if (repeat == null || repeat.parentUnit != owner) return;
                repeat.timeBetweenUses = enabled ? Reload(reload) : reload;
                repeat.repeatInterval = enabled ? Mathf.Max(0.05f, interval / WeaponFireRateMultiplier.Value) : interval;
                if (enabled) repeat.lastUsedTimer = Mathf.Min(repeat.lastUsedTimer, repeat.timeBetweenUses);
                // External stores index transforms that are destroyed as they are used.
                if (external || (repeat.usePositions && repeat.destroyBaseTransforms)) return;
                int fired = repeat.totalNumberFired;
                repeat.totalNumberAvailable = fired + AdjustRounds(repeat.totalNumberAvailable - fired,
                    available, enabled, previousMultiplier);
            }
        }

        private sealed class MobilitySnapshot
        {
            internal readonly float Speed, Knots, Acceleration, Submerged, MaxTurn, Turn, Heel, Dive, Climb;
            internal readonly float Deceleration, AccelerationFactor, DecelerationFactor, StallSpeed;
            internal readonly Vector2 DiveClimb;

            internal MobilitySnapshot(UnitData data, UnitAir air)
            {
                Speed = data.maxSpeed;
                Knots = data.maxKnots;
                Acceleration = data.acceleration;
                Deceleration = data.deceleration;
                Submerged = data.submergedMaxSpeed;
                MaxTurn = data.maxTurnRate;
                Turn = data.turnRate;
                Heel = data.heelOver;
                Dive = data.dive;
                Climb = data.climb;
                if (air != null)
                {
                    StallSpeed = data.stallSpeed;
                    AccelerationFactor = data.accelerationFactor;
                    DecelerationFactor = data.decelerationFactor;
                    DiveClimb = air.maxDiveClimb;
                }
            }

            internal void ClampMotion(Unit unit)
            {
                float minimum = unit.unitAir != null ? Mathf.Min(Speed, StallSpeed) : -Utilities.FiveKnotsEquivalent;
                unit.wantedSpeed = Mathf.Clamp(unit.wantedSpeed, minimum, Speed);
                unit.actualWantedSpeed = Mathf.Clamp(unit.actualWantedSpeed, minimum, Speed);
                unit.currentSpeed = Mathf.Clamp(unit.currentSpeed, minimum, Speed);
                unit.wantedTurnRate = Mathf.Clamp(unit.wantedTurnRate, -MaxTurn, MaxTurn);
                unit.currentTurnRate = Mathf.Clamp(unit.currentTurnRate, -MaxTurn, MaxTurn);
            }
        }

        internal static void ApplyMobility(Unit unit, bool enabled)
        {
            UnitRecord record = RecordFor(unit, enabled);
            if (record == null || record.MobilityActive == enabled) return;
            SetMobility(record, enabled);
        }

        private static void SetMobility(UnitRecord record, bool enabled)
        {
            Unit unit = record.Unit;
            if (unit.unitData == null) return;
            UnitData data = GamePatches.CopyUnitData(unit);
            UnitAir air = unit.unitAir;
            if (record.Mobility == null) record.Mobility = new MobilitySnapshot(data, air);
            MobilitySnapshot orig = record.Mobility;
            float speed = SpeedMultiplier.Value;
            float turn = TurnMultiplier.Value;
            data.maxSpeed = enabled ? orig.Speed * speed : orig.Speed;
            data.maxKnots = enabled ? orig.Knots * speed : orig.Knots;
            float acceleration = AccelerationMultiplier.Value;
            data.acceleration = enabled ? orig.Acceleration * acceleration : orig.Acceleration;
            data.deceleration = enabled ? orig.Deceleration * acceleration : orig.Deceleration;
            data.submergedMaxSpeed = enabled ? Mathf.Min(1f, orig.Submerged * Mathf.Sqrt(speed)) : orig.Submerged;
            data.maxTurnRate = enabled ? orig.MaxTurn * turn : orig.MaxTurn;
            data.turnRate = enabled ? orig.Turn * turn : orig.Turn;
            data.heelOver = enabled ? orig.Heel / turn : orig.Heel;
            if (air != null)
            {
                // UnitAir takes the square root before applying these factors.
                float factor = Mathf.Sqrt(acceleration);
                data.accelerationFactor = enabled ? orig.AccelerationFactor * factor : orig.AccelerationFactor;
                data.decelerationFactor = enabled ? orig.DecelerationFactor * factor : orig.DecelerationFactor;
                float pitch = Mathf.Sqrt(turn);
                data.dive = enabled ? Mathf.Min(75f, orig.Dive * pitch) : orig.Dive;
                data.climb = enabled ? Mathf.Min(75f, orig.Climb * pitch) : orig.Climb;
                air.maxDiveClimb = enabled ? new Vector2(data.dive, data.climb) : orig.DiveClimb;
            }
            if (!enabled) orig.ClampMotion(unit);
            record.MobilityActive = enabled;
            RefreshNavigation(unit);
        }

        private sealed class SensorSnapshot
        {
            internal readonly float SurfaceRadar, AirRadar, PassiveSonar, ActiveSonar, Visual, Esm;

            internal SensorSnapshot(UnitData data)
            {
                SurfaceRadar = data.surfaceRadarStrength;
                AirRadar = data.airRadarStrength;
                PassiveSonar = data.passiveSonarStrength;
                ActiveSonar = data.activeSonarStrength;
                Visual = data.visualHorizonDistance;
                Esm = data.esmStrength;
            }
        }

        internal static void ApplySensors(Unit unit, bool enabled)
        {
            UnitRecord record = RecordFor(unit, enabled);
            if (record == null || record.SensorActive == enabled) return;
            SetSensors(record, enabled);
        }

        private static void SetSensors(UnitRecord record, bool enabled)
        {
            Unit unit = record.Unit;
            if (unit.unitData == null) return;
            UnitData data = GamePatches.CopyUnitData(unit);
            if (record.Sensors == null) record.Sensors = new SensorSnapshot(data);
            SensorSnapshot orig = record.Sensors;
            float sensor = SensorMultiplier.Value;
            data.surfaceRadarStrength = enabled ? Mathf.Max(orig.SurfaceRadar * sensor, RadarFloorKm.Value) : orig.SurfaceRadar;
            data.airRadarStrength = enabled ? Mathf.Max(orig.AirRadar * sensor, RadarFloorKm.Value) : orig.AirRadar;
            data.passiveSonarStrength = enabled ? Mathf.Max(orig.PassiveSonar * sensor, SonarFloorKm.Value) : orig.PassiveSonar;
            data.activeSonarStrength = enabled ? Mathf.Max(orig.ActiveSonar * sensor, SonarFloorKm.Value) : orig.ActiveSonar;
            data.visualHorizonDistance = enabled ? Mathf.Max(orig.Visual * VisualMultiplier.Value, VisualFloorKm.Value) : orig.Visual;
            data.esmStrength = enabled ? Mathf.Max(orig.Esm * sensor, EsmFloor.Value) : orig.Esm;
            if (!enabled)
            {
                EngagementAI ai = EngagementAI.instance;
                if (data.surfaceRadarStrength <= 0f && data.airRadarStrength <= 0f && unit.usingRadar)
                {
                    if (ai != null) ai.SetRadar(unit, false);
                    else unit.usingRadar = false;
                }
                if (data.activeSonarStrength <= 0f && unit.usingActiveSonar)
                {
                    if (ai != null && unit.unitSea != null) ai.SetActiveSonar(unit.unitSea, false);
                    else unit.usingActiveSonar = false;
                }
            }
            record.SensorActive = enabled;
            RefreshNavigation(unit);
        }

        private static void RefreshNavigation(Unit unit)
        {
            CombatInterface ui = CombatInterface.instance;
            if (ui == null || ui.currentUnit != unit) return;
            // During export the panel may already be tearing down. Continue restoring other units.
            try { ui.SetUnitNavigationPanel(); }
            catch (Exception error) { TrainerPlugin.ReportWarning("刷新导航面板失败：" + error.Message); }
        }
    }

    internal sealed class ClonedMount : MonoBehaviour
    {
        internal MountData Data;

        private void OnDestroy()
        {
            if (Data != null) Destroy(Data);
        }
    }
}
