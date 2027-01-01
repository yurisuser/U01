using System.Collections.Generic;
using System.Linq;
using _Project.CONST;
using _Project.DataAccess;
using _Project.Industry.Recipes;
using _Project.Items;
using _Project.Scripts.Const;
using _Project.Scripts.Galaxy.Data;
using _Project.Scripts.NPC.Fraction;
using _Project.Scripts.Galaxy.Config;
using _Project.Scripts.Thinker;
using UnityEngine;

namespace _Project.Scripts.Stations
{
    /// <summary>Дополняет сценарные станции базовой инфраструктурой и добычей.</summary>
    public static class StationSectorSeeder
    {
        private static readonly StationTypeDef DefaultDef = new()
        {
            Key = "station_test",
            PrefabKey = "station_test",
            DefaultModules = new[] { EStationModuleType.Storage, EStationModuleType.Dock, EStationModuleType.Trade, EStationModuleType.Reactor },
            BaseHull = StationConsts.BaseHull,
        };

        private static readonly StationTypeDef TradeDef = new()
        {
            Key = StationConsts.TradeStationKey, PrefabKey = DefaultDef.PrefabKey,
            DefaultModules = DefaultDef.DefaultModules, BaseHull = DefaultDef.BaseHull
        };

        private static readonly StationTypeDef MiningDef = new()
        {
            Key = "station_mining",
            PrefabKey = "station_test",
            BaseHull = StationConsts.BaseHull,
        };

        private static readonly StationTypeDef MediumMiningDef = new()
        {
            Key = MiningDef.Key, PrefabKey = MiningDef.PrefabKey,
            Frame = EStationFrame.M, BaseHull = MiningDef.BaseHull
        };

        public static void SpawnFactionStations(StarSys[] galaxy, ISet<int> authored = null)
        {
            if (galaxy == null || galaxy.Length == 0)
                return;

            var fractions = FractionService.GetAll();
            for (int i = 0; i < fractions.Count; i++)
                SpawnForFraction(galaxy, fractions[i], authored);

            SpawnMiningStations(galaxy, authored);
        }

        private static void SpawnMiningStations(StarSys[] galaxy, ISet<int> authored)
        {
            for (int systemIndex = 0; systemIndex < galaxy.Length; systemIndex++)
            {
                ref var sys = ref galaxy[systemIndex];
                if (sys.OwnerFrac == null || sys.OwnerFrac.Id <= 0)
                    continue;

                if (authored?.Contains(sys.OwnerFrac.HomeSector) == true) continue; // Включая залежи без действующих шахт.

                foreach (var group in CollectMiningSources(sys).GroupBy(s => (s.PlanetIndex, s.MoonIndex)))
                    PlaceMine(ref sys, group.ToArray());
            }
        }

        // Ручное размещение использует те же рецепты, склады и орбиты, что и автоматическое.
        internal static void PlaceMine(ref StarSys sys, int planet, int moon, List<ResourceDeposit> lines)
        {
            var sources = new MiningSource[lines.Count];
            for (int i = 0; i < sources.Length; i++)
            {
                var deposit = lines[i];
                var recipe = FindExtractionRecipe(deposit.ResourceId) ??
                    throw new System.InvalidOperationException($"{sys.Name}: нет рецепта добычи ресурса {deposit.ResourceId}");
                sources[i] = Source(planet, moon, deposit, recipe);
            }
            PlaceMine(ref sys, sources);
        }

        private static void PlaceMine(ref StarSys sys, MiningSource[] group)
        {
            var first = group[0];
            var modules = new List<StationModule>
            {
                StationFactory.Module(EStationModuleType.Dock),
                StationFactory.Module(EStationModuleType.Reactor),
                StationFactory.Module(EStationModuleType.Trade)
            };
            // Суммируем потребности линий одной орбиты, включая твёрдые материалы газовых шахт.
            var storage = new ProductionStoragePlan();
            foreach (var source in group) storage.AddLine(source.Recipe, source.Deposit);
            modules.AddRange(storage.Stores());

            int firstLine = modules.Count;
            int slot = firstLine;
            foreach (var source in group)
                modules.Add(StationFactory.Mine(StationStorage.Category(source.Recipe.Outputs[0].Key)));
            StationFactory.AddReactors(modules);
            var def = modules.Count <= StationConsts.SmallSlots ? MiningDef : MediumMiningDef;
            float angle = OrbitMath.SeedAngle(first.Deposit.ResourceId, first.Deposit.DepositId);
            int index = PlaceOrbitalStation(ref sys, first.PlanetIndex, first.MoonIndex, angle, def, modules.ToArray());
            foreach (var source in group)
            {
                if (!StationIndustry.TryAssignMine(sys, index, slot++, source.Recipe, source.Deposit.DepositId))
                    throw new System.InvalidOperationException("Недоступное месторождение станции NPC");
            }
            storage.Apply(sys.Stations[index].Storage);
            // Стартовый запас задаётся в ходах отдельно от вместимости в циклах.
            for (int line = firstLine; line < slot; line++)
                StationTickService.InitializeExtraction(sys, sys.Stations[index], line,
                    IndustryTradeConstants.InitialMineInputTurns, IndustryTradeConstants.InitialStockTurns);
        }

