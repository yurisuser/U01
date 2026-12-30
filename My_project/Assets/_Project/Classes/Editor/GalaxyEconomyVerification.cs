using System;
using System.Collections.Generic;
using System.Linq;
using _Project.CONST;
using _Project.DataAccess;
using _Project.Industry.Recipes;
using _Project.Items;
using _Project.Scripts.Const;
using _Project.Scripts.Galaxy.Data;
using _Project.Scripts.Galaxy.Generation;
using _Project.Scripts.NPC.Fraction;
using _Project.Scripts.Simulation.Jump;
using _Project.Scripts.Stations;
using _Project.Scripts.Thinker;
using UnityEngine;

namespace _Project.Scripts.Editor
{
    // Замер стартового хозяйства в редакторе. Изменяем только созданные для проверки миры.
    public static class GalaxyEconomyVerification
    {
        public static void Run()
        {
            CatalogPreloader.PreloadAll(forceReload: true);
            StarNameCatalog.Initialize();
            for (int sample = 1; sample <= VerificationConsts.EconomySamples; sample++)
            {
                var galaxy = GalaxyCreator.Create();
                if (galaxy.Length == 0) throw new InvalidOperationException("Пустая галактика");
                var stations = galaxy.SelectMany(s => s.Stations ?? Array.Empty<Station>()).ToArray();
                if (stations.Length == 0) throw new InvalidOperationException("В галактике нет станций");
                var resources = CATALOG.Items.Where(i => i.IsMineable).OrderBy(i => i.Id).Select(i => i.Id).ToArray();
                var starting = stations.ToDictionary(s => s.Uid.Id, s => s.Cargo.Stock.ToDictionary(p => p.Key, p => p.Value));
                // Изолируем выпуск от перемещения грузов. Стартовый запас в выпуск не входит.
                foreach (var system in galaxy)
                {
                    if (system.Stations == null) continue;
                    for (int turn = 1; turn <= VerificationConsts.EconomyProductionTurns; turn++)
                        StationTickService.TickTurn(system, turn);
                    StationTradePlanner.Refresh(system);
                }

                Debug.Log($"ECON_MAP sample={sample} systems={galaxy.Length} stations={stations.Length} " +
                    $"turns={VerificationConsts.EconomyProductionTurns} resources={string.Join(",", resources)}");
                ReportRoutes(galaxy, sample);
                ReportMiningCapacity(galaxy, sample);
                ReportSources(galaxy, sample);
                foreach (var faction in FractionService.GetAll())
                {
                    var territory = galaxy.Where(s => s.OwnerFrac?.Id == faction.Id).ToArray();
                    var ports = stations.Where(s => s.Owner?.Id == faction.Id).ToArray();
                    var markets = ports.Select(s => StationTradePlanner.MarketFor(s))
                        .Where(m => m != null).ToArray();
                    var lines = ports.SelectMany(s => s.Modules).Select(m => m.Data)
                        .OfType<IndustryModuleData>().Where(m => m.Recipe != null).ToArray();
                    var deposits = territory.SelectMany(Deposits).ToLookup(d => d.ResourceId);
                    string Vector(Func<int, int> value) => string.Join(",", resources.Select(value));
                    int NetOutput(int id)
                    {
                        var key = new ItemKey(EItemType.Item, id);
                        return ports.Sum(s => s.Cargo.GetAmount(key) -
                            (starting[s.Uid.Id].TryGetValue(key, out int n) ? n : 0));
                    }

                    Debug.Log($"ECON_OWNER sample={sample} id={faction.Id} type={faction.FractionType} " +
                        $"systems={territory.Length} stations={ports.Length} " +
                        $"mines={lines.Count(l => l.MiningCategory.HasValue)} factories={lines.Count(l => !l.MiningCategory.HasValue)} " +
                        $"bids={markets.Sum(m => m.OrdersBuy.Count)} offers={markets.Sum(m => m.OrdersSell.Count)} " +
                        $"deposits={Vector(id => deposits[id].Count())} net={Vector(NetOutput)}");
                }
            }
            Debug.Log("ECONOMY_VERIFICATION_PASS");
        }

