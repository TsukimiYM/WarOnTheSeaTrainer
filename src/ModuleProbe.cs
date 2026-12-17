using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using UnityEngine.UI;
using WorldMapStrategyKit;

namespace WotsTrainer109A
{
    internal enum ModuleId
    {
        CampaignLifecycle,
        CampaignOverlay,
        InputIsolation,
        SaveAndBattleBridge,
        FleetSensors,
        CarrierEditor,
        PortShips,
        CarrierCooldown,
        CarrierWeather,
        ManualAimLead,
        ManualDispersion,
        PlayerAirDefense,
        BaseAirSuppression,
        BaseAirWing,
        AircraftRegistry
    }

    internal static class ModuleProbe
    {
        internal static bool Probe(ModuleId id, out string reason)
        {
            try
            {
                switch (id)
                {
                    case ModuleId.CampaignLifecycle: CheckCampaignLifecycle(); break;
                    case ModuleId.AircraftRegistry:
                        RequireMethod(typeof(EngagementManager), "BuildUnitDictionaries");
                        RequireMethod(typeof(CampaignManager), "LoadCampaign", typeof(string));
                        RequireFields(typeof(CampaignManager), "campaignData", "playerMobile");
                        RequireFields(typeof(CampaignData), "playerMobileObjectSaveData", "playerAirScoutData");
                        RequireFields(typeof(MobileMapObject), "type", "unitPrefabs");
                        RequireFields(typeof(EngagementManager), "unitAirDictionary", "unitDataDictionary");
                        RequireFields(typeof(AssetLoader), "fullPathLocations");
                        RequireFields(typeof(UnitListData), "payloadDisplayNames", "payloadIndexes", "endurance", "resourceCost");
                        break;
                    case ModuleId.BaseAirWing: CheckBaseAirWing(); break;
                    case ModuleId.BaseAirSuppression: CheckBaseAirSuppression(); break;
                    case ModuleId.CampaignOverlay: CheckCampaignOverlay(); break;
                    case ModuleId.InputIsolation: CheckInputIsolation(); break;
                    case ModuleId.SaveAndBattleBridge: CheckSaveAndBattleBridge(); break;
                    case ModuleId.FleetSensors: CheckFleetSensors(); break;
                    case ModuleId.CarrierEditor: CheckCarrierEditor(); break;
                    case ModuleId.PortShips: CheckPortShips(); break;
                    case ModuleId.CarrierCooldown: CheckCarrierCooldown(); break;
                    case ModuleId.CarrierWeather: CheckCarrierWeather(); break;
                    case ModuleId.ManualAimLead: CheckManualAimLead(); break;
                    case ModuleId.ManualDispersion: CheckManualDispersion(); break;
                    case ModuleId.PlayerAirDefense: CheckPlayerAirDefense(); break;
                    default:
                        reason = "未知模块 " + id + "。";
                        return false;
                }
                reason = String.Empty;
                return true;
            }
            catch (Exception error)
            {
                reason = error.Message;
                return false;
            }
        }

        internal static MethodInfo ResolveSpawnAmmoIterator()
        {
            var args = new[] { typeof(int), typeof(int), typeof(bool), typeof(float), typeof(float) };
            var factory = AccessTools.Method(typeof(WeaponMount), "SpawnAmmos", args) ??
                AccessTools.Method(typeof(WeaponMount), "SpawnAmmo", args);
            var iterator = factory == null ? null : AccessTools.EnumeratorMoveNext(factory);
            if (iterator == null) throw new MissingMethodException("WeaponMount.SpawnAmmos/SpawnAmmo iterator");
            return iterator;
        }

        private static void CheckCampaignLifecycle()
        {
            var manager = typeof(CampaignManager);
            RequireMethod(manager, "StartCampaign", typeof(string));
            RequireMethod(manager, "LoadCampaign", typeof(string));
            RequireMethod(manager, "SaveCampaign", typeof(string));
            RequireMethod(manager, "ExportWorldData");
            RequireMethod(typeof(EngagementData), "SaveCombat", typeof(string));
            RequireMethod(typeof(CampaignInterface), "QuitCampaign");
            RequireFields(typeof(EngagementData), "isCampaignEngagement");
            RequireFields(manager, "playerMobile");
            RequireFields(typeof(GameObjectAnimator), "mobileMapObject");
            RequireFields(typeof(MobileMapObject), "mobileName", "unitPrefabs", "unitInstances", "currentFaction", "type");
            // The deletion hook is optional and checked during installation.
        }

