using System;
using System.Collections.Generic;
using System.Linq;
using _Project.DataAccess;
using _Project.Industry.Recipes;
using _Project.Items;
using _Project.Scripts.Galaxy.Data;
using _Project.Scripts.Stations;
using _Project.Scripts.Const;
using _Project.Scripts.Thinker;
using static _Project.Scripts.Const.StationVerificationConsts;
using static _Project.Scripts.Editor.StationVerification;
using static _Project.Scripts.Stations.StationFactory;

namespace _Project.Scripts.Editor
{
    internal static class ProductionCatalogVerification
    {
        // Проходим цепочки от источников, чтобы обнаружить и отсутствующие входы, и циклы.
        internal static void VerifyShipOrders(HashSet<ItemKey> raw, HashSet<ItemKey> products)
        {
            var sources = new HashSet<ItemKey>();
            var cloud = Goods("worm_trail_matter");
            foreach (var recipe in CATALOG.Recipes.Where(r => r.Type == ERecipeType.Extraction))
            {
                Check(recipe.CycleTurns > 0 && recipe.Outputs.Length == 1 &&
                    recipe.Outputs[0].Quantity > 0 && sources.Add(recipe.Outputs[0].Key), $"Ошибка добычи {recipe.Key}");
                var output = recipe.Outputs[0];
                var site = CATALOG.ProductionByRecipeId[recipe.Id].Site;
                if (site == EProductionSite.OrbitalMine)
                {
                    var extraction = Goods(StationStorage.Category(output.Key) == ECargoType.Gas
                        ? "field_emitter" : "structural_composites");
                    Check(recipe.Inputs.Length == 2 && recipe.InputRates?.Length == 2 &&
                        recipe.Inputs.All(x => products.Contains(x.Key)) &&
                        recipe.Inputs[0].Key == extraction && !recipe.InputRates[0].ByOutput &&
                        recipe.Inputs[1].Key == Goods("graphene") && recipe.InputRates[1].ByOutput,
                        $"Ошибка входных товаров шахты {recipe.Key}");
                    // База хранит физическую норму. Стоимость проверяем только на эталонной залежи.
                    double extractionCost = CATALOG.ItemsById[extraction.Id].Price * recipe.Inputs[0].Quantity /
                        recipe.InputRates[0].PerUnits / SupplyReferencePurity;
                    double liftCost = CATALOG.ItemsById[recipe.Inputs[1].Key.Id].Price * recipe.Inputs[1].Quantity /
                        recipe.InputRates[1].PerUnits;
                    double share = (extractionCost + liftCost) / CATALOG.ItemsById[output.Id].Price;
                    Check(Math.Abs(share - ExpectedMiningCostShare) <= MiningCostShareTolerance,
                        $"Суммарные затраты {recipe.Key} на эталонной залежи составили {share:P4}");
                }
                else Check(recipe.Inputs.Length == 0, "Сбор облака использует оборудование шахты");
                Check((site == EProductionSite.OrbitalMine) == !output.Key.Equals(cloud) &&
                    CATALOG.ItemsById[output.Id].IsMineable == !output.Key.Equals(cloud), $"Источник {recipe.Key}");
            }
            Check(sources.SetEquals(raw), "Перечень источников не совпадает с потребностями производства");

            HashSet<ItemKey> Reachable(IEnumerable<ItemKey> initial)
            {
                var available = new HashSet<ItemKey>(initial);
                int previous;
                do
                {
                    previous = available.Count;
                    foreach (var recipe in CATALOG.Recipes)
                        if (recipe.Type != ERecipeType.Extraction && recipe.Inputs.All(x => available.Contains(x.Key)))
                            available.Add(recipe.Outputs[0].Key);
                } while (available.Count != previous);
                return available;
            }
            Check(Reachable(sources).IsSupersetOf(products), "Промышленная цепочка содержит цикл или недоступный вход");
            var families = CATALOG.ProductionByRecipeId.Values.Where(r => r.Size != EEquipmentSize.None)
                .GroupBy(r => r.BaseRecipeId).ToArray();
            var sizes = Enum.GetValues(typeof(EEquipmentSize)).Cast<EEquipmentSize>().Where(x => x != EEquipmentSize.None);
            Check(families.Length == EquipmentFamilyCount &&
                families.All(group => group.Select(r => r.Size).OrderBy(size => size).SequenceEqual(sizes)),
                "Неполная линейка размеров оснащения");

            // Штатные заказы должны собираться и до появления облаков в галактике.
            sources.Remove(cloud);
            var ordinary = Reachable(sources);
            Check(CATALOG.HullRecipes.Count == HullRecipeCount && CATALOG.ShipLoadouts.Count == HullRecipeCount &&
                CATALOG.ShipLoadouts.Values.Select(x => x.ModelKey).Distinct().Count() == HullRecipeCount,
                "Для каждого базового корпуса нужен штатный комплект");
            VerifyMaterialUses();
            int factory = 0, dock = 0, intercept = 0;
            foreach (var order in CATALOG.ShipLoadouts.Values)
            {
                var hull = CATALOG.HullRecipes[order.ModelKey];
                Check(hull.Inputs.All(x => ordinary.Contains(x.Key)), $"Недоступен корпус {order.ModelKey}");
                VerifyNpcLoadout(order);
                foreach (var device in order.Devices)
                {
                    var recipe = CATALOG.RecipesById[device.RecipeId];
                    Check(ordinary.Contains(recipe.Outputs[0].Key), $"Недоступно изделие {recipe.Key} для {order.Key}");
                    if (CATALOG.ProductionByRecipeId[device.RecipeId].Site == EProductionSite.Factory)
                        factory += device.Amount;
                    else
                        dock += device.Amount;
                    intercept += device.InterceptCount;
                }
            }
            Check(factory == FactoryDeviceCount && dock == DockDeviceCount && intercept == InterceptTurretCount,
                $"Штатный заказ: завод {factory}, док {dock}, из них с перехватом {intercept}");
            VerifyCatalogBatches();
            VerifyMaterials(0, OrderRawUnits);
            VerifyMaterials(SampleMissileCount, ArmedOrderRawUnits);
            VerifySuppliedOrder();
        }

