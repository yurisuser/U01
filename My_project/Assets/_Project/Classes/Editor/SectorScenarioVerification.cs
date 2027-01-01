using System;
using System.Collections.Generic;
using System.Linq;
using _Project.CONST;
using _Project.DataAccess;
using _Project.Items;
using _Project.Scripts.Const;
using _Project.Scripts.Core;
using _Project.Scripts.Galaxy.Data;
using _Project.Scripts.NPC.Fraction;
using _Project.Scripts.NPC.Fraction.Create;
using _Project.Scripts.Stations;
using _Project.Scripts.Thinker;
using UnityEngine;
using static _Project.Scripts.Const.VerificationConsts;
using static _Project.Scripts.Const.StationVerificationConsts;

namespace _Project.Scripts.Editor
{
    // Проверяем результат после всех стадий заселения, с учётом доступных в игре точек перехода.
    internal static class SectorScenarioVerification
    {
        public static void Verify(StarSys[] galaxy, int[][] routes)
        {
            Check(galaxy.Select(s => s.Uid.Id).Distinct().Count() == galaxy.Length &&
                galaxy.All(s => s.Uid.Id > 0 && s.Uid.Id == s.Star.Uid.Id), "Повтор или потеря UID звезды");
            var list = GameBootstrap.GameState.ConstellationList;
            for (int i = 0; i < galaxy.Length; i++)
            {
                var system = galaxy[i];
                if (system.ConstellationId > 0)
                    Check(list[system.ConstellationId].Contains(i), $"Устаревший индекс {i} в созвездии");
                Check(system.links.Distinct().Count() == system.links.Length &&
                    system.links.All(j => j != i && (uint)j < galaxy.Length && galaxy[j].links.Contains(i)),
                    $"Неверные переходы у {system.Name}");
            }

            var territory = Enumerable.Range(0, galaxy.Length).Where(i => galaxy[i].OwnerFrac?.Id == FreeholdsId).ToArray();
            Check(territory.Length == FreeholdsSystems, "Состав Фрихолда зависит от случайной карты");
            Check(territory.All(i => routes[i].Length <= GalaxyConstants.MaxConstellationLinks),
                "Лишние переходы во Фрихолде");
            VerifyTerritory(galaxy, routes, territory, AuxiliaryYardDistance + 1);
        }

        internal static void VerifyTerritory(StarSys[] galaxy, int[][] routes, int[] territory, int minimumYardDepth)
        {
            int capital = territory.Single(i => galaxy[i].isHome);
            SettlementVerification.VerifyPopulation(territory.Select(i => galaxy[i]));
            var border = territory.Where(i => routes[i].Any(j => !territory.Contains(j))).ToArray();
            Check(border.Length > 0, $"Нет выхода с территории {galaxy[capital].Name}");
            // Внутренние поставки не должны требовать вылета на чужую территорию.
            var local = routes.Select(row => row.Where(territory.Contains).ToArray()).ToArray();
            var distances = territory.ToDictionary(i => i, i => GalaxyEconomyVerification.Distances(local, new[] { i }));
            var depth = GalaxyEconomyVerification.Distances(local, border);
            Check(territory.All(i => distances[capital][i] < int.MaxValue &&
                routes[i].Length == galaxy[i].links.Length), $"Разрыв сети у {galaxy[capital].Name}");

            var sites = territory.SelectMany(i => galaxy[i].Stations.Select(station => (i, station))).ToArray();
            var factories = sites.Where(s => s.station.TypeKey == "station_factory").ToArray();
            Check(factories.Length == FreeholdsFactories, "Потерян завод Фрихолда");
            // Проверяем именно стартовые заводы этого сценария. Игрок может объединять стадии.
            foreach (var (_, factory) in factories)
            {
                var recipes = factory.Modules.Select(m => m.Data).OfType<IndustryModuleData>()
                    .Select(line => line.Recipe).ToArray();
                var products = recipes.SelectMany(r => r.Outputs).Select(output => output.Key).ToHashSet();
                foreach (var input in recipes.SelectMany(r => r.Inputs))
                    Check(!products.Contains(input.Key), $"Завод {factory.Uid.Id} потребляет собственный товар {input.Key}");
            }
            var yards = new List<int>();
            foreach (string key in new[] { "station_shipyard_small", "station_shipyard_large" })
            {
                var group = sites.Where(s => s.station.TypeKey == key).ToArray();
                Check(group.Length == FreeholdsYardsPerSize && group.Count(s => s.i == capital) == 1, $"Неверное число {key}");
                foreach (var (i, station) in group)
                {
                    yards.Add(i);
                    Check(station.Modules.Any(m => m.Type == EStationModuleType.Equipment) &&
                        factories.Any(f => distances[i][f.i] == 1), $"У верфи {galaxy[i].Name} нет дока или соседнего завода");
                    if (i != capital)
                        Check(distances[capital][i] == AuxiliaryYardDistance && depth[i] >= minimumYardDepth,
                            $"Нарушена глубина размещения верфи {galaxy[i].Name}");
                }
            }
            Check(yards.Where(i => i != capital).Distinct().Count() == yards.Count / 2, "Совмещены вспомогательные верфи");
            var docks = sites.Where(s => s.station.TypeKey == "station_equipment_dock").ToArray();
            Check(docks.Length == FreeholdsStandaloneDocks && docks.All(d => factories.Any(f => f.i == d.i) &&
                d.station.Modules.Any(m => m.Type == EStationModuleType.Equipment) && yards.All(y => distances[d.i][y] > 1)),
                "Неверное размещение отдельного дока");

            var lines = sites.SelectMany(site => site.station.Modules.Select(m => m.Data).OfType<IndustryModuleData>()
                .Select(line => (site.i, line))).ToArray();
            var mines = lines.Where(x => x.line.MiningCategory.HasValue).ToArray();
            var plants = lines.Where(x => !x.line.MiningCategory.HasValue).ToArray();
            Check(mines.Length == FreeholdsMineLines && plants.Length == FreeholdsFactoryLines &&
                mines.Select(x => x.line.RecipeId).Distinct().Count() == OrderRawTypes &&
                plants.Select(x => x.line.RecipeId).Distinct().Count() == OrderFactoryFamilies, "Нарушен состав производства");
            var sources = lines.GroupBy(x => x.line.RecipeId)
                .ToDictionary(g => g.Key, g => g.Select(x => x.i).Distinct().ToArray());
            Check(sources.Values.All(group => group.Length >= MinimumSourceCount), "Выпуск сосредоточен в одной системе");
            var consumers = lines.Select(x => x.i).Concat(yards).Concat(docks.Select(d => d.i)).Distinct();
            int farthest = consumers.Max(i => sources.Values.Max(group => group.Min(j => distances[i][j])));
            Check(farthest <= IndustryTradeConstants.MaxSupplyRadius, "До нужного поставщика требуется перевалка");
            string label = galaxy[capital].OwnerFrac.Id == FreeholdsId ? "SECTOR_FREEHOLDS" : "SECTOR_INDUSTRY";
            Debug.Log($"{label} systems={territory.Length} entries={border.Length} depths={string.Join(",", yards.Select(i => depth[i]))} " +
                $"factories={factories.Length} lines={plants.Length} mines={mines.Length} families={sources.Count} farthest={farthest}");
        }

