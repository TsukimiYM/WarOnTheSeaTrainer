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
    internal static class PlayerAirDefense
    {
        private const int MaxTrackedShells = 256;
        private static bool Enabled { get { return ConsumableCoordination.AirEnabled; } }
        internal static ConfigEntry<float> Accuracy;
        internal static ConfigEntry<float> ContinuousAaDamageMultiplier;
        internal static ConfigEntry<float> RedCloudDotRate;
        internal static ConfigEntry<float> RedCloudRadiusScale;
        internal static ConfigEntry<float> RedCloudLeadSeconds;

        private static readonly HashSet<Ammunition> dfaaShells = new HashSet<Ammunition>();
        private static readonly Dictionary<AAAParticleCollisions, Unit> particleOwners = new Dictionary<AAAParticleCollisions, Unit>();

        internal static float RedCloudDotRateValue
        {
            get { return Finite(RedCloudDotRate, 4.0f, 0.5f, 15f); }
        }

        internal static float RedCloudRadiusScaleValue
        {
            get { return Finite(RedCloudRadiusScale, 1.0f, 0.5f, 3.0f); }
        }

        internal static float RedCloudLeadSecondsValue
        {
            get { return Finite(RedCloudLeadSeconds, 0.15f, 0f, 0.8f); }
        }

        private static float Finite(ConfigEntry<float> entry, float fallback, float min, float max)
        {
            if (entry == null) return fallback;
            float v = entry.Value;
            if (float.IsNaN(v) || float.IsInfinity(v)) return fallback;
            return Mathf.Clamp(v, min, max);
        }

        internal static void Install(Harmony h, ConfigFile config)
        {
            Accuracy = config.Bind("Combat", "playerUSAAAccuracy", 1.8f,
                new ConfigDescription("对空随机误差与红云散布的缩减倍率。", new AcceptableValueRange<float>(1f, 3f)));
            ContinuousAaDamageMultiplier = config.Bind("Combat", "playerUSAAContinuousDpsMultiplier", 1.5f,
                new ConfigDescription("美系防空技能生效期间，近/中程持续防空火炮（WeaponAAA）的伤害倍率（战舰世界同款 +50% 默认 1.5）。",
                    new AcceptableValueRange<float>(1f, 4f)));
            RedCloudDotRate = config.Bind("Combat", "playerUSAARedCloudDotRate", 4.0f,
                new ConfigDescription("红云特效持续时间内的基础每秒损伤段数（127mm 基准，按口径与敌机抗性缩放；3 段击落）。",
                    new AcceptableValueRange<float>(0.5f, 15f)));
            RedCloudRadiusScale = config.Bind("Combat", "playerUSAARedCloudRadiusScale", 1.0f,
                new ConfigDescription("红云 DoT 判定半径相对特效视觉半径的倍率（1.0 = 与红云特效同款范围）。",
                    new AcceptableValueRange<float>(0.5f, 3.0f)));
            RedCloudLeadSeconds = config.Bind("Combat", "playerUSAARedCloudLeadSeconds", 0.15f,
                new ConfigDescription("红云在敌机预测轨迹前方额外提前的秒数，让敌机迎头穿入红云。",
                    new AcceptableValueRange<float>(0f, 0.8f)));

            h.Patch(AccessTools.Method(typeof(WeaponAAA), "UpdateMounts", new[] { typeof(float) }),
                transpiler: new HarmonyMethod(typeof(PlayerAirDefense), "ParticleAim"));
            h.Patch(ModuleProbe.ResolveSpawnAmmoIterator(),
                transpiler: new HarmonyMethod(typeof(PlayerAirDefense), "AirShells"));
            h.Patch(AccessTools.Method(typeof(WeaponMount), "GetInterceptPointWithGravity", new[] { typeof(int) }),
                prefix: new HarmonyMethod(typeof(PlayerAirDefense), "OverrideAirIntercept"));
            h.Patch(AccessTools.Method(typeof(WeaponMount), "UpdateMounts", new[] { typeof(float), typeof(int) }),
                postfix: new HarmonyMethod(typeof(PlayerAirDefense), "TrackAirIntercept"));
            h.Patch(AccessTools.Method(typeof(AAAParticleCollisions), "OnParticleCollision", new[] { typeof(GameObject) }),
                prefix: new HarmonyMethod(typeof(PlayerAirDefense), "BeforeParticleHit"),
                finalizer: new HarmonyMethod(typeof(PlayerAirDefense), "AfterParticleHit"));
            h.Patch(AccessTools.Method(typeof(Ammunition), "DestroyAmmunitionObject", Type.EmptyTypes),
                prefix: new HarmonyMethod(typeof(PlayerAirDefense), "OnAmmoDestroyed"));
        }

        internal static void Reset()
        {
            dfaaShells.Clear();
            particleOwners.Clear();
        }

        internal static void TagDfaaShell(Ammunition shell)
        {
            if (shell == null) return;
            if (dfaaShells.Count >= MaxTrackedShells)
                dfaaShells.RemoveWhere(s => s == null || !s.gameObject.activeInHierarchy);
            if (dfaaShells.Count < MaxTrackedShells)
                dfaaShells.Add(shell);
        }

        internal static bool ConsumeDfaaShell(Ammunition shell)
        {
            return shell != null && dfaaShells.Remove(shell);
        }

        private static void OnAmmoDestroyed(Ammunition __instance)
        {
            if (__instance != null && dfaaShells.Count != 0)
                dfaaShells.Remove(__instance);
        }

        // NationalDeck owns the default country and per-ship choice. The active set can only be
        // entered by a player ship whose native visual equipment and ownership passed the adapter.
        private static bool Applies(Unit unit)
        {
            return Enabled && unit != null && unit.faction == Faction.Player && unit.unitSea != null && unit.unitData != null &&
                unit.unitData.unitType == UnitType.Sea && ConsumableCoordination.AirEnabledFor(unit);
        }

        private static bool IsEligibleAirTarget(WeaponMount mount, int index, out Unit target)
        {
            target = null;
            if (mount == null || mount.ammoType != AmmoType.Shell || mount.mountData == null || !mount.mountData.isDualPurpose)
                return false;
            if (mount.targetUnits == null || index < 0 || index >= mount.targetUnits.Length)
                return false;
            if (mount.mountFireAtPosition != null && index < mount.mountFireAtPosition.Length && mount.mountFireAtPosition[index])
                return false;
            Unit candidate = mount.targetUnits[index];
            if (candidate == null || candidate.isDestroyed || candidate.isParked || candidate.faction != Faction.Enemy ||
                candidate.unitAir == null || candidate.unitAir.shootDown)
                return false;
            target = candidate;
            return true;
        }

        private static Vector3 MuzzlePosition(WeaponMount mount, int index)
        {
            if (mount.elevateTransforms != null && index < mount.elevateTransforms.Length && mount.elevateTransforms[index] != null)
                return mount.elevateTransforms[index].position;
            if (mount.baseTransforms != null && index < mount.baseTransforms.Length && mount.baseTransforms[index] != null)
                return mount.baseTransforms[index].position;
            return mount.parentUnit != null ? mount.parentUnit.transform.position : Vector3.zero;
        }

        internal static Vector3 PredictAircraftPosition(Vector3 pos, Vector3 forward, float speed,
            float verticalSpeed, float turnRateDegPerSec, float time)
        {
            if (time <= 0f) return pos;
            Vector3 vel = forward * speed;
            vel.y -= verticalSpeed;
            float y = Mathf.Max(1.5f, pos.y + vel.y * time);
            float omega = turnRateDegPerSec * Mathf.Deg2Rad;
            if (Mathf.Abs(omega) < 0.005f)
                return new Vector3(pos.x + vel.x * time, y, pos.z + vel.z * time);

            float maxArcTime = Mathf.Min(2.5f, (55f * Mathf.Deg2Rad) / Mathf.Abs(omega));
            float tArc = Mathf.Min(time, maxArcTime);
            float theta = omega * tArc;
            float sinT = Mathf.Sin(theta);
            float cosT = Mathf.Cos(theta);
            float vx = vel.x;
            float vz = vel.z;
            float px = vz;
            float pz = -vx;
            float invOmega = 1f / omega;
            float dx = (sinT * invOmega) * vx + ((1f - cosT) * invOmega) * px;
            float dz = (sinT * invOmega) * vz + ((1f - cosT) * invOmega) * pz;
            float tRem = time - tArc;
            if (tRem > 0f)
            {
                float endVx = cosT * vx + sinT * px;
                float endVz = cosT * vz + sinT * pz;
                dx += endVx * tRem;
                dz += endVz * tRem;
            }
            return new Vector3(pos.x + dx, y, pos.z + dz);
        }

        internal static bool TrySolveAirIntercept(Vector3 muzzlePos, float shellSpeed, float gravityDown, float fixedDt,
            float maxRange, Vector3 airPos, Vector3 airFwd, float airSpeed, float airVertSpeed, float airTurnRateDeg,
            float leadBiasSec, out Vector3 aimPoint, out Vector3 launchVel, out float flightTime)
        {
            aimPoint = airPos;
            launchVel = Vector3.forward;
            flightTime = 0f;
            if (!(shellSpeed > 1f) || float.IsNaN(shellSpeed) || float.IsInfinity(shellSpeed)) return false;
            if (gravityDown < 0f || float.IsNaN(gravityDown) || float.IsInfinity(gravityDown)) gravityDown = 0.98f;
            if (fixedDt < 0f || float.IsNaN(fixedDt) || float.IsInfinity(fixedDt)) fixedDt = 0.02f;

            float t = Mathf.Clamp(Vector3.Distance(muzzlePos, airPos) / shellSpeed, 0.05f, 30f);
            for (int iter = 0; iter < 8; iter++)
            {
                Vector3 predicted = PredictAircraftPosition(airPos, airFwd, airSpeed, airVertSpeed, airTurnRateDeg, t + leadBiasSec);
                Vector3 d = predicted - muzzlePos;
                d.y += 0.5f * gravityDown * t * (t + fixedDt);
                float nextT = d.magnitude / shellSpeed;
                if (float.IsNaN(nextT) || float.IsInfinity(nextT) || nextT <= 0.01f || nextT > 35f)
                    return false;
                bool converged = Mathf.Abs(nextT - t) < 0.0005f;
                t = nextT;
                if (converged) break;
            }

            aimPoint = PredictAircraftPosition(airPos, airFwd, airSpeed, airVertSpeed, airTurnRateDeg, t + leadBiasSec);
            if (float.IsNaN(aimPoint.x) || float.IsNaN(aimPoint.y) || float.IsNaN(aimPoint.z)) return false;
            if (maxRange > 0f && Vector3.Distance(muzzlePos, aimPoint) > maxRange * 1.05f) return false;

            Vector3 delta = aimPoint - muzzlePos;
            delta.y += 0.5f * gravityDown * t * (t + fixedDt);
            launchVel = delta / t;
            if (launchVel.sqrMagnitude < 0.1f || float.IsNaN(launchVel.x) || float.IsNaN(launchVel.y) || float.IsNaN(launchVel.z))
                return false;
            flightTime = Mathf.Clamp(t, 0.1f, 30f);
            return true;
        }

        internal static bool TrySolveDirectPoint(Vector3 muzzlePos, Vector3 targetPoint, float shellSpeed,
            float gravityDown, float fixedDt, out Vector3 launchVel, out float flightTime)
        {
            launchVel = Vector3.forward;
            flightTime = 0f;
            if (!(shellSpeed > 1f) || float.IsNaN(shellSpeed) || float.IsInfinity(shellSpeed)) return false;
            float t = Mathf.Clamp(Vector3.Distance(muzzlePos, targetPoint) / shellSpeed, 0.05f, 30f);
            for (int iter = 0; iter < 6; iter++)
            {
                Vector3 d = targetPoint - muzzlePos;
                d.y += 0.5f * gravityDown * t * (t + fixedDt);
                float nextT = d.magnitude / shellSpeed;
                if (float.IsNaN(nextT) || float.IsInfinity(nextT) || nextT <= 0.01f || nextT > 35f)
                    return false;
                bool converged = Mathf.Abs(nextT - t) < 0.0005f;
                t = nextT;
                if (converged) break;
            }
            Vector3 delta = targetPoint - muzzlePos;
            delta.y += 0.5f * gravityDown * t * (t + fixedDt);
            launchVel = delta / t;
            if (launchVel.sqrMagnitude < 0.1f || float.IsNaN(launchVel.x) || float.IsNaN(launchVel.y) || float.IsNaN(launchVel.z))
                return false;
            flightTime = Mathf.Clamp(t, 0.1f, 30f);
            return true;
        }

        private static bool UpdateAccurateIntercept(WeaponMount mount, int index)
        {
            Unit target;
            if (!Applies(mount.parentUnit) || !IsEligibleAirTarget(mount, index, out target)) return false;
            if (mount.v0 == null || index >= mount.v0.Length || mount.interceptPoints == null ||
                index >= mount.interceptPoints.Length || mount.interceptTimes == null || index >= mount.interceptTimes.Length)
                return false;

            Vector3 muzzle = MuzzlePosition(mount, index);
            float shellSpeed = mount.v0[index];
            float gDown = -Utilities.gravity.y;
            if (gDown <= 0.01f) gDown = 0.98f;
            Vector3 aimPoint, launchVel;
            float flightTime;
            if (!TrySolveAirIntercept(muzzle, shellSpeed, gDown, Time.fixedDeltaTime, mount.mountData.maxRange,
                target.transform.position, target.transform.forward, target.currentActualSpeed,
                target.unitAir.verticalSpeed, target.currentTurnRate, RedCloudLeadSecondsValue,
                out aimPoint, out launchVel, out flightTime))
                return false;

            mount.interceptPoints[index] = aimPoint;
            mount.interceptTimes[index] = flightTime;
            return true;
        }

        private static bool OverrideAirIntercept(WeaponMount __instance, int index)
        {
            return !UpdateAccurateIntercept(__instance, index);
        }

        private static void TrackAirIntercept(WeaponMount __instance, int index)
        {
            UpdateAccurateIntercept(__instance, index);
        }

        private static void RefineAirShell(WeaponMount mount, int index, Ammunition shell, ref float yaw, ref float pitch)
        {
            if (mount == null || shell == null || !Applies(mount.parentUnit)) return;
            TagDfaaShell(shell);
            if (shell.ammunitionTimer == null) return;

            Unit target;
            if (!IsEligibleAirTarget(mount, index, out target)) return;
            if (mount.v0 == null || index < 0 || index >= mount.v0.Length) return;

            Vector3 muzzle = MuzzlePosition(mount, index);
            float shellSpeed = mount.v0[index] + shell.additionalV;
            float gDown = -Utilities.gravity.y;
            if (gDown <= 0.01f) gDown = 0.98f;

            Vector3 aimPoint, launchVel;
            float flightTime;
            if (!TrySolveAirIntercept(muzzle, shellSpeed, gDown, Time.fixedDeltaTime, mount.mountData.maxRange,
                target.transform.position, target.transform.forward, target.currentActualSpeed,
                target.unitAir.verticalSpeed, target.currentTurnRate, RedCloudLeadSecondsValue,
                out aimPoint, out launchVel, out flightTime))
                return;

            float accuracy = Finite(Accuracy, 1.8f, 1f, 3f);
            float spreadScale = 1.8f / accuracy;
            Vector3 fwd = target.transform.forward;
            Vector3 horizFwd = new Vector3(fwd.x, 0f, fwd.z);
            if (horizFwd.sqrMagnitude < 1e-4f) horizFwd = Vector3.forward;
            else horizFwd.Normalize();
            Vector3 lateral = new Vector3(horizFwd.z, 0f, -horizFwd.x);

            Vector3 scattered = aimPoint
                + lateral * UnityEngine.Random.Range(-0.95f * spreadScale, 0.95f * spreadScale)
                + horizFwd * UnityEngine.Random.Range(-0.6f * spreadScale, 1.1f * spreadScale)
                + Vector3.up * UnityEngine.Random.Range(-0.45f * spreadScale, 0.45f * spreadScale);
            if (scattered.y < 1.5f) scattered.y = 1.5f;

            Vector3 finalVel;
            float finalTime;
            if (!TrySolveDirectPoint(muzzle, scattered, shellSpeed, gDown, Time.fixedDeltaTime, out finalVel, out finalTime))
            {
                finalVel = launchVel;
                finalTime = flightTime;
            }

            float mag = finalVel.magnitude;
            if (mag <= 0.1f || float.IsNaN(mag) || float.IsInfinity(mag)) return;
            yaw = Mathf.Atan2(finalVel.x, finalVel.z) * Mathf.Rad2Deg;
            pitch = -Mathf.Asin(Mathf.Clamp(finalVel.y / mag, -1f, 1f)) * Mathf.Rad2Deg;
            shell.ammunitionTimer.timeToRun = finalTime;
            shell.ammunitionTimer.timer = 0f;
        }

        private static void BeforeParticleHit(AAAParticleCollisions __instance, GameObject other, out float __state)
        {
            __state = -1f;
            if (!Enabled || __instance == null || other == null) return;
            float mult = Finite(ContinuousAaDamageMultiplier, 1.5f, 1f, 4f);
            if (mult <= 1.001f) return;

            Unit target = other.GetComponent<Unit>();
            if (target == null || target.faction != Faction.Enemy || target.unitAir == null) return;

            Unit owner;
            if (!particleOwners.TryGetValue(__instance, out owner) || owner == null)
            {
                owner = __instance.GetComponentInParent<Unit>();
                particleOwners[__instance] = owner;
            }
            if (!Applies(owner)) return;

            __state = __instance.damage;
            __instance.damage = __state * mult;
        }

        private static Exception AfterParticleHit(AAAParticleCollisions __instance, Exception __exception, float __state)
        {
            if (__state >= 0f && __instance != null)
                __instance.damage = __state;
            return __exception;
        }

        private static float Narrow(float sample, float center)
        {
            float factor = Finite(Accuracy, 1.8f, 1f, 3f);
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

        private static bool TryGetLocalOperand(CodeInstruction ins, out object operand)
        {
            operand = null;
            if (ins.opcode == OpCodes.Stloc_0 || ins.opcode == OpCodes.Ldloc_0) { operand = (byte)0; return true; }
            if (ins.opcode == OpCodes.Stloc_1 || ins.opcode == OpCodes.Ldloc_1) { operand = (byte)1; return true; }
            if (ins.opcode == OpCodes.Stloc_2 || ins.opcode == OpCodes.Ldloc_2) { operand = (byte)2; return true; }
            if (ins.opcode == OpCodes.Stloc_3 || ins.opcode == OpCodes.Ldloc_3) { operand = (byte)3; return true; }
            if (ins.opcode == OpCodes.Stloc_S || ins.opcode == OpCodes.Stloc ||
                ins.opcode == OpCodes.Ldloc_S || ins.opcode == OpCodes.Ldloc)
            {
                operand = ins.operand;
                return operand != null;
            }
            return false;
        }

        private static CodeInstruction MakeLdloca(object operand)
        {
            if (operand is LocalBuilder) return new CodeInstruction(OpCodes.Ldloca, operand);
            if (operand is byte) return new CodeInstruction(OpCodes.Ldloca_S, (byte)operand);
            if (operand is LocalVariableInfo) return new CodeInstruction(OpCodes.Ldloca, (short)((LocalVariableInfo)operand).LocalIndex);
            if (operand is int) return new CodeInstruction(OpCodes.Ldloca, (short)(int)operand);
            return new CodeInstruction(OpCodes.Ldloca, operand);
        }

        private static CodeInstruction MakeLdloc(object operand)
        {
            if (operand is LocalBuilder) return new CodeInstruction(OpCodes.Ldloc, operand);
            if (operand is byte)
            {
                byte idx = (byte)operand;
                if (idx == 0) return new CodeInstruction(OpCodes.Ldloc_0);
                if (idx == 1) return new CodeInstruction(OpCodes.Ldloc_1);
                if (idx == 2) return new CodeInstruction(OpCodes.Ldloc_2);
                if (idx == 3) return new CodeInstruction(OpCodes.Ldloc_3);
                return new CodeInstruction(OpCodes.Ldloc_S, idx);
            }
            if (operand is LocalVariableInfo) return new CodeInstruction(OpCodes.Ldloc, (short)((LocalVariableInfo)operand).LocalIndex);
            if (operand is int) return new CodeInstruction(OpCodes.Ldloc, (short)(int)operand);
            return new CodeInstruction(OpCodes.Ldloc, operand);
        }

        // Match only the airTarget branch of the live SpawnAmmo iterator. Other shell
        // modes, including ManualDispersion's surface-fire adjustment, remain untouched.
        private static IEnumerable<CodeInstruction> AirShells(IEnumerable<CodeInstruction> instructions, MethodBase original)
        {
            var code = new List<CodeInstruction>(instructions);
            var state = original.DeclaringType;
            var mount = AccessTools.Field(state, "<>4__this");
            var indexField = AccessTools.Field(state, "index");
            var flag = AccessTools.Field(state, "airTarget");
            var mark = AccessTools.Field(typeof(Ammunition), "airTarget");
            var range = AccessTools.Method(typeof(UnityEngine.Random), "Range", new[] { typeof(float), typeof(float) });
            int start = code.FindIndex(i => i.LoadsField(flag));
            int end = code.FindIndex(i => i.StoresField(mark));
            if (start < 0 || end <= start || mount == null || mount.FieldType != typeof(WeaponMount) || indexField == null)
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

            object yawLocal, pitchLocal, shellLocal;
            if (sites[0] + 2 >= end || sites[1] + 2 >= end || end < 2 ||
                !TryGetLocalOperand(code[sites[0] + 2], out yawLocal) ||
                !TryGetLocalOperand(code[sites[1] + 2], out pitchLocal) ||
                !TryGetLocalOperand(code[end - 2], out shellLocal))
                throw new InvalidOperationException("SpawnAmmo air locals changed.");

            code.InsertRange(end + 1, new[] {
                new CodeInstruction(OpCodes.Ldarg_0), new CodeInstruction(OpCodes.Ldfld, mount),
                new CodeInstruction(OpCodes.Ldarg_0), new CodeInstruction(OpCodes.Ldfld, indexField),
                MakeLdloc(shellLocal),
                MakeLdloca(yawLocal),
                MakeLdloca(pitchLocal),
                new CodeInstruction(OpCodes.Call, AccessTools.Method(typeof(PlayerAirDefense), "RefineAirShell"))
            });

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
