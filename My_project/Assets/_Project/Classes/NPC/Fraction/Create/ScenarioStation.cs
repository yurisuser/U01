using System;
using System.Collections.Generic;
using System.IO;
using _Project.DataAccess;
using _Project.Scripts.Const;
using _Project.Scripts.Galaxy.Config;
using _Project.Scripts.Galaxy.Data;
using _Project.Scripts.Stations;
using _Project.Scripts.Thinker;
using UnityEngine;

namespace _Project.Scripts.NPC.Fraction.Create
{
    // Одна запись задаёт станцию на звёздной орбите. Повтор id означает ещё одну линию.
    [Serializable]
    internal sealed class ScenarioStation
    {
        public string type;
        public int orbit;
        public int[] recipes;

        public static Station[] CreateAll(ScenarioStation[] stations, Fraction owner, in StarSys system)
        {
            if (stations == null || stations.Length == 0) return Array.Empty<Station>();
            var occupied = new HashSet<int>(system.PlanetOrbits ?? Array.Empty<int>());
            var result = new Station[stations.Length];
            for (int i = 0; i < stations.Length; i++)
            {
                var station = stations[i];
                if (station.orbit < StationConsts.MinimumOrbit || station.orbit > StarSysemConstants.OrbitSlots ||
                    !occupied.Add(station.orbit))
                    throw new InvalidDataException($"{system.Name}: орбита {station.orbit} занята или недоступна для {station.type}");
                result[i] = station.Create(owner, system.Name);
            }
            return result;
        }

        private Station Create(Fraction owner, string system)
        {
            var def = new StationTypeDef { PrefabKey = "station_test", BaseHull = StationConsts.BaseHull };
            var modules = new List<StationModule>
            {
                StationFactory.Module(EStationModuleType.Dock),
                StationFactory.Module(EStationModuleType.Trade)
            };
            var storage = new ProductionStoragePlan();
            bool factory = type == "Factory";
            if (factory != (recipes != null && recipes.Length > 0))
                throw new InvalidDataException($"{system}, орбита {orbit}: список рецептов обязателен только для завода");

            if (factory)
            {
                def.Key = "station_factory";
                def.Frame = EStationFrame.M;
                foreach (int id in recipes)
                {
                    if (!CATALOG.RecipesById.TryGetValue(id, out var recipe))
                        throw new InvalidDataException($"{system}, орбита {orbit}: нет рецепта {id}");
                    modules.Add(StationFactory.ProductionLine(id));
                    storage.AddLine(recipe);
                }
                modules.AddRange(storage.Stores());
            }
            else
            {
                // На обеих верфях пока работает только общая инфраструктура, включая док оборудования.
                def.Key = type switch
                {
                    "Default" => "station_default",
                    "SmallShipyard" => "station_shipyard_small",
                    "LargeShipyard" => "station_shipyard_large",
                    "EquipmentDock" => "station_equipment_dock",
                    _ => throw new InvalidDataException($"{system}, орбита {orbit}: неизвестная станция '{type}'")
                };
                modules.Add(StationFactory.Module(EStationModuleType.Storage));
                if (type != "Default") modules.Add(StationFactory.Module(EStationModuleType.Equipment));
            }

            StationFactory.AddReactors(modules);
            var position = Vector3.right * OrbitMath.PlanetOrbitIndexToUnits(orbit);
            var result = StationCreator.Create(def, owner, position, modules.ToArray());
            if (factory) storage.Apply(result.Storage);
            return result;
        }
    }
}
