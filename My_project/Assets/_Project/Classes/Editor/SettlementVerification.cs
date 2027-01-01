using System;
using System.Collections.Generic;
using System.Linq;
using _Project.CONST;
using _Project.DataAccess;
using _Project.Items;
using _Project.Scripts.Const;
using _Project.Scripts.Core;
using _Project.Scripts.Galaxy.Data;
using _Project.Scripts.Galaxy.Generation;
using _Project.Scripts.NPC.Fraction;
using _Project.Scripts.NPC.Fraction.Create;
using _Project.Scripts.Stations;
using _Project.Scripts.Thinker;
using UnityEngine;
using static _Project.Scripts.Const.VerificationConsts;
using static _Project.Scripts.Editor.StationVerification;

namespace _Project.Scripts.Editor
{
    // Одна воспроизводимая карта. Сравниваем всю исходную сеть, в том числе нейтральные системы.
    public static class SettlementVerification
    {
        public static void Run()
        {
            CatalogPreloader.PreloadAll(forceReload: true);
            StarNameCatalog.Initialize();
            GalaxyNameVerification.VerifyCatalogs();
            GalaxyNameVerification.VerifyLimits();
            VerifyCompetition();
            VerifyAttemptLimit();
            VerifyPopulationLimits();
            VerifyRejectedSettlement();
            UnityEngine.Random.InitState(SettlementSeed);
            var timer = System.Diagnostics.Stopwatch.StartNew();
            var map = GalaxyCreator.CreateMap();
            long generated = timer.ElapsedMilliseconds;
            Check(map.All(s => s.PlanetSysArr.All(p => p.Planet.Population == 0 &&
                p.Moons.All(m => m.Population == 0))), "На первичной карте уже есть жители");
            var before = map.Select(s => (s.Uid, s.ConstellationId, s.GalaxyPosition, links: s.links.ToArray())).ToArray();
            timer.Restart();
            int attempts = 0;
            var galaxy = GalaxyCreator.Create(() => ++attempts == 1 ? Array.Empty<StarSys>() : map);
            long populated = timer.ElapsedMilliseconds;
            Check(attempts == 2, "После неподходящей карты ожидалась ровно одна повторная попытка");
            Check(ReferenceEquals(map, galaxy) && galaxy.Length == GalaxyConstants.StarCount, "Подменён массив систем");
            GalaxyNameVerification.VerifyMap(galaxy);

            var all = FractionService.GetAll();
            var states = all.Where(o => o.FractionType == EFractionTypes.Regular).ToArray();
            Check(states.Length == SettlementOwners, "Неполный список государств");
            var reserved = all.Select(o => o.HomeSector).ToHashSet();
            var used = new HashSet<int>();
            var routes = new int[galaxy.Length][];
            int neutral = 0, controlled = 0, stations = 0;
            for (int i = 0; i < galaxy.Length; i++)
            {
                ref var system = ref galaxy[i];
                var old = before[i];
                Check(system.Uid.Equals(old.Uid) && system.Star.Uid.Equals(old.Uid) &&
                    system.ConstellationId == old.ConstellationId && system.GalaxyPosition.Equals(old.GalaxyPosition) &&
                    system.links.SequenceEqual(old.links), $"Изменилась география системы {i}");
                routes[i] = GalaxyEconomyVerification.Neighbours(galaxy, i).ToArray();
                Check(routes[i].Length == system.links.Length, $"Недоступный переход из системы {i}");
                Check(routes[i].All(j => galaxy[j].links.Contains(i)), $"Односторонняя связь у системы {i}");
                if (system.OwnerFrac == null && reserved.Contains(system.ConstellationId) && system.ConstellationId > 0)
                {
                    neutral++;
                    Check(!system.isHome && !(system.Stations?.Length > 0), $"Занята нейтральная система {i}");
                }
            }

            foreach (var owner in states)
            {
                var indices = Enumerable.Range(0, galaxy.Length).Where(i => galaxy[i].OwnerFrac?.Id == owner.Id).ToArray();
                var territory = indices.Select(i => galaxy[i]).ToArray();
                controlled += indices.Length;
                stations += territory.Sum(s => s.Stations.Length);
                Check(indices.Length >= SettlementRules.MinimumSystems && indices.Length <= SettlementRules.MaximumSystems,
                    $"Размер территории {owner.Name}: {indices.Length}");
                var cap = indices.Single(i => galaxy[i].isHome);
                Check(galaxy[cap].ConstellationId == owner.HomeSector, $"Столица {owner.Name} вне родного сектора");
                var outside = territory.Where(s => s.ConstellationId != owner.HomeSector).ToArray();
                var extra = outside.Select(s => s.ConstellationId).Distinct().ToArray();
                Check(extra.Length <= 1 && extra.All(s => !reserved.Contains(s) && used.Add(s)),
                    $"Конфликт владений {owner.Name}");
                int native = galaxy.Count(s => s.ConstellationId == owner.HomeSector);
                Check(native < SettlementRules.MinimumSystems
                    ? indices.Length - outside.Length == native
                    : outside.Length <= SettlementRules.ExtensionLimit, $"Нарушена граница {owner.Name}");
                var local = routes.Select(row => row.Where(indices.Contains).ToArray()).ToArray();
                var border = indices.Where(i => routes[i].Length != local[i].Length).ToArray();
                var depth = GalaxyEconomyVerification.Distances(local, border);
                Check(depth[cap] >= SettlementRules.MinimumDepth, $"Незащищённая столица {owner.Name}");
                VerifyContents(owner, territory);
                SectorScenarioVerification.VerifyTerritory(galaxy, routes, indices, SettlementRules.MinimumDepth);
                var yards = indices.Where(i => i != cap && galaxy[i].Stations.Any(s =>
                    s.TypeKey == "station_shipyard_small" || s.TypeKey == "station_shipyard_large"));
                Debug.Log($"SETTLEMENT_OWNER id={owner.Id} home={owner.HomeSector} capital={galaxy[cap].Name} " +
                    $"systems={indices.Length} neighbour={extra.FirstOrDefault()} outside={outside.Length} " +
                    $"depth={depth[cap]} yards={string.Join(",", yards.Select(i => depth[i]))} " +
                    $"planets={territory.Sum(s => s.PlanetSysArr.Length)} moons={territory.Sum(s => s.PlanetSysArr.Sum(p => p.Moons.Length))} " +
                    $"stations={territory.Sum(s => s.Stations.Length)} indices={string.Join(",", indices)}");
            }
            Debug.Log($"SETTLEMENT_VERIFICATION_PASS seed={SettlementSeed} systems={map.Length} owners={states.Length} " +
                $"controlled={controlled} stations={stations} neutralInHomes={neutral} " +
                $"aboveLinkLimit={routes.Count(r => r.Length > GalaxyConstants.MaxConstellationLinks)} " +
                $"mapMs={generated} populateMs={populated}");
        }