        // Считаем прямые применения в каталоге, включая заказы за пределами штатного флота.
        private static void VerifyMaterialUses()
        {
            // Корпуса расходуют одни и те же материалы в разных количествах.
            var hullInputs = new HashSet<ItemKey>(CATALOG.HullRecipes.Values.First().Inputs.Select(i => i.Key));
            foreach (var hull in CATALOG.HullRecipes.Values)
                Check(hullInputs.SetEquals(hull.Inputs.Select(i => i.Key)),
                    $"Состав материалов корпуса {hull.ModelKey} отличается от общего");

            // Четыре размера одного изделия дают только одно применение материала.
            var consumers = CATALOG.Recipes
                .SelectMany(r => r.Inputs.Select(i => (Material: i.Key, Family: CATALOG.ProductionByRecipeId[r.Id].BaseRecipeId)))
                .ToLookup(x => x.Material, x => x.Family);
            var propulsion = Goods("propulsion_core");
            Check(hullInputs.Contains(propulsion), "Корпус не требует двигательной подсистемы");
            // Зонды выпускаются партиями на заводе, отдельно от пусковой установки в доке.
            var probe = Goods("survey_probes");
            var probes = CATALOG.Recipes.Single(r => r.Outputs.Single().Key == probe);
            Check(CATALOG.ProductionByRecipeId[probes.Id].Site == EProductionSite.Factory &&
                probes.Outputs[0].Quantity == ProbeBatchSize && probes.Inputs.Single(p => p.Key == propulsion).Quantity == 1,
                "Неверное место выпуска или состав партии зондов");
            var materials = consumers.Select(g => g.Key).Union(hullInputs).ToArray();
            foreach (var key in materials)
            {
                int count = consumers[key].Distinct().Count() + (hullInputs.Contains(key) ? 1 : 0);
                Check(count >= MinimumMaterialUses, $"У материала {key} всего {count} прямых применений");
            }

            // Заметим и полное исчезновение материала из всех рецептов.
            Check(materials.Length == InputMaterialCount, $"В рецептах используется {materials.Length} материалов");
        }