        // Все шахты работают полный период. Сначала учитываем их измеренный расход и заказ на корабли,
        // затем проверяем, возможен ли выпуск всего резерва без дефицита на предыдущих ступенях.
        public static void VerifyProductionReserve(StarSys[] galaxy, Dictionary<ItemKey, long> raw,
            Dictionary<ItemKey, long> mineInputs, int ownerId = FreeholdsId)
        {
            var stations = galaxy.Where(s => s.OwnerFrac?.Id == ownerId).SelectMany(s => s.Stations).ToArray();
            var installed = stations.SelectMany(s => s.Modules)
                .Select(m => m.Data).OfType<IndustryModuleData>().Where(line => !line.MiningCategory.HasValue)
                .GroupBy(line => CATALOG.ProductionByRecipeId[line.RecipeId].BaseRecipeId)
                .ToDictionary(g => g.Key, g => g.Count());
            var demand = new Dictionary<ItemKey, long>();
            var order = ProductionCatalogVerification.CalculateOrder(0, mineInputs, demand);
            foreach (var (material, quantity) in order.raw)
                Check(raw.TryGetValue(material, out long mined) && mined >= quantity * (1m + MinimumProcessingReserve),
                    $"Недостаточный запас сырья {material}. Спрос {quantity}, добыча {mined}");

            // Задаём минимум по каждому изделию. Размеры одного семейства делят общие линии.
            var targets = new Dictionary<ItemKey, long>();
            foreach (var product in order.batches.Keys)
            {
                var item = product.Outputs.Single().Key;
                decimal reserve = product.Inputs.All(p => raw.ContainsKey(p.Key))
                    ? MinimumProcessingReserve : MinimumFactoryReserve;
                targets.Add(item, (long)Math.Ceiling(demand[item] * (1m + reserve)));
            }

            // Сохраняем более строгую проверку композитов при полной загрузке всех их линий.
            var key = StationVerification.Goods("structural_composites");
            var recipe = CATALOG.Recipes.Single(r => r.Outputs.Single().Key == key);
            int family = CATALOG.ProductionByRecipeId[recipe.Id].BaseRecipeId;
            long capacity = (long)installed[family] * (IndustrySampleTurns / recipe.CycleTurns) * recipe.Outputs[0].Quantity;
            long required = demand[key];
            long surplus = capacity - required;
            Check(capacity >= targets[key],
                $"Недостаточный запас композитов. Спрос {required}, мощность {capacity}");

            targets[key] = capacity;
            var full = ProductionCatalogVerification.CalculateOrder(0, mineInputs, minimumOutput: targets);
            foreach (var (material, quantity) in full.raw)
                Check(raw.TryGetValue(material, out long mined) && mined >= quantity,
                    $"Для выпуска резерва нужно {quantity} ед. {material}, добыча {mined}");
            ProductionCatalogVerification.VerifyFactoryCapacity(full.batches, FreeholdsFactoryLines, installed);
            VerifyInputOrders(stations, demand);
            Debug.Log($"SECTOR_RESERVE raw={order.raw.Count} products={targets.Count} dock={demand.Count - targets.Count} " +
                $"families={installed.Count} turns={IndustrySampleTurns} factoryTurns={full.factory}");
            mineInputs.TryGetValue(key, out long mineDemand);
            Debug.Log($"SECTOR_COMPOSITES mines={mineDemand} total={required} capacity={capacity} surplus={surplus} " +
                $"turns={IndustrySampleTurns} raw={full.raw.Count} families={installed.Count}");
        }

