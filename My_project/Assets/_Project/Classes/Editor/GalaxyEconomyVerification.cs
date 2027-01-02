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
            GalaxyNameVerification.VerifyCatalogs();
            StationVerification.VerifyIndustry();
            for (int sample = 1; sample <= VerificationConsts.EconomySamples; sample++)
            {
                var galaxy = GalaxyCreator.CreateWithSectorReplacement();
                GalaxyNameVerification.VerifyMap(galaxy);
                if (galaxy.Length == 0) throw new InvalidOperationException("Пустая галактика");
                ReportDeposits(galaxy, sample);
                var stations = galaxy.SelectMany(s => s.Stations ?? Array.Empty<Station>()).ToArray();
                if (stations.Length == 0) throw new InvalidOperationException("В галактике нет станций");
                var resources = CATALOG.Items.Where(i => i.IsMineable).OrderBy(i => i.Id).Select(i => i.Id).ToArray();
                var starting = stations.ToDictionary(s => s.Uid.Id, s => s.Cargo.Stock.ToDictionary(p => p.Key, p => p.Value));
                // Изолируем выпуск от перемещения грузов. Стартовый запас в выпуск не входит.
                foreach (var system in galaxy)
                {
                    if (system.Stations == null) continue;
                    VerifyInputCapacities(system);
                    AdvanceGeneratedStores(system, 0, VerificationConsts.EconomyProductionTurns);
                    StationTradePlanner.Refresh(system);
                }

                Debug.Log($"ECON_MAP sample={sample} systems={galaxy.Length} stations={stations.Length} " +
                    $"turns={VerificationConsts.EconomyProductionTurns} resources={string.Join(",", resources)}");
                var routes = Enumerable.Range(0, galaxy.Length).Select(i => Neighbours(galaxy, i).ToArray()).ToArray();
                SectorScenarioVerification.Verify(galaxy, routes);
                if (sample == 1) SectorScenarioVerification.VerifyReplacement();
                ReportRoutes(galaxy, routes, sample);
                ReportMiningCapacity(galaxy, sample);
                ReportSources(galaxy, routes, sample);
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
                int mines = galaxy.Where(s => s.Stations != null).Sum(s => AdvanceGeneratedStores(s,
                    VerificationConsts.EconomyProductionTurns, IndustryTradeConstants.InitialMineInputTurns));
                if (mines == 0) throw new InvalidOperationException("На карте нет действующих шахт");
                Debug.Log($"ECON_STORES sample={sample} lines={mines} turns={IndustryTradeConstants.InitialMineInputTurns}");
            }
            Debug.Log("ECONOMY_VERIFICATION_PASS");
        }

        // По всей карте проверяем и независимость трёх параметров, и наличие крайних сочетаний.
        private static void ReportDeposits(StarSys[] galaxy, int sample)
        {
            var rows = galaxy.SelectMany(Deposits).ToArray();
            if (rows.Length == 0 || rows.Any(d => !(d.ResourcePurity > 0 && d.ResourcePurity <= 1 &&
                    d.Availability >= 0 && d.Availability <= 1 && d.Abundance >= 0 && d.Abundance <= 1)))
                throw new InvalidOperationException("Некорректные свойства месторождений");

            // Корреляция выявит случайное возвращение общего множителя или общего случайного числа.
            double Correlation(Func<ResourceDeposit, double> x, Func<ResourceDeposit, double> y)
            {
                double meanX = rows.Average(x), meanY = rows.Average(y);
                double xx = 0, yy = 0, xy = 0;
                foreach (var row in rows)
                {
                    double a = x(row) - meanX, b = y(row) - meanY;
                    xx += a * a;
                    yy += b * b;
                    xy += a * b;
                }
                double result = xy / Math.Sqrt(xx * yy);
                if (rows.Length >= VerificationConsts.DepositCorrelationSample &&
                    !(Math.Abs(result) <= VerificationConsts.MaxDepositCorrelation))
                    throw new InvalidOperationException($"Параметры месторождений связаны, корреляция {result}");
                return result;
            }

            var pa = Correlation(d => d.ResourcePurity, d => d.Availability);
            var pb = Correlation(d => d.ResourcePurity, d => d.Abundance);
            var ab = Correlation(d => d.Availability, d => d.Abundance);
            int poor = rows.Count(d => d.ResourcePurity <= VerificationConsts.PoorPurity && d.Availability >= VerificationConsts.EasyAccess);
            int rich = rows.Count(d => d.ResourcePurity >= VerificationConsts.RichPurity && d.Availability <= VerificationConsts.HardAccess);
            int rare = rows.Count(d => d.ResourcePurity >= VerificationConsts.RichPurity &&
                d.Availability >= VerificationConsts.EasyAccess && d.Abundance >= VerificationConsts.HighAbundance);
            var belowStep = rows.Count(d => d.Abundance * DepositConstants.MiningModulesAtFullAbundance < 1);
            Debug.Log(FormattableString.Invariant($"ECON_DEPOSITS sample={sample} count={rows.Length} pa={pa:F5} pb={pb:F5} ab={ab:F5} poorEasy={poor} richHard={rich} rare={rare} belowStep={belowStep} modules={rows.Sum(d => d.MiningModuleLimit)} maxModules={rows.Max(d => d.MiningModuleLimit)}"));
        }

        // Сверяем фактические доли склада после генерации с условиями отправки снабженцев.
        internal static void VerifyInputCapacities(StarSys system)
        {
            foreach (var station in system.Stations)
            {
                if (station.Owner?.FractionType == EFractionTypes.Player) continue;
                foreach (var module in station.Modules)
                {
                    if (module.Data is not IndustryModuleData data || data.Recipe is not { } recipe) continue;
                    ResourceDeposit source = default;
                    int output = 0;
                    if (data.MiningCategory.HasValue)
                    {
                        var line = (IndustryModuleState)module.State;
                        source = StationIndustry.Deposit(system, station, line.DepositId, line.ResourceId).Value;
                        output = Math.Max(1, ProductionStoragePlan.Extracted(recipe, source.ResourcePurity, 1));
                    }
                    foreach (var input in Enumerable.Range(0, recipe.Inputs?.Length ?? 0).GroupBy(i => recipe.Inputs[i].Key))
                    {
                        int batch = input.Sum(i => ProductionStoragePlan.Input(recipe, i, 1, output, source.Availability));
                        int limit = station.Storage.Limit(input.Key);
                        var (target, threshold) = StationTradePlanner.NpcPurchaseLevels(limit);
                        if (target < batch || threshold < batch - 1)
                            throw new InvalidOperationException($"Станция {station.Uid.Id}, {recipe.Key}, вход {input.Key}: " +
                                $"партия {batch}, лимит {limit}, порог {threshold}, цель {target}");
                    }
                }
            }
        }

        // После исчерпания запаса одной линии остальные могут расходовать её остатки на общем складе.
        private static int AdvanceGeneratedStores(StarSys system, int start, int end)
        {
            var mines = (from station in system.Stations
                         from module in station.Modules
                         where module.Data is IndustryModuleData { MiningCategory: not null, Recipe: not null }
                         select (line: (IndustryModuleState)module.State, recipe: ((IndustryModuleData)module.Data).Recipe)).ToArray();
            int horizon = IndustryTradeConstants.InitialMineInputTurns;
            foreach (var (_, recipe) in mines)
            {
                int capacity = ProductionStoragePlan.CoverageCycles(recipe);
                int initial = Math.Min(capacity, IndustryTradeConstants.InitialStockTurns / recipe.CycleTurns);
                horizon = (int)Math.Min(horizon, (long)(capacity - initial) * recipe.CycleTurns);
            }
            for (int turn = start; turn <= end; turn++)
            {
                if (turn > start) StationTickService.TickTurn(system, turn);
                if (turn != horizon) continue;
                foreach (var (line, recipe) in mines)
                {
                    int initial = Math.Min(ProductionStoragePlan.CoverageCycles(recipe), IndustryTradeConstants.InitialStockTurns / recipe.CycleTurns);
                    long cycles = initial + (long)(turn / recipe.CycleTurns);
                    if (line.ProcessedUnits != cycles * recipe.Outputs[0].Quantity)
                        throw new InvalidOperationException($"Остановка {recipe.Key} на общем складе в системе {system.Uid.Id}, ход {turn}");
                }
            }
            return mines.Length;
        }

        // Для каждой действующей шахты берём её месторождение, но пустой отдельный склад.
        // Так замер не зависит от стартового запаса и не меняет данные основного прогона.
        private static void ReportMiningCapacity(StarSys[] galaxy, int sample)
        {
            var output = new Dictionary<(int owner, int item), List<(int units, float access, bool moon)>>();
            var mineInputs = new Dictionary<ItemKey, long>();
            var raw = new Dictionary<ItemKey, long>();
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
                    if (!output.TryGetValue(key, out var rows)) output.Add(key, rows = new());
                    bool freeholds = station.Owner.Id == VerificationConsts.FreeholdsId;
                    int units = MeasureMine(system, station.PlanetIndex, station.MoonIndex, line.Recipe, state.DepositId,
                        out float availability, freeholds ? mineInputs : null);
                    if (freeholds)
                    {
                        var product = line.Recipe.Outputs.Single().Key;
                        raw.TryGetValue(product, out long previous);
                        raw[product] = previous + units;
                    }
                    rows.Add((units, availability, station.MoonIndex.HasValue));
                }
            }
            SectorScenarioVerification.VerifyProductionReserve(galaxy, raw, mineInputs);
            foreach (var pair in output)
            {
                Debug.Log($"ECON_MINE sample={sample} id={pair.Key.owner} item={pair.Key.item} " +
                    $"turns={turns} units={string.Join(",", pair.Value.Select(row => row.units))}");
                // Сохраняем пары «выпуск и доступность» для оценки расхода без изменения правил добычи.
                var deposits = pair.Value.Select(row => FormattableString.Invariant(
                    $"{row.units}:{row.access:R}:{(row.moon ? "moon" : "planet")}"));
                Debug.Log($"ECON_ACCESS sample={sample} id={pair.Key.owner} item={pair.Key.item} " +
                    $"deposits={string.Join(",", deposits)}");
            }
        }

        // Измеряем действующие и возможные назначения одной и той же линией с пустым складом.
        internal static int MeasureMine(in StarSys system, int? planet, int? moon, Recipe recipe, int deposit,
            out float availability, Dictionary<ItemKey, long> used = null)
        {
            int turns = StationVerificationConsts.IndustrySampleTurns;
            var product = recipe.Outputs.Single();
            var category = StationStorage.Category(product.Key);
            // Склад должен вместить и весь выпуск, и оба входа. Применяем склад штатной шахты.
            var body = system.PlanetSysArr[planet.Value];
            var deposits = moon.HasValue ? body.Moons[moon.Value].ResourceDeposits : body.Planet.ResourceDeposits;
            var source = deposits.Single(d => d.DepositId == deposit && d.ResourceId == product.Id);
            availability = source.Availability;
            var plan = new ProductionStoragePlan();
            plan.AddLine(recipe, source);
            var stores = plan.Stores().Prepend(StationFactory.Mine(category)).ToArray();
            var mine = StationVerification.Port(1, false, stores);
            mine.PlanetIndex = planet;
            mine.MoonIndex = moon;
            var test = new StarSys { PlanetSysArr = system.PlanetSysArr, Stations = new[] { mine } };
            int slot = StationVerification.LineSlot(mine);
            if (!StationIndustry.TryAssignMine(test, 0, slot, recipe, deposit))
                throw new InvalidOperationException($"Не удалось проверить добычу {recipe.Key}");
            var line = (IndustryModuleState)mine.Modules[slot].State;
            plan.Apply(mine.Storage);
            StationTickService.InitializeExtraction(test, mine, slot, turns, 0);
            var initial = mine.Cargo.Stock.ToDictionary(p => p.Key, p => p.Value);
            int observed = (int)Math.Min(turns, (long)ProductionStoragePlan.CoverageCycles(recipe) * recipe.CycleTurns);
            for (int turn = 1; turn <= observed; turn++) StationTickService.TickTurn(test, turn);
            if (line.ProcessedUnits != (long)(observed / recipe.CycleTurns) * product.Quantity)
                throw new InvalidOperationException($"Остановка {recipe.Key}: обработано {line.ProcessedUnits}, " +
                    $"на складе {mine.Storage.GetAmount(product.Key)} из {mine.Storage.Limit(product.Key)}");
            for (int turn = observed + 1; turn <= turns; turn++) StationTickService.TickTurn(test, turn);
            long produced = mine.Cargo.GetAmount(product.Key);
            if (line.ProducedUnits != produced) throw new InvalidOperationException($"Потерян выпуск {recipe.Key}");
            for (int i = 0; i < recipe.Inputs.Length; i++)
            {
                var part = recipe.Inputs[i];
                var rate = recipe.InputRates[i];
                long volume = rate.ByOutput ? produced : line.ProcessedUnits;
                long expected = rate.Required(part.Quantity, 0, checked((int)volume), source.Availability);
                long consumed = initial[part.Key] - mine.Cargo.GetAmount(part.Key);
                if (consumed != expected)
                    throw new InvalidOperationException($"Неверный расход {part.Key} по рецепту {recipe.Key}");
                if (used == null) continue;
                used.TryGetValue(part.Key, out long previous);
                used[part.Key] = previous + consumed;
            }
            return (int)produced;
        }

        // Потенциал территории до выбора первых ресурсов генератором. Для одной орбиты допускается
        // одна станция с несколькими модулями. Координаты нужны для проверки совмещения линий.
        private static void ReportSources(StarSys[] galaxy, int[][] links, int sample)
        {
            // Считаем путь набега от входа в созвездие и от входа на территорию владельца отдельно.
            var sectorDepth = EntryDepths(links, (from, to) => galaxy[from].ConstellationId != galaxy[to].ConstellationId);
            var ownerDepth = EntryDepths(links, (from, to) => galaxy[from].OwnerFrac?.Id != galaxy[to].OwnerFrac?.Id);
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
                        int units = MeasureMine(system, planet, moon, recipe, deposit.DepositId, out _);
                        sites.Add($"{planet}:{moon ?? -1}:{deposit.DepositId}:{deposit.ResourceId}:{units}:{deposit.MiningModuleLimit}");
                    }
                }

                // Места на орбитах звезды считаем отдельно от станций над планетами и лунами.
                var occupied = new HashSet<int>();
                int bodies = 0, inhabited = 0;
                for (int i = 0; i < (system.PlanetSysArr?.Length ?? 0); i++)
                {
                    var body = system.PlanetSysArr[i];
                    occupied.Add(body.OrbitIndex);
                    bodies += 1 + (body.Moons?.Length ?? 0);
                    if (!body.Planet.IsInhabited) Measure(i, null, body.Planet.ResourceDeposits);
                    else inhabited++;
                    for (int j = 0; j < (body.Moons?.Length ?? 0); j++)
                    {
                        if (!body.Moons[j].IsInhabited) Measure(i, j, body.Moons[j].ResourceDeposits);
                        else inhabited++;
                    }
                }
                int free = 0;
                for (int orbit = StationConsts.MinimumOrbit; orbit <= StarSysemConstants.OrbitSlots; orbit++)
                    if (!occupied.Contains(orbit)) free++;
                int unbound = system.Stations?.Count(s => !s.PlanetIndex.HasValue) ?? 0;
                // Все расстояния нужны для сравнения. Рынки отбираем по радиусу закупки станций.
                var distances = Distances(links, new[] { index });
                var systems = Enumerable.Range(0, galaxy.Length);
                var markets = systems.Where(i => distances[i] <= IndustryTradeConstants.MaxSupplyRadius)
                    .SelectMany(i => galaxy[i].Stations ?? Array.Empty<Station>())
                    .Where(p => p.Owner?.FractionType == EFractionTypes.Regular && StationTradePlanner.MarketFor(p) != null)
                    .Select(p => p.Owner.Id).Distinct();
                var routes = systems.Where(i => distances[i] != int.MaxValue &&
                        galaxy[i].OwnerFrac?.FractionType == EFractionTypes.Regular)
                    .Select(i => $"{i}:{distances[i]}");
                Debug.Log($"ECON_SITE sample={sample} id={system.OwnerFrac.Id} system={index} " +
                    $"sector={system.ConstellationId} home={system.isHome} bodies={bodies} inhabited={inhabited} " +
                    $"sectorDepth={sectorDepth[index]} ownerDepth={ownerDepth[index]} " +
                    $"orbits={free} unbound={unbound} near={string.Join(",", routes)} " +
                    $"markets={string.Join(",", markets)} sites={string.Join(",", sites)}");
            }
        }

        // Первая система после пересечения границы имеет глубину 0. Каждый новый вход начинает отсчёт заново.
        private static int[] EntryDepths(int[][] links, Func<int, int, bool> crossesBorder)
        {
            var entries = new HashSet<int>();
            for (int from = 0; from < links.Length; from++)
                foreach (int to in links[from])
                    if (crossesBorder(from, to)) entries.Add(to);

            var depth = Distances(links, entries);
            for (int i = 0; i < depth.Length; i++)
                if (depth[i] == int.MaxValue) depth[i] = -1; // Нет пути от внешнего входа.
            return depth;
        }

        // Кратчайшие пути от одной шахты или группы рынков, в том числе через нейтральные системы.
        internal static int[] Distances(int[][] links, IEnumerable<int> starts)
        {
            var distances = Enumerable.Repeat(int.MaxValue, links.Length).ToArray();
            var pending = new Queue<int>(starts);
            foreach (int i in pending) distances[i] = 0;
            while (pending.Count != 0)
            {
                int current = pending.Dequeue();
                foreach (int next in links[current])
                {
                    if (distances[next] != int.MaxValue) continue;
                    distances[next] = distances[current] + 1;
                    pending.Enqueue(next);
                }
            }
            return distances;
        }

        // Для входа и выхода нужны обе точки перехода, как при расчёте рейса.
        internal static IEnumerable<int> Neighbours(StarSys[] galaxy, int current)
        {
            foreach (int next in galaxy[current].links ?? Array.Empty<int>())
                if ((uint)next < galaxy.Length && JumpPoint.TryCreate(galaxy, current, next, out _) &&
                    JumpPoint.TryCreate(galaxy, next, current, out _))
                    yield return next;
        }

        // Нижняя граница дальности между рынками двух государств. Видимость цен и спрос не предполагаются.
        private static void ReportRoutes(StarSys[] galaxy, int[][] links, int sample)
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
                var distance = Distances(links, origin.Value);
                foreach (var destination in ports)
                {
                    if (destination.Key <= origin.Key) continue;
                    int jumps = destination.Value.Min(i => distance[i]);
                    Debug.Log($"ECON_ROUTE sample={sample} from={origin.Key} to={destination.Key} " +
                        $"jumps={(jumps == int.MaxValue ? -1 : jumps)} radius={IndustryTradeConstants.MaxSupplyRadius}");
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