        private static void CheckBaseAirWing()
        {
            var manager = typeof(CampaignManager);
            var location = typeof(MapLocation);
            RequireMethod(manager, "GetAirTypesAtLocation", location);
            RequireMethod(manager, "GetMapLocationObject", typeof(string));
            RequireMethod(manager, "CheckMapLandLoctionsAircraft", typeof(bool));
            RequireMethod(manager, "CheckMapLandLoctionsAircraft", typeof(bool), location);
            RequireMethod(manager, "CheckLocationTakeover", location);
            RequireMethod(manager, "SwitchMapLocationFaction", location, typeof(int));
            RequireFields(manager, "lastLandAircraft", "landMapLocations", "playerMobile", "aircraftPreparation");
            RequireFields(location, "locationID", "currentFaction", "airfieldLevel", "aircraft0", "aircraft0Numbers", "inTheAir", "destroyedAir", "locationName");
            RequireFields(typeof(CampaignInterface), "isSelectingAircraftType", "currentMapObject");
            RequireFields(typeof(EngagementManager), "unitAirDictionary", "unitDataDictionary");
            RequireFields(typeof(MobileMapObject), "type", "createdBy");
        }

        private static void CheckBaseAirSuppression()
        {
            var ai = typeof(CampaignAI);
            var manager = typeof(CampaignManager);
            var location = typeof(MapLocation);
            var mobile = typeof(MobileMapObject);
            RequireMethod(ai, "CheckAirfieldLaunchAirstrikeOnMobile", location, mobile);
            RequireMethod(ai, "CheckAirfieldLaunchFighterAirSupport", location, mobile);
            RequireMethod(ai, "CheckAirfieldSelfProtect", location);
            RequireMethod(ai, "CheckStrategicBombing");
            RequireMethod(manager, "TakeOverMapLocation", location, typeof(bool), typeof(bool));
            RequireMethod(manager, "CancelAircraftPreparation", mobile);
            RequireMethod(typeof(CampaignInterface), "SetFireToLocation", location, typeof(bool));
            RequireFields(typeof(CampaignInterface), "currentMapObject");
            RequireFields(manager, "landMapLocations", "aircraftPreparation");
            RequireFields(location, "locationID", "currentFaction", "airfieldLevel", "troops");
            RequireFields(mobile, "currentFaction", "createTimer");
        }

        private static void CheckCampaignOverlay()
        {
            RequireMethod(typeof(CampaignInterface), "SetContactColor", typeof(MobileMapObject), typeof(bool));
            RequireMethod(typeof(Utilities), "GetMaxSpotTime", typeof(MobileMapObject));
            RequireMethod(typeof(WMSK), "UpdateFogOfWarLayer");
            RequireFields(typeof(CampaignInterface), "map", "factionColours");
            RequireFields(typeof(CampaignManager), "otherMobile", "spottedContacts");
            RequireFields(typeof(MobileMapObject), "type", "currentFaction", "createTimer", "endurance", "spottedTimer");
            if (AccessTools.PropertyGetter(typeof(WMSK), "renderViewport") == null)
                throw new MissingMemberException(typeof(WMSK).FullName, "renderViewport");
        }

        private static void CheckInputIsolation()
        {
            RequireMethod(typeof(InputManager), "GetButtonDown", typeof(string), typeof(float), typeof(bool));
            RequireMethod(typeof(InputManager), "GetButtonHeld", typeof(string));
            RequireMethod(typeof(WMSK), "PerformUserInteraction");
            RequireMethod(typeof(ThirdPersonCamera), "Update");
            RequireMethod(typeof(ZoomedCamera), "Update");
            RequireMethod(typeof(MenuSystem), "Update");
        }