        // Торговая станция имеет собственный склад, док и рынок без производственных линий.
        internal static void PlaceTradeStation(ref StarSys sys, int planet, int? moon)
        {
            float angle = OrbitMath.SeedAngle(sys.Uid.Id, sys.PlanetSysArr[planet].OrbitIndex);
            PlaceOrbitalStation(ref sys, planet, moon, angle, TradeDef);
        }

        // Одна привязка для станций любого назначения. При отказе восстанавливаем прежний список.
        private static int PlaceOrbitalStation(ref StarSys sys, int planet, int? moon, float angle,
            StationTypeDef def, StationModule[] modules = null)
        {
            var position = FindOrbitalPosition(sys, planet, moon, angle);
            var previous = sys.Stations;
            AppendStation(ref sys, StationCreator.Create(def, sys.OwnerFrac, position, modules));
            int index = sys.Stations.Length - 1;
            if (StationIndustry.TryBind(sys, index, planet, moon)) return index;
            sys.Stations = previous;
            throw new System.IO.InvalidDataException($"{sys.Name}: орбита для {def.Key} занята или недоступна");
        }

        private static Vector3 FindOrbitalPosition(in StarSys sys, int planetIndex, int? moonIndex, float baseAngle)
        {
            var planet = sys.PlanetSysArr[planetIndex];
            var center = GetPlanetPosition(planet);
            // Станцию у луны размещаем со стороны, противоположной планете.
            if (moonIndex.HasValue)
            {
                int m = moonIndex.Value;
                var satellite = center + GetMoonPosition(planetIndex, m, planet.Moons[m]);
                return OrbitMath.FirstSatelliteOrbitPosition(satellite, satellite - center);
            }

            var obstacles = CollectCelestialPositions(sys);
            if (sys.Stations != null)
            {
                for (int i = 0; i < sys.Stations.Length; i++)
                    obstacles.Add(sys.Stations[i].Position);
            }

            // Сохраняем прежний радиус размещения станций у планет.
            const float orbitRadius = StarSysemConstants.PlanetOrbitUnit;
            var hasFirstMoon = TryGetFirstMoonAngle(planet, planetIndex, out var moonAngle);
            if (hasFirstMoon)
            {
                var plusPosition = center + new Vector3(
                    Mathf.Cos(moonAngle + StationConsts.PlacementStepRadians),
                    Mathf.Sin(moonAngle + StationConsts.PlacementStepRadians),
                    0f) * orbitRadius;
                var minusPosition = center + new Vector3(
                    Mathf.Cos(moonAngle - StationConsts.PlacementStepRadians),
                    Mathf.Sin(moonAngle - StationConsts.PlacementStepRadians),
                    0f) * orbitRadius;
                return ScorePosition(plusPosition, obstacles) >= ScorePosition(minusPosition, obstacles)
                    ? plusPosition
                    : minusPosition;
            }

            float bestScore = float.MinValue;
            Vector3 bestPosition = center + new Vector3(Mathf.Cos(baseAngle), Mathf.Sin(baseAngle), 0f) * orbitRadius;
            for (int i = 0; i < StationConsts.PlacementAttempts; i++)
            {
                // Порядок умножения и деления влияет на округление при сравнении позиций.
                float angle = baseAngle + i * Mathf.PI / StationConsts.PlacementStepsPerHalfOrbit;
                var candidate = center + new Vector3(
                    Mathf.Cos(angle) * orbitRadius,
                    Mathf.Sin(angle) * orbitRadius,
                    0f);

                float score = ScorePosition(candidate, obstacles);
                if (score > bestScore)
                {
                    bestScore = score;
                    bestPosition = candidate;
                }
            }

            return bestPosition;
        }

        private static bool TryGetFirstMoonAngle(PlanetSys planetSys, int planetIndex, out float angle)
        {
            if (planetSys.Moons != null)
            {
                for (int i = 0; i < planetSys.Moons.Length; i++)
                {
                    if (planetSys.Moons[i].OrbitIndex != 1)
                        continue;
                    angle = OrbitMath.MoonAngle(planetIndex, i, planetSys.Moons[i].OrbitIndex);
                    return true;
                }
            }

            angle = 0f;
            return false;
        }

        private static List<Vector3> CollectCelestialPositions(in StarSys sys)
        {
            var positions = new List<Vector3> { Vector3.zero };
            if (sys.PlanetSysArr == null)
                return positions;

            for (int planetIndex = 0; planetIndex < sys.PlanetSysArr.Length; planetIndex++)
            {
                var planetSys = sys.PlanetSysArr[planetIndex];
                var planetPosition = GetPlanetPosition(planetSys);
                positions.Add(planetPosition);
                if (planetSys.Moons == null)
                    continue;

                for (int moonIndex = 0; moonIndex < planetSys.Moons.Length; moonIndex++)
                    positions.Add(planetPosition + GetMoonPosition(planetIndex, moonIndex, planetSys.Moons[moonIndex]));
            }

            return positions;
        }