        // На складе только внешние изделия и точный запас деталей на один штатный комплект.
        private static void VerifyNpcLoadout(ShipLoadout order)
        {
            var station = Port(1, false, Module(EStationModuleType.Equipment), Store(ECargoType.Solid, StationConsts.StorageCapacity),
                Store(ECargoType.Gas, StationConsts.StorageCapacity), Store(ECargoType.Liquid, StationConsts.StorageCapacity));
            var expected = new Dictionary<ItemKey, int>();
            foreach (var device in order.Devices)
            {
                var recipe = CATALOG.RecipesById[device.RecipeId];
                var product = recipe.Outputs.Single().Key;
                expected.Add(product, device.Amount);
                if (CATALOG.ProductionByRecipeId[recipe.Id].Site == EProductionSite.Factory)
                    station.Cargo.Add(product, device.Amount);
                else
                    foreach (var part in recipe.Inputs) station.Cargo.Add(part.Key, part.Quantity * device.Amount);
            }
            Check(NpcEquipmentDock.TryPrepare(station, order.Devices, new Dictionary<ItemKey, int>()) &&
                station.Cargo.Used == expected.Values.Sum() &&
                expected.All(x => station.Cargo.GetAmount(x.Key) == x.Value),
                $"Ошибочный расход при сборке комплекта {order.Key}");
            Check(!NpcEquipmentDock.TryPrepare(station, order.Devices, expected),
                $"Комплект {order.Key} выдан повторно после бронирования");
        }

        // Проверяем фактический расход и выход каждого изделия на складе за одну полную партию.
        private static void VerifyCatalogBatches()
        {
            foreach (var recipe in CATALOG.Recipes.Where(r => r.Type != ERecipeType.Extraction))
            {
                bool local = CATALOG.ProductionByRecipeId[recipe.Id].Site == EProductionSite.EquipmentDock;
                var station = Port(1, false, local ? Module(EStationModuleType.Equipment) : ProductionLine(recipe.Id),
                    Store(ECargoType.Solid, StationConsts.StorageCapacity),
                    Store(ECargoType.Gas, StationConsts.StorageCapacity), Store(ECargoType.Liquid, StationConsts.StorageCapacity));
                var system = new StarSys { Stations = new[] { station } };
                int turn = 0;
                foreach (var part in recipe.Inputs) station.Cargo.Add(part.Key, part.Quantity);
                var output = recipe.Outputs.Single();
                if (local)
                {
                    // Два хода без заявки не запускают сборку. Сам заказ выполняется без смены хода.
                    StationTickService.TickTurn(system, ++turn);
                    StationTickService.TickTurn(system, ++turn);
                    var request = new[] { new LoadoutDevice(recipe.Id, 1, 0) };
                    Check(station.Cargo.GetAmount(output.Key) == 0 &&
                        NpcEquipmentDock.TryPrepare(station, request, new Dictionary<ItemKey, int>()),
                        $"Сборка по запросу {recipe.Key}");
                }
                else
                {
                    while (turn < recipe.CycleTurns - 1) StationTickService.TickTurn(system, ++turn);
                    Check(station.Cargo.GetAmount(output.Key) == 0 &&
                        recipe.Inputs.All(x => station.Cargo.GetAmount(x.Key) == x.Quantity), $"Ранний выпуск {recipe.Key}");
                    StationTickService.TickTurn(system, ++turn);
                }
                Check(station.Cargo.GetAmount(output.Key) == output.Quantity &&
                    recipe.Inputs.All(x => station.Cargo.GetAmount(x.Key) == 0), $"Ошибка партии {recipe.Key}");
            }

            Recipe For(string key)
            {
                var product = Goods(key);
                return CATALOG.Recipes.Single(r => r.Outputs[0].Key.Equals(product));
            }
            var laser = For("combat_laser");
            var booster = For("shield_booster");
            var port = Port(1, false, ProductionLine(laser.Id), Store(ECargoType.Solid, StationConsts.StorageCapacity));
            int factory = LineSlot(port);
            Check(!StationIndustry.TryAssignRecipe(port, factory, For("shield_generator")) &&
                !StationIndustry.TryAssignRecipe(port, factory, booster) &&
                StationIndustry.TryAssignRecipe(port, factory, For("combat_laser_xl")), "Нарушена специализация линий");
            VerifyNpcDock(laser, booster);
        }