        private static void CheckSaveAndBattleBridge()
        {
            var manager = typeof(CampaignManager);
            RequireMethod(manager, "GetCampaignDataString");
            RequireMethod(manager, "LoadCampaign", typeof(string));
            RequireMethod(manager, "GenerateUnitGroupData", typeof(GameObjectAnimator), typeof(Vector3),
                typeof(float), typeof(float), typeof(int));
            RequireMethod(typeof(Utilities), "GetShipDisplayName", typeof(string), typeof(string), typeof(int));
            RequireMethod(typeof(EngagementData), "CreateUnitGroup", typeof(UnitGroupData));
            RequireMethod(typeof(PrefabBuilder), "ApplyMaterials", typeof(UnitType), typeof(Faction));
            RequireMethod(typeof(PrefabBuilder), "BuildModelPrefab", typeof(string), typeof(string), typeof(string),
                typeof(UnitType), typeof(Vector3), typeof(float), typeof(float), typeof(Faction), typeof(int), typeof(List<int>));
            RequireFields(typeof(UnitGroupData), "unitInstances", "unitPrefabs", "unitNames");
            RequireFields(typeof(MobileMapObject), "unitInstances", "unitPrefabs", "unitDisplayNames");
            RequireFields(typeof(PrefabBuilder), "modelReference", "everything");
            RequireFields(typeof(UnitModelReference), "materialName");
        }

        private static void CheckFleetSensors()
        {
            RequireMethod(typeof(CampaignManager), "SetMobileMapObjectSensors", typeof(MobileMapObject));
            RequireMethod(typeof(CampaignManager), "CheckMobileSpotMobile", typeof(List<GameObjectAnimator>),
                typeof(List<GameObjectAnimator>));
            RequireFields(typeof(MobileMapObject), "unitPrefabs", "airDetectionTotalRange", "surfaceDetectionTotalRange",
                "airDetectionBaseRange", "surfaceDetectionBaseRange", "passiveSonarBaseRange", "visualBaseRange");
            RequireFields(typeof(EngagementManager), "unitDataDictionary");
            RequireFields(typeof(UnitData), "airRadarStrength");
        }

        private static void CheckCarrierEditor()
        {
            var ui = typeof(CampaignInterface);
            var manager = typeof(CampaignManager);
            var fleet = typeof(MobileMapObject);
            var resupply = typeof(ResupplyShips);
            RequireMethod(ui, "OpenCreateAirStrike");
            RequireMethod(ui, "GetIndexOfFirstShipWithAircraft", fleet);
            RequireMethod(ui, "LaunchFirstIndexFound", fleet);
            RequireMethod(manager, "SetAircraftReturnedToShip", fleet, fleet, typeof(bool));
            RequireMethod(manager, "SetAircraftReturnedToShip", fleet, fleet);
            RequireMethod(manager, "GetShipAircraftAlreadyInAir", typeof(string), typeof(int), typeof(int));
            RequireMethod(manager, "CancelAircraftPreparation", fleet);
            RequireMethod(resupply, "ResetAircraft", fleet);
            RequireMethod(resupply, "GetShipAircraftCost", typeof(int), fleet);
            RequireMethod(resupply, "NumberOfMissingAircraftOnShip", fleet, typeof(int));
            RequireMethod(resupply, "GetShipAircraftRemainPercent", typeof(int), fleet);
            RequireMethod(typeof(SummaryStats), "CreateOwnedShipsList");
            RequireMethod(typeof(AutoPlayerManager), "CheckLaunchAutoScout", typeof(string));
            RequireMethod(typeof(AutoPlayerManager), "CheckLaunchAutoScout", typeof(string), typeof(int));
            RequireFields(typeof(UnitData), "aircraftOnBoard", "aircraftTotal");
            RequireFields(fleet, "unitPrefabs", "unitInstances", "currentAircraft", "aircraftCooldown");
        }