        // Отличаем запуск игры от контрольной сети Фрихолда даже при том же списке фракций.
        internal static void VerifyStart(StarSys[] map)
        {
            GalaxyNameVerification.VerifyMap(map);
            Check(map.Length == GalaxyConstants.StarCount, "Изменился размер исходной карты");
            var states = map.Where(s => s.OwnerFrac?.FractionType == EFractionTypes.Regular)
                .GroupBy(s => s.OwnerFrac.Id).ToArray();
            Check(states.Length == SettlementOwners, "Заселены не все государства");
            foreach (var state in states)
            {
                VerifyPopulation(state);
                Check(state.Count() >= SettlementRules.MinimumSystems && state.Count() <= SettlementRules.MaximumSystems &&
                    state.Count(s => s.isHome && s.ConstellationId == s.OwnerFrac.HomeSector) == 1 &&
                    state.All(s => s.Stations.Any(station => station.Owner.Id == state.Key &&
                        station.Modules.Any(m => m.Type == EStationModuleType.Administration))),
                    $"Неверные стартовые владения государства {state.Key}");
            }
            Debug.Log($"SETTLEMENT_START owners={states.Length} controlled={states.Sum(s => s.Count())} " +
                $"position={map[1].GalaxyPosition} links={string.Join(",", map[1].links)}");
        }

