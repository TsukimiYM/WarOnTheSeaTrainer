using System;
using System.Collections.Generic;

namespace WotsAirOps
{
    public struct AircraftSpec
    {
        public string prefab;
        public AircraftCategory category;
        public bool landOnSea;
        public float rearmTimeSeconds;
        public float takeoffTimeSeconds;
        public float landingTimeSeconds;

        public static AircraftSpec CreateDefault(string prefab)
        {
            AircraftSpec spec = new AircraftSpec();
            spec.prefab = prefab ?? string.Empty;
            spec.category = AircraftCategory.Unspecified;
            spec.landOnSea = false;
            spec.rearmTimeSeconds = -1f;
            spec.takeoffTimeSeconds = -1f;
            spec.landingTimeSeconds = -1f;
            return spec;
        }
    }

    public struct PlatformSpec
    {
        public string platformId;
        public AirPlatformKind kind;
        public int maxCapacity;
        public bool canRecoverSeaplanes;
        public List<string> blacklist;

        public static PlatformSpec FromRoster(AirPlatformRoster roster)
        {
            PlatformSpec spec = new PlatformSpec();
            if (roster != null)
            {
                spec.platformId = roster.platformId;
                spec.kind = roster.Kind;
                spec.maxCapacity = roster.maxCapacity;
                spec.canRecoverSeaplanes = roster.Kind == AirPlatformKind.SeaplaneShip;
                spec.blacklist = roster.blacklistOverride;
            }
            return spec;
        }
    }

    public struct AirOpsContext
    {
        public bool isTactical;
        public bool platformDestroyed;
        public bool flightDeckDamaged;
        public bool airfieldBombarded;
        public bool shipOnFire;
        public float shipListDegrees;
        public bool weatherBlocked;
        public bool nightBlocked;

        public static AirOpsContext Default
        {
            get { return new AirOpsContext(); }
        }
    }

    public struct AirOpsAvailability
    {
        public AirOpsBlockReason launchBlocks;
        public AirOpsBlockReason recoveryBlocks;

        public bool CanLaunch
        {
            get { return this.launchBlocks == AirOpsBlockReason.None; }
        }

        public bool CanRecover
        {
            get { return this.recoveryBlocks == AirOpsBlockReason.None; }
        }
    }

    public struct AirOpsDecision
    {
        public bool allowed;
        public string reasonCode;
        public AirOpsBlockReason blockReasons;

        public static AirOpsDecision Ok()
        {
            AirOpsDecision d = new AirOpsDecision();
            d.allowed = true;
            d.reasonCode = "OK";
            d.blockReasons = AirOpsBlockReason.None;
            return d;
        }

        public static AirOpsDecision Deny(string reasonCode, AirOpsBlockReason blockReasons = AirOpsBlockReason.None)
        {
            AirOpsDecision d = new AirOpsDecision();
            d.allowed = false;
            d.reasonCode = reasonCode ?? "DENIED";
            d.blockReasons = blockReasons;
            return d;
        }
    }

    public interface IAirOpsLockoutProvider
    {
        void EvaluateLockouts(
            AirPlatformRoster roster,
            AirOpsContext context,
            ref AirOpsBlockReason launchBlocks,
            ref AirOpsBlockReason recoveryBlocks);
    }

    public static class AirOpsRules
    {
        // Prototype default (D2): do not block cross-platform transfers by category yet;
        // toggle to true once unit/air data files are fully tagged in Phase 5.
        public static bool EnforceCategoryRestrictions = false;

        // Generic prototype timing defaults (D5): overridden whenever UnitData provides >= 0 values.
        public static float DefaultRearmTimeSeconds = 900f;
        public static float DefaultTakeoffTimeSeconds = 180f;
        public static float DefaultLandingTimeSeconds = 180f;

        // Optional severe list threshold in degrees (< 0 disables automatic roll lockout until opted in).
        public static float SevereListThresholdDegrees = -1f;

        // Default airfield hangar capacity indexed by airfieldLevel (0..5).
        public static int[] DefaultAirfieldCapacityByLevel = new int[] { 0, 24, 36, 48, 64, 80 };

        private static readonly List<IAirOpsLockoutProvider> LockoutProviders = new List<IAirOpsLockoutProvider>();

        public static void RegisterLockoutProvider(IAirOpsLockoutProvider provider)
        {
            if (provider == null)
            {
                return;
            }
            if (!LockoutProviders.Contains(provider))
            {
                LockoutProviders.Add(provider);
            }
        }