        private static void CheckPortShips()
        {
            var ui = typeof(CampaignInterface);
            var reference = typeof(UnitReference);
            var marker = typeof(GameObjectAnimator);
            var fleet = typeof(MobileMapObject);
            RequireMethod(ui, "SetLocationPanelData", marker);
            RequireMethod(ui, "OpenCreateTaskForce");
            RequireMethod(ui, "AddShipUI", typeof(bool));
            RequireMethod(ui, "ToggleAddShipUI");
            RequireMethod(ui, "AddShipToTaskForce", typeof(bool));
            RequireMethod(ui, "CheckSufficientCommandPoints");
            RequireMethod(ui, "PlayerDoneNewTaskForce");
            RequireMethod(ui, "ClearNewGroupData", fleet);
            RequireMethod(ui, "RefundUnpurchasedShips");
            RequireMethod(ui, "RemoveHighlightedShips");
            RequireMethod(ui, "SetPurchaseCost");
            RequireMethod(ui, "SelectMapObject", marker);
            RequireMethod(ui, "DisbandTaskForce", typeof(bool));
            RequireMethod(ui, "DestroyMapMobileObject", marker);
            RequireMethod(reference, "SetNamesInClassList", typeof(int));
            RequireMethod(reference, "DisplayUnitReference", typeof(string), typeof(UnitType));
            RequireMethod(reference, "PopulateUnitPulldown", typeof(List<string>),
                typeof(Dictionary<string, UnitListData>), typeof(Dropdown));
            RequireMethod(reference, "PopulateUnitReferencePulldowns");
            RequireMethod(reference, "IsShipClassAvailable", typeof(string));
            RequireMethod(typeof(EngagementManager), "BuildUnitDictionaries");
            RequireMethod(typeof(CampaignData), "InitialiseCampaignData", typeof(string));
            RequireMethod(typeof(FleetTools), "AppendPortShip", fleet, typeof(string), typeof(string), typeof(int),
                typeof(ShipEdit).MakeByRefType());
            RequireMethod(typeof(CampaignManager), "CheckRepairedShips");
            RequireMethod(typeof(CampaignManager), "IsShipPlayerNation", typeof(string));
            RequireMethod(typeof(Utilities), "GetUnitNationIndex", typeof(Unit));
            RequireMethod(typeof(Utilities), "GetUnitNation", typeof(string));
            RequireMethod(typeof(ResupplyShips), "GetShipResourceCost", typeof(int), fleet);
            RequireFields(typeof(EngagementManager), "unitSeaDictionary", "unitSeaOrderList");
            RequireFields(typeof(UnitListData), "cost", "available", "nation");
            RequireFields(typeof(MapLocation), "createShips", "currentFaction");
            RequireFields(typeof(Dropdown), "m_Value");
        }

        private static void CheckCarrierCooldown()
        {
            var ui = typeof(CampaignInterface);
            var manager = typeof(CampaignManager);
            var mmo = typeof(MobileMapObject);
            var location = typeof(MapLocation);
            RequireMethod(ui, "CreateNewMobileObject", typeof(CampaignObjectType), mmo, typeof(Vector2),
                typeof(bool), typeof(List<string>), typeof(string));
            RequireMethod(ui, "SetAirStrikeDataText");
            RequireMethod(ui, "MoveMobileToDestination", typeof(GameObjectAnimator), typeof(Vector2), typeof(bool), typeof(bool));
            RequireMethod(manager, "SetAircraftReturnedToShip", mmo, mmo);
            RequireMethod(manager, "SetAircraftReturnedToShip", mmo, mmo, typeof(bool));
            RequireMethod(manager, "SetAircraftReturnedToLocation", mmo, typeof(int), typeof(bool));
            RequireMethod(manager, "ApplyCooldownToAirLauncher", location, mmo, typeof(int), mmo);
            RequireMethod(manager, "GetMapLocationObject", typeof(string));
            RequireMethod(manager, "GetShipMMOThatCreatedAir", mmo, typeof(int).MakeByRefType());
            RequireMethod(manager, "RefreshAirData", mmo);
            RequireMethod(manager, "GetMobileMapObjectSpeed", mmo);
            RequireMethod(typeof(GameObjectAnimator), "Stop");
            RequireFields(ui, "newTaskForce", "currentMapObject", "isSelectingAircraftType", "airStrikeDataText",
                "prefabsToLaunch", "numberToLaunch", "payloadDropdown");
            RequireFields(typeof(AutoPlayerManager), "autoPlayerMMO");
            RequireFields(typeof(GameObjectAnimator), "type", "mobileMapObject");
            RequireFields(manager, "playerMobile", "landMapLocations", "aircraftPreparation");
            RequireFields(mmo, "type", "currentFaction", "unitPrefabs", "aircraftCooldown", "createTimer",
                "createdBy", "createdByGOA", "cooldown", "speedLevel", "gameObjectAnimator", "endurance", "mapWaypoints");
            RequireFields(location, "aircraftCooldown", "currentFaction", "gameObjectAnimator");
            RequireFields(typeof(EngagementManager), "unitDataDictionary");
            RequireFields(typeof(UnitData), "aircraftOnBoard");
        }