        // Для каждой действующей шахты берём её месторождение, но пустой отдельный склад.
        // Так замер не зависит от стартового запаса и не меняет данные основного прогона.
        private static void ReportMiningCapacity(StarSys[] galaxy, int sample)
        {
            var output = new Dictionary<(int owner, int item), List<int>>();
            int turns = StationVerificationConsts.IndustrySampleTurns;
            foreach (var system in galaxy)
            foreach (var station in system.Stations ?? Array.Empty<Station>())
            {
                if (station.Owner?.FractionType != EFractionTypes.Regular) continue;
                foreach (var module in station.Modules)
                {
                    if (module.Data is not IndustryModuleData line || !line.MiningCategory.HasValue ||
                        line.Recipe == null) continue;
                    var state = (IndustryModuleState)module.State;
                    var key = (station.Owner.Id, line.Recipe.Outputs.Single().Id);
                    if (!output.TryGetValue(key, out var units)) output.Add(key, units = new List<int>());
                    units.Add(MeasureMine(system, station.PlanetIndex, station.MoonIndex, line.Recipe, state.DepositId));
                }
            }
            foreach (var pair in output)
                Debug.Log($"ECON_MINE sample={sample} id={pair.Key.owner} item={pair.Key.item} " +
                    $"turns={turns} units={string.Join(",", pair.Value)}");
        }

        // Измеряем действующие и возможные назначения одной и той же линией с пустым складом.
        private static int MeasureMine(in StarSys system, int? planet, int? moon, Recipe recipe, int deposit)
        {
            int turns = StationVerificationConsts.IndustrySampleTurns;
            var product = recipe.Outputs.Single();
            var category = StationStorage.Category(product.Key);
            var mine = StationVerification.Port(1, false, StationFactory.Mine(category),
                StationFactory.Store(category, StationVerificationConsts.MainStorage));
            mine.PlanetIndex = planet;
            mine.MoonIndex = moon;
            var test = new StarSys { PlanetSysArr = system.PlanetSysArr, Stations = new[] { mine } };
            if ((long)(turns / recipe.CycleTurns) * product.Quantity > mine.Storage.CapacityFor(category) ||
                !StationIndustry.TryAssignMine(test, 0, StationVerification.LineSlot(mine), recipe, deposit))
                throw new InvalidOperationException($"Не удалось проверить добычу {recipe.Key}");
            for (int turn = 1; turn <= turns; turn++) StationTickService.TickTurn(test, turn);
            return mine.Cargo.GetAmount(product.Key);
        }

        // Потенциал территории до выбора первых ресурсов генератором. Для одной орбиты допускается
        // одна станция с несколькими модулями. Координаты нужны для проверки совмещения линий.
        private static void ReportSources(StarSys[] galaxy, int sample)
        {
            var recipes = CATALOG.Recipes.Where(r => r.Type == ERecipeType.Extraction &&
                    CATALOG.ProductionByRecipeId[r.Id].Site == EProductionSite.OrbitalMine)
                .ToDictionary(r => r.Outputs.Single().Id);
            for (int index = 0; index < galaxy.Length; index++)
            {
                var system = galaxy[index];
                if (system.OwnerFrac?.FractionType != EFractionTypes.Regular) continue;
                var sites = new List<string>();
                void Measure(int planet, int? moon, ResourceDeposit[] deposits)
                {
                    if (deposits == null) return;
                    foreach (var deposit in deposits)
                    {
                        if (!recipes.TryGetValue(deposit.ResourceId, out var recipe)) continue;
                        int units = MeasureMine(system, planet, moon, recipe, deposit.DepositId);
                        sites.Add($"{planet}:{moon ?? -1}:{deposit.DepositId}:{deposit.ResourceId}:{units}");
                    }
                }

                for (int i = 0; i < (system.PlanetSysArr?.Length ?? 0); i++)
                {
                    var body = system.PlanetSysArr[i];
                    if (!body.Planet.isHome) Measure(i, null, body.Planet.ResourceDeposits);
                    for (int j = 0; j < (body.Moons?.Length ?? 0); j++)
                        if (!body.Moons[j].isHome) Measure(i, j, body.Moons[j].ResourceDeposits);
                }
                Debug.Log($"ECON_SITE sample={sample} id={system.OwnerFrac.Id} system={index} " +
                    $"markets={string.Join(",", NearbyMarkets(galaxy, index))} sites={string.Join(",", sites)}");
            }
        }