        public static void UnregisterLockoutProvider(IAirOpsLockoutProvider provider)
        {
            if (provider == null)
            {
                return;
            }
            LockoutProviders.Remove(provider);
        }

        public static void ClearLockoutProviders()
        {
            LockoutProviders.Clear();
        }

        public static AircraftCategory ResolveAircraftCategory(string rawCategory, bool landOnSea)
        {
            if (!string.IsNullOrEmpty(rawCategory))
            {
                string trimmed = rawCategory.Trim();
                if (string.Equals(trimmed, "Carrier", StringComparison.OrdinalIgnoreCase))
                {
                    return AircraftCategory.Carrier;
                }
                if (string.Equals(trimmed, "Land", StringComparison.OrdinalIgnoreCase))
                {
                    return AircraftCategory.Land;
                }
                if (string.Equals(trimmed, "Seaplane", StringComparison.OrdinalIgnoreCase))
                {
                    return AircraftCategory.Seaplane;
                }
            }
            if (landOnSea)
            {
                return AircraftCategory.Seaplane;
            }
            return AircraftCategory.Unspecified;
        }

        public static float GetRearmTimeSeconds(AircraftSpec spec)
        {
            return spec.rearmTimeSeconds >= 0f ? spec.rearmTimeSeconds : DefaultRearmTimeSeconds;
        }

        public static float GetTakeoffTimeSeconds(AircraftSpec spec)
        {
            return spec.takeoffTimeSeconds >= 0f ? spec.takeoffTimeSeconds : DefaultTakeoffTimeSeconds;
        }

        public static float GetLandingTimeSeconds(AircraftSpec spec)
        {
            return spec.landingTimeSeconds >= 0f ? spec.landingTimeSeconds : DefaultLandingTimeSeconds;
        }

        public static int GetDefaultAirfieldCapacity(int airfieldLevel, int nativeAircraftSum)
        {
            int mapped = 0;
            if (airfieldLevel > 0 && DefaultAirfieldCapacityByLevel != null && DefaultAirfieldCapacityByLevel.Length > 0)
            {
                int idx = airfieldLevel;
                if (idx >= DefaultAirfieldCapacityByLevel.Length)
                {
                    idx = DefaultAirfieldCapacityByLevel.Length - 1;
                }
                mapped = DefaultAirfieldCapacityByLevel[idx];
            }
            return nativeAircraftSum > mapped ? nativeAircraftSum : mapped;
        }

        public static bool IsBlacklisted(AirPlatformRoster roster, PlatformSpec spec, string aircraftPrefab)
        {
            if (string.IsNullOrEmpty(aircraftPrefab))
            {
                return false;
            }
            if (ContainsPrefab(spec.blacklist, aircraftPrefab))
            {
                return true;
            }
            if (roster != null && ContainsPrefab(roster.blacklistOverride, aircraftPrefab))
            {
                return true;
            }
            return false;
        }

        private static bool ContainsPrefab(List<string> list, string aircraftPrefab)
        {
            if (list == null)
            {
                return false;
            }
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i], aircraftPrefab, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        public static AirOpsAvailability EvaluateOpsAvailability(AirPlatformRoster roster, AirOpsContext context)
        {
            AirOpsBlockReason launchBlocks = AirOpsBlockReason.None;
            AirOpsBlockReason recoveryBlocks = AirOpsBlockReason.None;

            if (roster == null || !roster.isOperational || context.platformDestroyed)
            {
                launchBlocks |= AirOpsBlockReason.PlatformDestroyed;
                recoveryBlocks |= AirOpsBlockReason.PlatformDestroyed;
            }

            if (roster != null && roster.lockout != null)
            {
                launchBlocks |= roster.lockout.GetActiveLaunchBlocks();
                recoveryBlocks |= roster.lockout.GetActiveRecoveryBlocks();
            }

            if (context.airfieldBombarded)
            {
                launchBlocks |= AirOpsBlockReason.AirfieldBombarded;
                recoveryBlocks |= AirOpsBlockReason.AirfieldBombarded;
            }

            if (context.shipOnFire)
            {
                launchBlocks |= AirOpsBlockReason.ShipOnFire;
                recoveryBlocks |= AirOpsBlockReason.ShipOnFire;
            }

            if (context.flightDeckDamaged)
            {
                launchBlocks |= AirOpsBlockReason.DeckDamaged;
                recoveryBlocks |= AirOpsBlockReason.DeckDamaged;
            }

            if (SevereListThresholdDegrees >= 0f && Math.Abs(context.shipListDegrees) >= SevereListThresholdDegrees)
            {
                launchBlocks |= AirOpsBlockReason.SevereList;
                recoveryBlocks |= AirOpsBlockReason.SevereList;
            }

            if (context.weatherBlocked)
            {
                launchBlocks |= AirOpsBlockReason.Weather;
                recoveryBlocks |= AirOpsBlockReason.Weather;
            }

            if (context.nightBlocked)
            {
                launchBlocks |= AirOpsBlockReason.NightOps;
                recoveryBlocks |= AirOpsBlockReason.NightOps;
            }

            for (int i = 0; i < LockoutProviders.Count; i++)
            {
                IAirOpsLockoutProvider provider = LockoutProviders[i];
                if (provider != null)
                {
                    provider.EvaluateLockouts(roster, context, ref launchBlocks, ref recoveryBlocks);
                }
            }

            AirOpsAvailability result = new AirOpsAvailability();
            result.launchBlocks = launchBlocks;
            result.recoveryBlocks = recoveryBlocks;
            return result;
        }