        // Проверяем крайние бюджеты и все размеры государства, независимо от выпавшей карты.
        private static void VerifyPopulationLimits()
        {
            foreach (int millions in new[] { SettlementRules.MinimumPopulationMillions, SettlementRules.MaximumPopulationMillions })
            for (int worlds = SettlementRules.MinimumWorlds; worlds <= SettlementRules.MaximumWorlds; worlds++)
            {
                long total = millions * SettlementRules.Million;
                long budget = total - total * SettlementRules.CapitalPercent / 100;
                var colonies = SettlementPopulation.Divide(budget, worlds - 1);
                Check(colonies.Length == worlds - 1 && colonies.Sum() == budget &&
                    colonies.Min() >= SettlementRules.MinimumColonyPopulation &&
                    colonies.Distinct().Count() == colonies.Length &&
                    colonies.Max() * SettlementRules.MinimumColonyWeight <= colonies.Min() * SettlementRules.MaximumColonyWeight,
                    $"Неверное распределение населения для {millions} млн жителей на {worlds} мирах");
            }
        }

        // Неполный сценарий и повторное заселение должны завершиться до создания станции.
        private static void VerifyRejectedSettlement()
        {
            var map = Enumerable.Range(0, SettlementRules.MaximumWorlds).Select(i => new StarSys
            {
                isHome = i == 0, Stations = Array.Empty<Station>(),
                PlanetSysArr = new[] { new PlanetSys
                {
                    Planet = new Planet { isHome = i == 0, Type = EPlanetType.Stone }, Moons = Array.Empty<Moon>()
                } }
            }).ToArray();
            var bodies = map[0].PlanetSysArr;
            foreach (long previous in new[] { 0L, SettlementRules.MinimumColonyPopulation })
            {
                bodies[0].Planet.Population = previous;
                try
                {
                    int count = previous == 0 ? 1 : map.Length;
                    SettlementPopulation.Place(map, Enumerable.Range(0, count), 0);
                    throw new InvalidOperationException("Принят неполный или уже заселённый сценарий");
                }
                catch (System.IO.InvalidDataException)
                {
                    Check(bodies[0].Planet.Population == previous && map.All(s => s.Stations.Length == 0),
                        "При отказе изменилось население или появилась станция");
                }
            }
        }

        // Считаем население по телам и независимо сверяем адреса торговых станций.
        internal static void VerifyPopulation(IEnumerable<StarSys> territory)
        {
            long capital = 0;
            var colonies = new List<long>();
            int ports = 0;
            foreach (var system in territory)
            {
                int inhabited = 0;
                for (int p = 0; p < system.PlanetSysArr.Length; p++)
                {
                    var body = system.PlanetSysArr[p];
                    Verify(p, null, body.Planet.isHome, body.Planet.Population);
                    for (int m = 0; m < body.Moons.Length; m++)
                        Verify(p, m, body.Moons[m].isHome, body.Moons[m].Population);
                }
                Check(inhabited <= 1, $"Повторное заселение системы {system.Name}");
                ports += system.Stations.Count(s => s.TypeKey == StationConsts.TradeStationKey);

                void Verify(int p, int? m, bool home, long residents)
                {
                    if (residents == 0 && !home) return;
                    inhabited++;
                    Check(residents >= SettlementRules.MinimumColonyPopulation && home == system.isHome,
                        $"Неверное население в {system.Name}");
                    if (home) capital = residents;
                    else colonies.Add(residents);
                    var bound = system.Stations.Where(s => s.PlanetIndex == p && s.MoonIndex == m).ToArray();
                    Check(bound.Length == 1 && bound[0].TypeKey == StationConsts.TradeStationKey &&
                        bound[0].Owner.Id == system.OwnerFrac.Id && StationTradePlanner.MarketFor(bound[0]) != null &&
                        bound[0].Modules.Any(x => x.Type == EStationModuleType.Dock) &&
                        bound[0].Modules.Any(x => x.Type == EStationModuleType.Storage) &&
                        bound[0].Modules.All(x => x.Type != EStationModuleType.Industry),
                        $"Нарушена привязка торговой станции в {system.Name}, планета {p}, луна {m}");
                }
            }

            long total = capital + colonies.Sum();
            Check(ports == colonies.Count + 1 && ports >= SettlementRules.MinimumWorlds &&
                ports <= SettlementRules.MaximumWorlds && colonies.Distinct().Count() == colonies.Count &&
                total >= SettlementRules.MinimumPopulationMillions * SettlementRules.Million &&
                total <= SettlementRules.MaximumPopulationMillions * SettlementRules.Million &&
                capital * 100 == total * SettlementRules.CapitalPercent, "Неверное население государства");
            Debug.Log($"SETTLEMENT_POPULATION id={territory.First().OwnerFrac.Id} worlds={ports} residents={total} " +
                $"capital={capital} colonies={string.Join(",", colonies)}");
        }