        private static float ScorePosition(Vector3 candidate, List<Vector3> obstacles)
        {
            float minDistance = float.MaxValue;
            for (int i = 0; i < obstacles.Count; i++)
                minDistance = Mathf.Min(minDistance, Vector3.Distance(candidate, obstacles[i]));
            return minDistance;
        }

        private static Vector3 GetPlanetPosition(PlanetSys planetSys)
        {
            float radius = Mathf.Max(0, planetSys.OrbitIndex) * StarSysemConstants.PlanetOrbitUnit;
            return new Vector3(
                Mathf.Cos(planetSys.OrbitPosition) * radius,
                Mathf.Sin(planetSys.OrbitPosition) * radius,
                0f);
        }

        private static Vector3 GetMoonPosition(int planetIndex, int moonIndex, Moon moon)
        {
            float radius = Mathf.Max(0, moon.OrbitIndex) * StarSysemConstants.MoonOrbitUnit;
            float angle = OrbitMath.MoonAngle(planetIndex, moonIndex, moon.OrbitIndex);
            return new Vector3(Mathf.Cos(angle) * radius, Mathf.Sin(angle) * radius, 0f);
        }

        private static List<MiningSource> CollectMiningSources(in StarSys sys)
        {
            var sources = new List<MiningSource>(StationConsts.MiningLinesPerSystem);
            var resourceIds = new HashSet<int>();
            if (sys.PlanetSysArr == null)
                return sources;

            for (int planetIndex = 0; planetIndex < sys.PlanetSysArr.Length; planetIndex++)
            {
                var planetSys = sys.PlanetSysArr[planetIndex];
                if (!planetSys.Planet.IsInhabited)
                    AddDeposits(planetSys.Planet.ResourceDeposits, planetIndex, -1, sources, resourceIds);

                if (planetSys.Moons == null)
                    continue;
                for (int moonIndex = 0; moonIndex < planetSys.Moons.Length; moonIndex++)
                    if (!planetSys.Moons[moonIndex].IsInhabited)
                        AddDeposits(planetSys.Moons[moonIndex].ResourceDeposits, planetIndex, moonIndex, sources, resourceIds);
            }

            return sources;
        }

        private static void AddDeposits(
            ResourceDeposit[] deposits,
            int planetIndex,
            int moonIndex,
            List<MiningSource> sources,
            HashSet<int> resourceIds)
        {
            if (deposits == null)
                return;
            for (int i = 0; i < deposits.Length && sources.Count < StationConsts.MiningLinesPerSystem; i++)
            {
                var deposit = deposits[i];
                if (resourceIds.Contains(deposit.ResourceId))
                    continue;

                var recipe = FindExtractionRecipe(deposit.ResourceId);
                if (recipe == null)
                    continue;

                resourceIds.Add(deposit.ResourceId);
                sources.Add(Source(planetIndex, moonIndex, deposit, recipe));
            }
        }

        private static MiningSource Source(int planetIndex, int moonIndex, ResourceDeposit deposit, Recipe recipe)
        {
            return new MiningSource
            {
                Deposit = deposit, PlanetIndex = planetIndex, MoonIndex = moonIndex >= 0 ? moonIndex : null, Recipe = recipe
            };
        }

        internal static Recipe FindExtractionRecipe(int resourceId)
        {
            if (resourceId <= 0 || CATALOG.Recipes == null)
                return null;

            for (int i = 0; i < CATALOG.Recipes.Count; i++)
            {
                var recipe = CATALOG.Recipes[i];
                if (recipe == null || recipe.Type != ERecipeType.Extraction || recipe.Outputs == null)
                    continue;
                if (!StationIndustry.IsOrbitalRecipe(recipe)) continue;

                for (int j = 0; j < recipe.Outputs.Length; j++)
                {
                    var output = recipe.Outputs[j];
                    if (output.Key.Type == EItemType.Item && output.Key.Id == resourceId)
                        return recipe;
                }
            }

            return null;
        }

        private sealed class MiningSource
        {
            public ResourceDeposit Deposit;
            public int PlanetIndex;
            public int? MoonIndex;
            public Recipe Recipe;
        }

        private static void SpawnForFraction(StarSys[] galaxy, Fraction fraction, ISet<int> authored)
        {
            if (fraction.HomeSector <= 0 || authored?.Contains(fraction.HomeSector) == true)
                return;

            for (int i = 0; i < galaxy.Length; i++)
            {
                ref var sys = ref galaxy[i];
                if (sys.ConstellationId != fraction.HomeSector || sys.Stations is { Length: > 0 })
                    continue;

                var station = StationSpawner.CreateForSystem(sys, DefaultDef, fraction);
                sys.Stations = new[] { station };
            }
        }

        private static void AppendStation(ref StarSys sys, Station station)
        {
            if (sys.Stations == null || sys.Stations.Length == 0)
            {
                sys.Stations = new[] { station };
                return;
            }

            var expanded = new Station[sys.Stations.Length + 1];
            System.Array.Copy(sys.Stations, expanded, sys.Stations.Length);
            expanded[^1] = station;
            sys.Stations = expanded;
        }
    }
}