        // Запрос всего комплекта либо обеспечен сразу, либо склад сохраняет исходные остатки.
        private static void VerifyNpcDock(Recipe laser, Recipe booster)
        {
            var station = Port(1, false, Module(EStationModuleType.Equipment), Store(ECargoType.Solid, StationConsts.StorageCapacity));
            var device = new LoadoutDevice(booster.Id, 1, 0);
            var order = new[] { device, device, new LoadoutDevice(laser.Id, 1, 0) };
            var gun = laser.Outputs.Single().Key;
            var unit = booster.Outputs.Single().Key;
            var reserved = new Dictionary<ItemKey, int>();
            foreach (var part in booster.Inputs) station.Cargo.Add(part.Key, part.Quantity);
            bool Intact() => booster.Inputs.All(p => station.Cargo.GetAmount(p.Key) == p.Quantity);
            Check(!NpcEquipmentDock.TryPrepare(station, order, reserved) && Intact(),
                "Один набор деталей зачтён дважды");
            station.Cargo.Add(unit, 1);
            Check(!NpcEquipmentDock.TryPrepare(station, order, reserved) && Intact(),
                "Док заменил заводское орудие или списал детали при отказе");
            station.Cargo.Add(gun, 1);
            reserved[unit] = 1;
            Check(!NpcEquipmentDock.TryPrepare(station, order, reserved) && Intact(),
                "Док использовал уже забронированный прибор");
            reserved.Clear();
            Check(NpcEquipmentDock.TryPrepare(station, order, reserved) && station.Cargo.GetAmount(unit) == 2 &&
                station.Cargo.GetAmount(gun) == 1 && booster.Inputs.All(p => station.Cargo.GetAmount(p.Key) == 0),
                "Док должен собрать только один недостающий усилитель");
            Check(NpcEquipmentDock.TryPrepare(station, order, reserved) && station.Cargo.GetAmount(unit) == 2,
                "Готовый комплект не требует повторной сборки");
            var ordinary = Port(1, false, Store(ECargoType.Solid, StationConsts.StorageCapacity));
            ordinary.Cargo.Add(unit, 1);
            Check(!NpcEquipmentDock.TryPrepare(ordinary, new[] { device }, reserved), "Стыковочный док заменил док оборудования");
            var player = Port(1, true, Store(ECargoType.Solid, StationConsts.StorageCapacity));
            station.Owner = player.Owner;
            Check(!NpcEquipmentDock.TryPrepare(station, order, reserved), "Правило NPC применено к станции игрока");
        }

        // Складываем все заявки на один продукт до округления до полной партии.
        // Время по месту выпуска — сумма занятости независимых линий, без ожидания грузов.
        internal static (Dictionary<ItemKey, long> raw, Dictionary<Recipe, long> batches, long factory, long hull)
            CalculateOrder(int missiles, Dictionary<ItemKey, long> mineInputs, Dictionary<ItemKey, long> demand = null,
                IReadOnlyDictionary<ItemKey, long> minimumOutput = null)
        {
            var need = new Dictionary<ItemKey, long>();
            void Require(ItemKey key, long count)
            {
                need.TryGetValue(key, out var previous);
                need[key] = checked(previous + count);
            }

            long hullTurns = 0;
            foreach (var order in CATALOG.ShipLoadouts.Values)
            {
                var hull = CATALOG.HullRecipes[order.ModelKey];
                hullTurns += hull.CycleTurns;
                foreach (var part in hull.Inputs) Require(part.Key, part.Quantity);
                foreach (var device in order.Devices)
                    Require(CATALOG.RecipesById[device.RecipeId].Outputs.Single().Key, device.Amount);
            }
            if (missiles > 0) Require(Goods("guided_missiles"), missiles);
            if (mineInputs != null)
                foreach (var part in mineInputs) Require(part.Key, part.Value);

            var producers = CATALOG.Recipes.ToDictionary(r => r.Outputs.Single().Key);
            var ordered = new List<Recipe>();
            var visited = new HashSet<ItemKey>();
            void Visit(ItemKey key)
            {
                if (!visited.Add(key)) return;
                var recipe = producers[key];
                if (recipe.Type == ERecipeType.Extraction) return;
                foreach (var part in recipe.Inputs) Visit(part.Key);
                ordered.Add(recipe);
            }
            // Циклы и отсутствующие источники уже проверены при обходе от сырья к изделиям.
            foreach (var product in need.Keys) Visit(product);
            long factory = 0;
            var batches = new Dictionary<Recipe, long>();
            ordered.Reverse();
            foreach (var recipe in ordered)
            {
                var output = recipe.Outputs.Single();
                // Сохраняем точный спрос до округления вверх до целой партии.
                demand?.Add(output.Key, need[output.Key]);
                // Расширенный выпуск следующих ступеней уже потребовал часть резерва. Не считаем её дважды.
                long amount = need[output.Key];
                if (minimumOutput != null && minimumOutput.TryGetValue(output.Key, out long minimum))
                    amount = Math.Max(amount, minimum);
                long cycles = (amount + output.Quantity - 1) / output.Quantity;
                need.Remove(output.Key);
                foreach (var part in recipe.Inputs) Require(part.Key, cycles * part.Quantity);
                // Местные изделия требуют деталей, но не занимают линию и не добавляют ходов.
                if (CATALOG.ProductionByRecipeId[recipe.Id].Site == EProductionSite.Factory)
                {
                    factory += cycles * recipe.CycleTurns;
                    batches.Add(recipe, cycles);
                }
            }
            return (need, batches, factory, hullTurns);
        }