        private static void VerifyAttemptLimit()
        {
            int attempts = 0;
            try
            {
                GalaxyCreator.Create(() =>
                {
                    attempts++;
                    return Array.Empty<StarSys>();
                });
            }
            catch (InvalidOperationException failure) when (failure.Message.Contains("Не удалось заселить"))
            {
                Check(attempts == SettlementRules.MapAttempts, "Неверный предел попыток заселения");
                return;
            }
            throw new InvalidOperationException("Принята карта без родных секторов");
        }

        // Измеряем выпуск из реально созданных месторождений, не меняя запасы галактики.
        private static void VerifyContents(Fraction owner, StarSys[] systems)
        {
            var catalog = CATALOG.FractionsById[owner.Id];
            var raw = new Dictionary<ItemKey, long>();
            var inputs = new Dictionary<ItemKey, long>();
            Check(systems.Single(s => s.isHome).Name == catalog.StarNames.Last(), $"Имя столицы {owner.Name}");
            foreach (var system in systems)
            {
                Check(catalog.StarNames.Contains(system.Name) && system.Star.Name == system.Name,
                    $"Чужое имя звезды {system.Name}");
                foreach (var body in system.PlanetSysArr)
                    Check(catalog.PlanetNames.Contains(body.Planet.Name) &&
                        body.Moons.All(m => catalog.MoonNames.Contains(m.Name)), $"Нарушен состав тел в {system.Name}");
                Check(system.Stations.Length > 0 && system.Stations.All(s => s.Owner.Id == owner.Id &&
                    s.PowerCapacity >= s.PowerDemand && s.Modules.Length <= s.SlotCount) &&
                    system.Stations.SelectMany(s => s.Modules).Count(m => m.Type == EStationModuleType.Administration) == 1,
                    $"Нет контроля или неверное оснащение в {system.Name}");
                StationTradePlanner.Refresh(system);
                foreach (var station in system.Stations)
                foreach (var module in station.Modules)
                {
                    if (module.Data is not IndustryModuleData line || !line.MiningCategory.HasValue) continue;
                    var state = (IndustryModuleState)module.State;
                    int units = GalaxyEconomyVerification.MeasureMine(system, station.PlanetIndex, station.MoonIndex,
                        line.Recipe, state.DepositId, out _, inputs);
                    var key = line.Recipe.Outputs.Single().Key;
                    raw.TryGetValue(key, out long previous);
                    raw[key] = previous + units;
                }
            }
            SectorScenarioVerification.VerifyProductionReserve(systems, raw, inputs, owner.Id);
        }

        private static void VerifyCompetition()
        {
            // Первая фракция обязана уступить сектор второй. Третья тоже остаётся дома.
            int[] choice = SettlementPlanner.AssignNeighbours(new[] { new[] { 1, 0 }, new[] { 1 }, new[] { 0 } });
            Check(choice != null && choice.SequenceEqual(new[] { 1, 0, 0 }), "Не уступили единственный доступный сектор");
            Check(SettlementPlanner.AssignNeighbours(new[] { new[] { 1 }, new[] { 1 } }) == null,
                "Один сосед отдан двум государствам");

            // Один поставщик на двоих. Сначала товара не хватает, затем первый покупатель может уступить партию второму.
            int far = IndustryTradeConstants.MaxSupplyRadius + 1;
            var d = new int[,] { { 0, 0, 1, 2 }, { 0, 0, 2, far }, { 1, 2, 0, 0 }, { 2, far, 0, 0 } };
            int[] sites = { 0, 1, 2, 3 };
            var supply = new SettlementSupply(new[] { new long[] { 10, 0, -10, -10 } }, sites.Length);
            Check(!supply.TryCost(d, sites, out _), "Один выпуск дважды направлен покупателям");
            supply = new SettlementSupply(new[] { new long[] { 10, 10, -10, -10 } }, sites.Length);
            Check(supply.TryCost(d, sites, out var cost) && cost == 40, "Не найдена замена общего поставщика");
        }
    }
}