        public static bool IsCategoryAllowedOnPlatform(AircraftCategory category, AirPlatformKind kind, bool canRecoverSeaplanes)
        {
            if (!EnforceCategoryRestrictions)
            {
                return true;
            }
            switch (category)
            {
                case AircraftCategory.Land:
                    return kind == AirPlatformKind.Airfield;
                case AircraftCategory.Carrier:
                    return kind == AirPlatformKind.Carrier || kind == AirPlatformKind.Airfield;
                case AircraftCategory.Seaplane:
                    return kind == AirPlatformKind.Airfield || kind == AirPlatformKind.SeaplaneShip || canRecoverSeaplanes;
                default:
                    return true;
            }
        }

        public static AirOpsDecision CanLaunchFromPlatform(AirPlatformRoster source, AirOpsContext context)
        {
            if (source == null)
            {
                return AirOpsDecision.Deny("PLATFORM_NOT_FOUND", AirOpsBlockReason.PlatformDestroyed);
            }
            AirOpsAvailability avail = EvaluateOpsAvailability(source, context);
            if (!avail.CanLaunch)
            {
                return AirOpsDecision.Deny("LAUNCH_BLOCKED", avail.launchBlocks);
            }
            return AirOpsDecision.Ok();
        }

        public static AirOpsDecision CanAcceptAircraft(
            AirPlatformRoster target,
            PlatformSpec targetSpec,
            AircraftSpec aircraft,
            int count,
            AirOpsContext context,
            bool requireRecoveryAvailable = false,
            bool alreadyCommittedToTarget = false)
        {
            if (count <= 0)
            {
                return AirOpsDecision.Deny("INVALID_COUNT");
            }
            if (target == null)
            {
                return AirOpsDecision.Deny("PLATFORM_NOT_FOUND", AirOpsBlockReason.PlatformDestroyed);
            }
            if (!target.isOperational || context.platformDestroyed)
            {
                return AirOpsDecision.Deny("PLATFORM_NOT_OPERATIONAL", AirOpsBlockReason.PlatformDestroyed);
            }
            if (string.IsNullOrEmpty(aircraft.prefab))
            {
                return AirOpsDecision.Deny("INVALID_AIRCRAFT");
            }
            if (IsBlacklisted(target, targetSpec, aircraft.prefab))
            {
                return AirOpsDecision.Deny("AIRCRAFT_BLACKLISTED");
            }
            AirPlatformKind effectiveKind = targetSpec.kind != AirPlatformKind.Unknown ? targetSpec.kind : target.Kind;
            if (!IsCategoryAllowedOnPlatform(aircraft.category, effectiveKind, targetSpec.canRecoverSeaplanes))
            {
                return AirOpsDecision.Deny("CATEGORY_NOT_ALLOWED");
            }
            if (requireRecoveryAvailable)
            {
                AirOpsAvailability avail = EvaluateOpsAvailability(target, context);
                if (!avail.CanRecover)
                {
                    return AirOpsDecision.Deny("RECOVERY_BLOCKED", avail.recoveryBlocks);
                }
            }
            if (!alreadyCommittedToTarget && target.FreeCapacity() < count)
            {
                return AirOpsDecision.Deny("INSUFFICIENT_CAPACITY");
            }
            return AirOpsDecision.Ok();
        }
    }
}