        private static void CheckCarrierWeather()
        {
            var ui = typeof(CampaignInterface);
            var manager = typeof(CampaignManager);
            RequireMethod(manager, "GetMapLocationObject", typeof(string));
            RequireFields(manager, "landMapLocations", "playerMobile");
            RequireFields(typeof(MapLocation), "airfieldLevel", "currentFaction");
            RequireFields(typeof(EngagementManager), "unitDataDictionary");
            RequireFields(typeof(UnitData), "aircraftOnBoard");
            RequireFields(typeof(MobileMapObject), "unitPrefabs", "currentFaction", "type");
            RequireMethod(ui, "CheckAirAllowed");
            RequireMethod(ui, "CheckAirAllowed", typeof(MobileMapObject));
            RequireMethod(manager, "CheckAirWeatherReturn", typeof(MobileMapObject));
            RequireMethod(manager, "CheckAirEndurance", typeof(List<GameObjectAnimator>), typeof(bool));
            RequireMethod(typeof(AutoPlayerManager), "MoveGoaToEscorted", typeof(GameObjectAnimator));
            RequireMethod(typeof(AutoPlayerManager), "CheckLaunchAutoScout", typeof(string), typeof(int));
            RequireMethod(manager, "Check5Min");
            RequireMethod(manager, "IsOutsideAirOps");
            RequireFields(typeof(MobileMapObject), "createdBy", "endurance");
            RequireFields(typeof(CampaignData), "airOpHours", "playerAirScoutData");
            RequireFields(typeof(AutoPlayerManager), "playerAirScoutEscorting");
        }

        private static void CheckManualAimLead()
        {
            RequireMethod(typeof(Map), "DrawWeaponWaypoint");
            RequireMethod(typeof(Utilities), "GetElevationToRange", typeof(Vector3), typeof(Vector3), typeof(float), typeof(float));
            RequireMethod(typeof(Utilities), "ConvertKnotToMetrePerSecond", typeof(float));
            RequireFields(typeof(Map), "mapMain", "weaponWaypointIsOn", "weaponLineRender", "bearingDistanceText");
            RequireFields(typeof(AmmunitionMoveTorpedo), "runSpeeds", "runSpeed");
            RequireFields(typeof(CombatInterface), "currentUnit", "currentWeaponIndex", "fireAtPositionToggle");
            RequireFields(typeof(WeaponMount), "v0", "elevateTransforms");
        }

        private static void CheckManualDispersion()
        {
            var iterator = ResolveSpawnAmmoIterator();
            RequireFields(iterator.DeclaringType, "<>4__this", "index", "airTarget", "currentSolution");
        }

        private static void CheckPlayerAirDefense()
        {
            RequireMethod(typeof(WeaponAAA), "UpdateMounts", typeof(float));
            RequireMethod(typeof(EngagementManager), "ClearEngagementScene");
            var iterator = ResolveSpawnAmmoIterator();
            RequireFields(iterator.DeclaringType, "<>4__this", "airTarget");
            RequireFields(typeof(WeaponAAA), "offset", "targetUnits");
            RequireFields(typeof(Ammunition), "airTarget");
            RequireFields(typeof(UnitData), "nationIndex");
        }

        private static void RequireMethod(Type owner, string name, params Type[] args)
        {
            if (AccessTools.Method(owner, name, args) == null) throw new MissingMethodException(owner.FullName, name);
        }

        private static void RequireFields(Type owner, params string[] names)
        {
            foreach (string name in names)
                if (AccessTools.Field(owner, name) == null) throw new MissingFieldException(owner.FullName, name);
        }
    }
}