        private static void VerifyMaterials(int missiles, int expectedRaw)
        {
            var (need, batches, factory, hullTurns) = CalculateOrder(missiles, null);
            Check(need.Count == OrderRawTypes && need.Values.Sum() == expectedRaw,
                $"Заказ с {missiles} ракетами потребовал {need.Values.Sum()} ед. сырья из {need.Count} источников");
            if (missiles == 0)
            {
                Check(hullTurns == OrderHullTurns && factory == OrderFactoryTurns,
                    $"Загрузка линий в ходах. Корпуса {hullTurns}, фабрики {factory}");
                VerifyFactoryCapacity(batches, OrderFactoryModules);
            }
        }

        // Полные партии на пустом складе. Повторяем заказ до стабилизации спроса на входы шахт.
        private static void VerifySuppliedOrder()
        {
            var mines = CATALOG.Recipes.Where(r => r.Type == ERecipeType.Extraction)
                .ToDictionary(r => r.Outputs.Single().Key);
            var inputs = new Dictionary<ItemKey, long>();
            for (int pass = 0; pass < SupplyPassLimit; pass++)
            {
                var order = CalculateOrder(0, inputs);
                var next = new Dictionary<ItemKey, long>();
                int lines = 0, mineLinesWithBackup = 0;
                foreach (var (key, demand) in order.raw)
                {
                    var recipe = mines[key];
                    var batch = recipe.Outputs[0].Quantity;
                    double outputPerCycle = batch * SupplyReferencePurity;
                    int cycles = IndustrySampleTurns / recipe.CycleTurns;
                    Check(cycles * outputPerCycle >= 1, $"Недостаточная добыча {recipe.Key}");
                    // Доли переносятся между циклами одной линии. Последняя может простаивать часть периода.
                    int before = lines;
                    long left = demand;
                    while (left > 0)
                    {
                        int count = (int)Math.Min(cycles, Math.Ceiling(left / outputPerCycle));
                        int produced = (int)Math.Floor(count * outputPerCycle);
                        Check(produced > 0, $"Пустой выпуск {recipe.Key}");
                        left -= produced;
                        lines++;
                        for (int i = 0; i < recipe.Inputs.Length; i++)
                        {
                            var material = recipe.Inputs[i];
                            var rate = recipe.InputRates[i];
                            int volume = rate.ByOutput ? produced : count * batch;
                            next.TryGetValue(material.Key, out long previous);
                            next[material.Key] = previous + rate.Required(material.Quantity, 0, volume, SupplyReferenceAvailability);
                        }
                    }
                    // Нижняя граница. Фактическое число тел зависит от их месторождений.
                    mineLinesWithBackup += Math.Max(MinimumSourceCount, lines - before);
                }
                if (inputs.Count == next.Count && next.All(x => inputs.TryGetValue(x.Key, out long v) && v == x.Value))
                {
                    long raw = order.raw.Values.Sum();
                    UnityEngine.Debug.Log($"INDUSTRY_ORDER raw={raw} mines={lines} factoryTurns={order.factory} passes={pass + 1}");
                    Check(raw == SuppliedRawUnits && lines == SuppliedMineLines && order.factory == SuppliedFactoryTurns,
                        $"Заказ со снабжением шахт: сырья {raw}, линий добычи {lines}, ходов заводов {order.factory}");
                    Check(mineLinesWithBackup == ExpectedMineLinesWithBackup,
                        $"Минимум линий при разных источниках добычи: {mineLinesWithBackup}");
                    VerifyFactoryCapacity(order.batches, SuppliedFactoryLines);
                    VerifyFactoryLayout(order.batches);
                    return;
                }
                inputs = next;
            }
            throw new InvalidOperationException("Спрос на материалы шахт не стабилизировался");
        }