        // Рынок должен быть достижим от самой шахты, в том числе через нейтральные системы.
        private static IEnumerable<int> NearbyMarkets(StarSys[] galaxy, int start)
        {
            var visited = new HashSet<int> { start };
            var pending = new Queue<(int index, int jumps)>();
            pending.Enqueue((start, 0));
            var owners = new HashSet<int>();
            while (pending.Count != 0)
            {
                var (index, jumps) = pending.Dequeue();
                foreach (var port in galaxy[index].Stations ?? Array.Empty<Station>())
                    if (port.Owner?.FractionType == EFractionTypes.Regular &&
                        StationTradePlanner.MarketFor(port) != null && owners.Add(port.Owner.Id))
                        yield return port.Owner.Id;
                if (jumps >= IndustryTradeConstants.MaxTradeRadius) continue;
                foreach (int next in Neighbours(galaxy, index))
                    if (visited.Add(next)) pending.Enqueue((next, jumps + 1));
            }
        }

        // Для входа и выхода нужны обе точки перехода, как при расчёте рейса.
        private static IEnumerable<int> Neighbours(StarSys[] galaxy, int current)
        {
            foreach (int next in galaxy[current].links ?? Array.Empty<int>())
                if ((uint)next < galaxy.Length && JumpPoint.TryCreate(galaxy, current, next, out _) &&
                    JumpPoint.TryCreate(galaxy, next, current, out _))
                    yield return next;
        }

        // Нижняя граница дальности между рынками двух государств. Видимость цен и спрос не предполагаются.
        private static void ReportRoutes(StarSys[] galaxy, int sample)
        {
            var ports = new Dictionary<int, HashSet<int>>();
            for (int i = 0; i < galaxy.Length; i++)
                foreach (var station in galaxy[i].Stations ?? Array.Empty<Station>())
                {
                    if (station.Owner?.FractionType != EFractionTypes.Regular ||
                        StationTradePlanner.MarketFor(station) == null) continue;
                    int id = station.Owner.Id;
                    if (!ports.TryGetValue(id, out var locations)) ports[id] = locations = new();
                    locations.Add(i);
                }

            foreach (var origin in ports)
            {
                var distance = Enumerable.Repeat(int.MaxValue, galaxy.Length).ToArray();
                var queue = new Queue<int>(origin.Value);
                foreach (int i in origin.Value) distance[i] = 0;
                while (queue.Count > 0)
                {
                    int current = queue.Dequeue();
                    foreach (int next in Neighbours(galaxy, current))
                    {
                        if (distance[next] != int.MaxValue) continue;
                        distance[next] = distance[current] + 1;
                        queue.Enqueue(next);
                    }
                }
                foreach (var destination in ports)
                {
                    if (destination.Key <= origin.Key) continue;
                    int jumps = destination.Value.Min(i => distance[i]);
                    Debug.Log($"ECON_ROUTE sample={sample} from={origin.Key} to={destination.Key} " +
                        $"jumps={(jumps == int.MaxValue ? -1 : jumps)} radius={IndustryTradeConstants.MaxTradeRadius}");
                }
            }
        }

        // В недрах учитываем все залежи, включая те, для которых пока нет рецепта добычи.
        private static IEnumerable<ResourceDeposit> Deposits(StarSys system)
        {
            if (system.PlanetSysArr == null) yield break;
            foreach (var body in system.PlanetSysArr)
            {
                foreach (var d in body.Planet.ResourceDeposits ?? Array.Empty<ResourceDeposit>()) yield return d;
                if (body.Moons == null) continue;
                foreach (var moon in body.Moons)
                    foreach (var d in moon.ResourceDeposits ?? Array.Empty<ResourceDeposit>()) yield return d;
            }
        }
    }
}