        // Расход за период и наличие стартовых заявок проверяем раздельно. Несколько линий делят один склад.
        private static void VerifyInputOrders(Station[] stations, IReadOnlyDictionary<ItemKey, long> demand)
        {
            foreach (var (name, expected, sites, buyers) in FreeholdsFactoryInputs)
            {
                var item = StationVerification.Goods(name);
                Check(demand.TryGetValue(item, out long units) && units == expected,
                    $"Расход {name} за {IndustrySampleTurns} ходов составил {units}, ожидалось {expected}");
                var consumers = stations.Where(s => s.Modules.Any(m => m.Data is IndustryModuleData line &&
                    line.Recipe != null && line.Recipe.Inputs.Any(input => input.Key == item))).ToArray();
                int orders = consumers.Count(s => StationTradePlanner.MarketFor(s)?.OrdersBuy.ContainsKey(item) == true);
                Check(consumers.Length == sites && orders == buyers,
                    $"На старте {name} требуется {consumers.Length} станциям из {sites}, заявок {orders}, ожидалось {buyers}");
                Debug.Log($"SECTOR_INPUT item={name} demand={units} buyers={orders} turns={IndustrySampleTurns}");
            }
        }

        // Заменяем один и тот же сектор на маленькой и большой исходной карте.
        public static void VerifyReplacement()
        {
            Check(FractionService.TryGetById(FreeholdsId, out var owner), "Нет фракции Freeholds");
            foreach (int previous in new[] { 0, 1, FreeholdsSystems + 1 })
            {
                // Соседние системы стоят по разные стороны удаляемого диапазона индексов.
                var original = new StarSys[previous + 2];
                int last = original.Length - 1;
                for (int i = 0; i < original.Length; i++)
                {
                    original[i].Uid = UIDService.Create(EEntityType.Star);
                    original[i].ConstellationId = i == 0 ? 1 : i == last ? 2 : owner.HomeSector;
                    original[i].links = previous == 0 ? new[] { last - i } :
                        i == 0 ? new[] { 1, last } : i == last ? new[] { last - 1, 0 } : new[] { i - 1, i + 1 };
                }
                var (result, authored) = SectorReplacement.Apply(original);
                var systems = Enumerable.Range(0, result.Length).Where(i => result[i].ConstellationId == owner.HomeSector).ToHashSet();
                Check(result.Length == FreeholdsSystems + 2 && authored.Contains(owner.HomeSector) && systems.Count == FreeholdsSystems &&
                    systems.All(i => result[i].OwnerFrac?.Id == owner.Id && result[i].Stations.Length > 0) &&
                    result.Select(s => s.Uid.Id).Distinct().Count() == result.Length, "Ошибка изменения размера карты");
                Check(result[0].Uid.Id == original[0].Uid.Id && result[1].Uid.Id == original[last].Uid.Id &&
                    result[0].links.Contains(1) && result[1].links.Contains(0) && original[0].links.Contains(last),
                    "Изменились соседи или исходная карта");
                int bridges = result.Take(2).Sum(s => s.links.Count(systems.Contains));
                Check(bridges == (previous == 0 ? 1 : 2), "Неверное число внешних связей");
                foreach (int i in new[] { 0, 1 })
                    Check(result[i].links.All(j => result[j].links.Contains(i)) &&
                        (previous == 0 || result[i].links.Count(systems.Contains) == 1), "Потеряна внешняя связь");
                Check(original.Skip(1).Take(Math.Min(previous, FreeholdsSystems)).All(old =>
                    systems.Any(i => result[i].Uid.Id == old.Uid.Id)), "Не использован свободный UID");
            }
            Debug.Log("SECTOR_REPLACEMENT_PASS");
        }

        private static void Check(bool success, string message)
        {
            if (!success) throw new InvalidOperationException(message);
        }
    }
}