        // Проверка пробной расстановки, независимо от расчёта минимальной мощности одной линии.
        private static void VerifyFactoryLayout(Dictionary<Recipe, long> batches)
        {
            var required = batches.GroupBy(x => CATALOG.ProductionByRecipeId[x.Key.Id].BaseRecipeId)
                .ToDictionary(g => g.Key, g => g.Sum(x => x.Value * x.Key.CycleTurns));
            int factories = 0, lines = 0, maxSlots = 0;
            foreach (var system in FactoryLayout)
            foreach (var plant in system)
            {
                // Проверяем реальные ограничения каркаса с доком, рынком, питанием и складами.
                var port = Port(++factories, false);
                var parts = port.Modules.ToList();
                parts.Add(Module(EStationModuleType.Trade));
                parts.Add(Module(EStationModuleType.Reactor));
                var storage = new ProductionStoragePlan();
                foreach (int id in plant)
                {
                    Check(required.ContainsKey(id), $"Неизвестная специализация в плане завода {factories}: {id}");
                    parts.Add(ProductionLine(id));
                    storage.AddLine(CATALOG.RecipesById[id]);
                }
                parts.AddRange(storage.Stores());
                var station = Create(new StationTypeDef { Frame = EStationFrame.M }, port.Uid, port.Owner, parts.ToArray());
                storage.Apply(station.Storage);
                maxSlots = Math.Max(maxSlots, parts.Count);
                lines += plant.Length;
            }

            // Если все заводы окажутся в одной системе, их суммарной мощности всё равно хватит.
            // Проверяем, что такое размещение не проходит проверку резервирования.
            var oneSystem = new[] { FactoryLayout.SelectMany(system => system).ToArray() };
            foreach (var (id, work) in required)
            {
                int systems = CountSourceSystems(FactoryLayout, id);
                int count = FactoryLayout.Sum(s => s.Sum(plant => plant.Count(recipe => recipe == id)));
                long minimum = (work + IndustrySampleTurns - 1) / IndustrySampleTurns;
                Check(systems >= MinimumSourceCount && count >= minimum,
                    $"Рецепт {id}: систем {systems}, линий {count}, требуется минимум {MinimumSourceCount} систем и {minimum} линий");
                Check(CountSourceSystems(oneSystem, id) == 1, $"Рецепт {id}: заводы одной системы посчитаны раздельно");
            }
            Check(lines == ExpectedFactoryLinesWithBackup, $"Изменилось число линий с резервом: {lines}");
            UnityEngine.Debug.Log($"INDUSTRY_LAYOUT systems={FactoryLayout.Length} factories={factories} " +
                $"families={required.Count} lines={lines} maxSlots={maxSlots}");
        }

        // Потеря системы сразу лишает покупателей всех расположенных в ней заводов.
        private static int CountSourceSystems(int[][][] layout, int recipeId) =>
            layout.Count(system => system.Any(plant => plant.Contains(recipeId)));

        // На одну линию можно назначать разные размеры одного изделия. Партия неделима.
        // Проверяем, что для контрольного заказа достижима нижняя граница по времени работы.
        internal static void VerifyFactoryCapacity(Dictionary<Recipe, long> batches, int expectedModules,
            IReadOnlyDictionary<int, int> installed = null)
        {
            var families = batches.GroupBy(pair => CATALOG.ProductionByRecipeId[pair.Key.Id].BaseRecipeId).ToArray();
            int modules = 0;
            foreach (var family in families)
            {
                long work = family.Sum(pair => pair.Value * pair.Key.CycleTurns);
                int count = checked((int)((work + IndustrySampleTurns - 1) / IndustrySampleTurns));
                // В ручном созвездии учитываем фактически размещённые линии этой специализации.
                if (installed != null)
                    Check(installed.TryGetValue(family.Key, out count) && count > 0, $"Нет линий рецепта {family.Key}");
                var busy = new int[count];
                // Сначала распределяем длинные партии. Проверка относится только к этому набору рецептов.
                foreach (var entry in family.OrderByDescending(pair => pair.Key.CycleTurns))
                {
                    for (long batch = 0; batch < entry.Value; batch++)
                    {
                        int slot = Array.IndexOf(busy, busy.Min());
                        busy[slot] += entry.Key.CycleTurns;
                        Check(busy[slot] <= IndustrySampleTurns,
                            $"Не удалось разместить полные партии {entry.Key.Key} на {count} линиях");
                    }
                }
                modules += count;
            }
            Check(families.Length == OrderFactoryFamilies && modules == expectedModules,
                $"Для контрольного заказа потребовалось {modules} модулей по {families.Length} видам продукции");
        }
    }
}
