using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using _Project.CONST;
using _Project.DataAccess;
using _Project.Trade;
using _Project.Scripts.UI;
using UnityEngine.UIElements;
using _Project.Industry.Recipes;
using _Project.Items;
using _Project.Scripts.Core;
using _Project.Scripts.Const;
using static _Project.Scripts.Const.StationVerificationConsts;
using _Project.Scripts.Core.GameState;
using _Project.Scripts.Galaxy.Data;
using _Project.Scripts.NPC.Fraction;
using _Project.Scripts.Stations;
using _Project.Scripts.Thinker;
using static _Project.Scripts.Stations.EStationModuleType;
using static _Project.Scripts.Stations.StationFactory;

namespace _Project.Scripts.Editor
{
    internal static class StationVerification
    {
        // ID берём из загруженной базы, как и рецепты.
        internal static ItemKey Goods(string key) => new(EItemType.Item, CATALOG.Items.Single(x => x.Key == key).Id);
        internal static ItemKey Ore => Goods("minerals");
        internal static ItemKey Ice => Goods("ice");
        internal static ItemKey Ceramic => Goods("ceramics");
        private static ItemKey Other => Goods("inorganic_carbon");

        // Тестовые рецепты существуют только в локальном каталоге этой проверки.
        private static Dictionary<int, Recipe> _index;

        private static Recipe TestRecipe(Recipe recipe)
        {
            recipe.Id = checked(_index.Keys.Max() + 1);
            _index.Add(recipe.Id, recipe);
            return recipe;
        }

        public static void Run()
        {
            CatalogPreloader.PreloadAll(forceReload: true);
            _index = CATALOG.Recipes.ToDictionary(r => r.Id);
            try { CATALOG.WithRecipeIndexForVerification(_index, VerifyStations); }
            finally { _index = null; }
        }

        // Общие проверки фактических рецептов, цен и затрат шахт до прогона галактики.
        internal static void VerifyIndustry()
        {
            VerifyProductionCatalog();
            VerifyStoragePlan();
            VerifyMiningBalance();
            VerifyAvailabilityCosts();
            VerifyMiningInputs();
        }

        private static void VerifyStations()
        {
            VerifyIndustry();
            VerifySmallInputStore();
            VerifyCreditPrecision();
            VerifyJumpFuelBatch();
            VerifyFrame();
            VerifyDockRefit();
            VerifyStorage();
            VerifyResale();
            VerifyTradeInput();
            VerifyFullRecalculation();
            VerifyAccessInTransit();
            foreach (bool player in new[] { false, true })
            {
                VerifyRawMaterialTrade(player);
                VerifyResaleLimit(player);
                VerifyMissingComponent(player, "manufacture_ceramics");
                VerifyMissingComponent(player, "assemble_armor_module");
                VerifyArmorDemand(player);
                VerifySeparateProducts(player);
                VerifyProductionSales(player);
                VerifyProduction(player);
                VerifyShortage(player);
                VerifySupply(player, BatchTurns, 0);
                VerifySupply(player, BatchTurns, InitialDelay);
                VerifySupply(player, ShortCycle, InitialDelay);
                VerifyInterruption(player);
                VerifyRecipeChange(player);
            }
            VerifySaleBoundary();
            VerifyTradeModuleRemoval();
            VerifyFullSupplyLoad();
            VerifyRemainingCargo(trading: true);
            VerifyRemainingCargo(trading: false);
            VerifyCargoFirst();
            VerifyReturnAfterCancellation();
            VerifyCapacity();
            VerifyOutputLimit();
            VerifyMiningLimits();
            VerifyParallelExtraction();
            VerifySharedMine(iceFirst: false);
            VerifySharedMine(iceFirst: true);
            VerifyMiningAccess();
            VerifyChain();
            VerifyLegacyRecipes();
            VerifyRecipeArchive();
            UnityEngine.Debug.Log("STATION_VERIFICATION_PASS");
        }

        internal static void Check(bool ok, string error)
        {
            if (!ok) throw new InvalidOperationException(error);
        }

        private static void VerifyCreditPrecision()
        {
            var seller = Port(1, true, Module(Storage), Module(EStationModuleType.Trade));
            var graphene = Goods("graphene");
            seller.Cargo.Add(graphene, GrapheneSale);
            Check(StationTradePlanner.TrySetTradeSettings(seller, true, graphene), "Рынок графена");
            var market = StationTradePlanner.MarketFor(seller);
            int price = market.OrdersSell[graphene].Price;
            Check(price == GrapheneCents && market.OrdersBuy[graphene].Price == price, "Округление цены графена");
            var buyer = ThinkerVerification.Transport(VerificationConsts.PlayerShipId,
                new Fraction(ChainTraderId, "Покупатель", fractionType: EFractionTypes.Player, money: GrapheneTotal - 1));
            var offer = new TradeOffer(seller, buyer, graphene, GrapheneSale, price, 0);
            var rejected = ExchangeService.Execute(offer);
            Check(!rejected.Success && rejected.MovedAmount == 0 && rejected.TotalCents == 0 && seller.Owner.Money == 0 &&
                buyer.Owner.Money == GrapheneTotal - 1 && seller.Cargo.Used == GrapheneSale, "Покупка при нехватке копейки");
            buyer.Owner.Money++;
            var missingOwner = seller; // Копия станции с тем же складом, но без получателя оплаты.
            missingOwner.Owner = null;
            var invalid = ExchangeService.Execute(new TradeOffer(missingOwner, buyer, graphene, GrapheneSale, price, 0));
            Check(invalid.FailReason == ETradeFailReason.InvalidInput && seller.Cargo.Used == GrapheneSale &&
                buyer.Cargo.Used == 0 && buyer.Owner.Money == GrapheneTotal, "Передача груза без владельца станции");
            var check = CheckTradeService.Check(offer);
            Check(check.Success && check.MovedAmount == 0 && check.TotalCents == 0 &&
                buyer.Cargo.Used == 0 && seller.Cargo.Used == GrapheneSale &&
                buyer.Owner.Money == GrapheneTotal && seller.Owner.Money == 0, "Предварительная проверка отчиталась о передаче груза");
            var paid = ExchangeService.Execute(offer);
            Check(paid.Success && paid.MovedAmount == GrapheneSale && paid.TotalCents == GrapheneTotal &&
                buyer.Owner.Money == 0 && seller.Owner.Money == GrapheneTotal &&
                buyer.Cargo.GetAmount(graphene) == GrapheneSale, "Цена округлена после умножения на количество");

            // В версиях 11 и 12 расположение полей совпадает. Записываем в них значения в старых единицах.
            seller.Owner.Money = OldCreditBalance;
            market.OrdersBuy[graphene] = new OrderBy { Key = graphene, Amount = GrapheneSale, Price = OldCreditPrice };
            market.OrdersSell[graphene] = new OrderSell { Key = graphene, Amount = GrapheneSale, Price = OldCreditPrice };
            var world = new WorldSnapshot { Systems = new[] { new StarSys { Stations = new[] { seller } } } };
            var restored = Reload(world, stream =>
            {
                stream.Position = 0;
                stream.Write(BitConverter.GetBytes(OldCreditFormat), 0, sizeof(int));
                // До версии 18 после заголовка шли размеры двух списков отложенного ввода.
                var reader = new BinaryReader(stream);
                reader.ReadBoolean(); // Пауза.
                reader.ReadInt32(); // Выбранная система.
                reader.ReadInt32(); // Локальная система.
                Check(reader.ReadBoolean() && reader.ReadInt32() == 0, "Ожидался пустой список созвездий");
                int offset = (int)stream.Position;
                var bytes = stream.ToArray();
                stream.Write(BitConverter.GetBytes(0), 0, sizeof(int));
                stream.Write(BitConverter.GetBytes(0), 0, sizeof(int));
                stream.Write(bytes, offset, bytes.Length - offset);
            });
            var port = restored.Systems[0].Stations[0];
            var prices = StationTradePlanner.MarketFor(port);
            Check(port.Owner.Money == ConvertedBalance && prices.OrdersBuy[graphene].Price == ConvertedPrice &&
                prices.OrdersSell[graphene].Price == ConvertedPrice, "Деньги старой партии не переведены в копейки");
            port.Owner.Money++;
            var saved = Reload(restored).Systems[0].Stations[0];
            Check(saved.Owner.Money == ConvertedBalance + 1 &&
                StationTradePlanner.MarketFor(saved).OrdersBuy[graphene].Price == ConvertedPrice, "Повторный пересчёт копеек");
        }

        // Общий срок автономности для двух линий керамики и более быстрой химической линии.
        private static void VerifyStoragePlan()
        {
            int coverage = IndustryTradeConstants.WareStorageCoverageTurns;
            var ceramics = CATALOG.Recipes.Single(r => r.Key == "manufacture_ceramics");
            var chemicals = CATALOG.Recipes.Single(r => r.Key == "synthesize_industrial_chemicals");
            var plan = new ProductionStoragePlan();
            plan.AddLine(ceramics);
            plan.AddLine(ceramics);
            plan.AddLine(chemicals);
            var modules = new[] { ProductionLine(ceramics.Id), ProductionLine(ceramics.Id), ProductionLine(chemicals.Id) };
            var factory = Port(1, false, modules.Concat(plan.Stores()).ToArray());
            plan.Apply(factory.Storage);
            var recipes = new[] { (ceramics, 2), (chemicals, 1) };
            foreach (var (recipe, lines) in recipes)
            {
                int batches = (int)Math.Ceiling((decimal)coverage / recipe.CycleTurns) * lines;
                foreach (var item in recipe.Inputs.Concat(recipe.Outputs))
                    Check(factory.Storage.Limit(item.Key) == batches * item.Quantity, $"Неверный лимит {item.Key}");
                foreach (var input in recipe.Inputs) factory.Cargo.Add(input.Key, batches * input.Quantity);
            }
            var system = Reload(new StarSys { Stations = new[] { factory } }, 0);
            int turn = 0;
            Advance(system, ref turn, coverage);
            var stock = system.Stations[0].Storage;
            foreach (var (recipe, lines) in recipes)
            {
                var output = recipe.Outputs.Single();
                Check(stock.GetAmount(output.Key) == coverage / recipe.CycleTurns * lines * output.Quantity,
                    $"Линии {recipe.Key} остановились до конца расчётного срока");
            }
            int lastCeramicsTurn = (int)Math.Ceiling((decimal)coverage / ceramics.CycleTurns) * ceramics.CycleTurns;
            Advance(system, ref turn, lastCeramicsTurn - turn);
            Check(stock.GetAmount(Ceramic) == stock.Limit(Ceramic) && stock.GetAmount(Ore) == 0 && stock.GetAmount(Ice) == 0,
                "Склад двух линий керамики не обеспечил последнюю целую партию");

            // При чистоте 50 % у шахты разные основания для списания металлов и текстиля.
            var ore = CATALOG.Recipes.Single(r => r.Key == "extract_minerals");
            plan = new ProductionStoragePlan();
            plan.AddLine(ore, MiningSite().Planet.ResourceDeposits[0]);
            var mine = Port(1, false, Mine(ECargoType.Solid), plan.Stores().Single());
            system = new StarSys { Stations = new[] { mine }, PlanetSysArr = new[] { MiningSite() } };
            int slot = LineSlot(mine);
            Check(StationIndustry.TryBind(system, 0, 0) && StationIndustry.TryAssignMine(system, 0, slot, ore, OreDeposit),
                "Привязка контрольной шахты");
            mine = system.Stations[0]; // После привязки индекс планеты записан в экземпляр системы.
            plan.Apply(mine.Storage);
            int mineCycles = (int)Math.Ceiling((decimal)coverage / ore.CycleTurns);
            int raw = mineCycles * ore.Outputs[0].Quantity;
            double expectedYield = raw * (double)OrePurity;
            int outputLimit = (int)Math.Ceiling(expectedYield);
            Check(mine.Storage.Limit(Ore) == outputLimit, "Неверный лимит добываемого сырья");
            for (int i = 0; i < ore.Inputs.Length; i++)
            {
                var input = ore.Inputs[i];
                var rate = ore.InputRates[i];
                int required = rate.Required(input.Quantity, 0, rate.ByOutput ? outputLimit : raw, 0f);
                Check(mine.Storage.Limit(input.Key) == required, $"Неверный лимит {input.Key} на шахте");
            }
            turn = 0;
            int turns = mineCycles * ore.CycleTurns;
            var textile = Goods("textiles");
            mine.Cargo.Add(textile, mine.Storage.Limit(textile));
            bool rejected = false;
            try { StationTickService.InitializeExtraction(system, mine, slot, turns, 0); }
            catch (InvalidOperationException) { rejected = true; }
            Check(rejected && mine.Storage.GetAmount(Goods("refined_metals")) == 0,
                "При отказе во втором материале шахте зачислили первый");
            mine.Cargo.Remove(textile, mine.Cargo.GetAmount(textile));
            StationTickService.InitializeExtraction(system, mine, slot, int.MaxValue, 0);
            Advance(system, ref turn, turns);
            Check(mine.Storage.GetAmount(Ore) == (int)Math.Floor(expectedYield) && Line(mine, slot).ProcessedUnits == raw &&
                Line(mine, slot).Remainder == expectedYield - Math.Floor(expectedYield), "Шахта потеряла часть расчётного выпуска");
        }

        private static void VerifyMiningBalance()
        {
            StarSys MineSystem(Recipe recipe, int count, float availability)
            {
                var body = MiningSite();
                ref var deposit = ref body.Planet.ResourceDeposits[0];
                deposit.Availability = availability;
                deposit.Abundance = 1f;
                deposit.ResourceId = recipe.Outputs[0].Id;
                var system = new StarSys { OwnerFrac = Port(1, false).Owner, PlanetSysArr = new[] { body } };
                StationSectorSeeder.PlaceMine(ref system, 0, -1, Enumerable.Repeat(deposit, count).ToList());
                return system;
            }

            var ore = CATALOG.Recipes.Single(r => r.Key == "extract_minerals");
            int original = ore.CycleTurns;
            try
            {
                foreach (int duration in new[] { 3, 2 })
                {
                    ore.CycleTurns = duration;
                    var system = MineSystem(ore, 3, SupplyReferenceAvailability);
                    var mine = system.Stations.Single();
                    var lines = mine.Modules.Select(m => m.State).OfType<IndustryModuleState>().ToArray();
                    int capacity = (int)Math.Ceiling((decimal)IndustryTradeConstants.WareStorageCoverageTurns / duration);
                    int start = Math.Min(capacity, IndustryTradeConstants.InitialStockTurns / duration);
                    int cycles = (int)Math.Min(capacity, (long)start + IndustryTradeConstants.InitialMineInputTurns / duration);
                    int raw = ore.Outputs[0].Quantity;
                    double yieldPerCycle = raw * system.PlanetSysArr[0].Planet.ResourceDeposits[0].ResourcePurity;
                    Check(lines.Length == 3 && lines.All(l => l.ProcessedUnits == (long)start * raw), "Стартовый выпуск трёх линий");
                    for (int i = 0; i < ore.Inputs.Length; i++)
                    {
                        var input = ore.Inputs[i];
                        int planned = ProductionStoragePlan.Input(ore, i, cycles, (int)Math.Ceiling(yieldPerCycle * cycles), SupplyReferenceAvailability);
                        int processed = ProductionStoragePlan.Input(ore, i, start, (int)Math.Floor(yieldPerCycle * start), SupplyReferenceAvailability);
                        int remaining = planned - processed;
                        Check(mine.Storage.GetAmount(input.Key) == 3 * remaining,
                            $"Начальный остаток {input.Key} у трёх линий {ore.Key}, цикл {duration}");
                    }
                    int turn = 0;
                    Advance(system, ref turn, (cycles - start) * duration);
                    Check(lines.All(l => l.ProcessedUnits == (long)cycles * ore.Outputs[0].Quantity),
                        $"Шахте не хватило общего запаса на {cycles} циклов");
                    if (lines.All(l => Math.Floor(yieldPerCycle + l.Remainder) > mine.Storage.FreeFor(Ore)))
                    {
                        Advance(system, ref turn, duration);
                        Check(lines.All(l => l.ProcessedUnits == (long)cycles * raw),
                            "Шахта превысила проектный запас после его исчерпания");
                    }
                }
            }
            finally { ore.CycleTurns = original; }

            var carbon = CATALOG.Recipes.Single(r => r.Key == "extract_inorganic_carbon");
            original = carbon.CycleTurns;
            try
            {
                // Один цикл чертежа длиннее расчётного срока. Для закупки одной единицы нужен лимит две.
                carbon.CycleTurns = IndustryTradeConstants.WareStorageCoverageTurns + 1;
                foreach (int count in new[] { 1, 2 })
                {
                    var system = MineSystem(carbon, count, 0.95f);
                    var mine = system.Stations.Single();
                    var source = system.PlanetSysArr[0].Planet.ResourceDeposits[0];
                    var output = carbon.Outputs.Single();
                    int batchOutput = (int)Math.Ceiling(output.Quantity * (double)source.ResourcePurity);
                    Check(mine.Storage.Limit(output.Key) == count * batchOutput, "Для длинного цикла чертежа нужна одна партия на линию");
                    var material = carbon.Inputs[0].Key;
                    StationTradePlanner.Refresh(system);
                    var needs = StationTradePlanner.SupplyNeeds(mine, StationTradePlanner.MarketFor(mine));
                    Check(mine.Storage.Limit(material) == 2 && needs != null &&
                        needs.TryGetValue(material, out var need) && need.Amount >= 1, "Шахта не заказывает вход с пустого склада");
                }
            }
            finally { carbon.CycleTurns = original; }
        }

        private static void VerifySmallInputStore()
        {
            // Фиксированная партия проверяет границу 19/20 независимо от баланса каталога.
            var ceramics = TestRecipe(new Recipe { Type = ERecipeType.Manufacturing, CycleTurns = 3,
                Inputs = new[] { new ItemStack(Ore, 15), new ItemStack(Ice, 10) }, Outputs = new[] { new ItemStack(Ceramic, 10) } });
            Check(ProductionStoragePlan.MinimumInputCapacity(15) == 20, "Минимум для партии 15");
            foreach (int limit in new[] { 19, 20 })
            {
                var home = Port(1, false, Store(ECargoType.Solid, 3 * limit), Module(EStationModuleType.Trade),
                    Module(EStationModuleType.Industry));
                Check(StationIndustry.TryAssignRecipe(home, LineSlot(home), ceramics), "Назначение контрольной партии");
                var system = new StarSys { Stations = new[] { home } };
                home.Cargo.Add(Ore, 14);
                home.Cargo.Add(Ice, 10);
                bool compatible = true;
                try { GalaxyEconomyVerification.VerifyInputCapacities(system); }
                catch (InvalidOperationException) { compatible = false; }
                Check(compatible == (limit == 20), "Проверка баланса пропустила неверный лимит сырья");
                StationTradePlanner.Refresh(system);
                var needs = StationTradePlanner.SupplyNeeds(home, StationTradePlanner.MarketFor(home));
                int amount = needs != null && needs.TryGetValue(Ore, out var need) ? need.Amount : 0;
                Check(amount == (compatible ? 2 : 0), "Проверка склада расходится с решением о закупке");
                home.Cargo.Add(Ore, amount);
                for (int turn = 1; turn <= ceramics.CycleTurns; turn++) StationTickService.TickTurn(system, turn);
                Check(home.Cargo.GetAmount(Ceramic) == (compatible ? 10 : 0), "Проверка склада расходится с выпуском керамики");
            }
        }

        private static void VerifyProductionCatalog()
        {
            Check(!RetiredItemIds.Any(CATALOG.ItemsById.ContainsKey) &&
                !RetiredRecipeIds.Any(id => CATALOG.RecipesById.ContainsKey(id) || CATALOG.ProductionByRecipeId.ContainsKey(id)),
                "В каталог вернулись снятые с производства товары или рецепты");
            var products = new HashSet<ItemKey>();
            var components = new HashSet<ItemKey>();
            foreach (var recipe in CATALOG.Recipes)
            {
                if (recipe.Type == ERecipeType.Extraction) continue;
                Check(recipe.CycleTurns > 0 && recipe.Inputs.Select(i => i.Key).Distinct().Count() >= 2 &&
                    recipe.Inputs.Max(i => i.Quantity) <= MaximumInputRatio * recipe.Inputs.Min(i => i.Quantity) &&
                    recipe.Outputs.Length == 1,
                    $"Неверная партия в рецепте {recipe.Key}");
                double cost = 0;
                foreach (var input in recipe.Inputs)
                {
                    Check(input.Type == EItemType.Item && input.Quantity > 0 && CATALOG.ItemsById[input.Id].Price > 0,
                        $"Неверный компонент в рецепте {recipe.Key}");
                    components.Add(input.Key);
                    cost += (double)CATALOG.ItemsById[input.Id].Price * input.Quantity;
                }

                var output = recipe.Outputs[0];
                Check(output.Type == EItemType.Item && output.Quantity > 0 && products.Add(output.Key),
                    $"Неверный или повторный выпуск в рецепте {recipe.Key}");
                double expected = cost * (1 + EconomyConstants.ProductionMarkup) / output.Quantity;
                Check(Math.Abs(CATALOG.ItemsById[output.Id].Price - expected) <= expected * RelativePriceTolerance,
                    $"Цена выпуска по рецепту {recipe.Key} не соответствует стоимости компонентов и наценке");
            }

            components.ExceptWith(products);
            ProductionCatalogVerification.VerifyShipOrders(components, products);
            Check(products.Count == ProductionRecipeCount && components.Count == RawMaterialCount,
                $"В каталоге {products.Count} продуктов и {components.Count} видов сырья");
            // Сохраняем старые ID товаров, но исключаем встроенные системы из производственных цепочек.
            var accounted = new HashSet<ItemKey>(products);
            accounted.UnionWith(components);
            foreach (string key in RetainedHullItemKeys)
                Check(accounted.Add(Goods(key)), $"Повтор ключа или штатная система в рецептах: {key}");
            Check(CATALOG.Items.Count == accounted.Count,
                $"В каталоге {CATALOG.Items.Count} товаров, проверено {accounted.Count}");
            // Щит и пушка по-прежнему выпускаются как самостоятельные изделия.
            Check(products.Contains(Goods("shield_generator")) && products.Contains(Goods("combat_laser")),
                "Нет рецепта генератора щита или боевого лазера");
        }

        // Сбор вещества из следа червя ещё не подключён. Поставку газа имитирует проверка.
        private static void VerifyJumpFuelBatch()
        {
            var gas = Goods("worm_trail_matter");
            var fuel = Goods("jump_drive_fuel");
            var recipe = CATALOG.Recipes.Single(r => r.Key == "synthesize_jump_drive_fuel");
            Check(CATALOG.ItemsById[gas.Id].CargoType == ECargoType.Gas &&
                CATALOG.ItemsById[fuel.Id].CargoType == ECargoType.Liquid, "Типы грузов для прыжкового топлива");
            var station = Port(1, true, Module(EStationModuleType.Industry),
                Store(ECargoType.Solid, MainStorage), Store(ECargoType.Gas, MainStorage),
                Store(ECargoType.Liquid, LiquidStorage));
            var system = new StarSys { Stations = new[] { station } };
            Check(StationIndustry.TryAssignRecipe(station, LineSlot(station), recipe), "Рецепт прыжкового топлива");
            station.Cargo.Add(Ice, FuelIceStock);
            int turn = 0;
            Advance(system, ref turn, recipe.CycleTurns);
            Check(station.Cargo.GetAmount(Ice) == FuelIceStock && station.Cargo.GetAmount(fuel) == 0,
                "Без газа фабрика списала лёд или выпустила топливо");

            station.Cargo.Add(gas, FuelGasDelivery);
            system = Reload(system, turn);
            Advance(system, ref turn, recipe.CycleTurns);
            var cargo = system.Stations[0].Cargo;
            Check(cargo.GetAmount(Ice) == 0 && cargo.GetAmount(gas) == 0 && cargo.GetAmount(fuel) == ExpectedFuelOutput,
                "После загрузки неверно обработана партия прыжкового топлива");
        }

        internal static Station Port(int id, bool player, params StationModule[] extra)
        {
            var owner = new Fraction(player ? VerificationConsts.PlayerOwnerId : VerificationConsts.SellerOwnerId, "station", 0, 0, null,
                player ? EFractionTypes.Player : EFractionTypes.Regular, 0);
            var modules = new[] { Module(Dock), Module(Reactor) }.Concat(extra).ToArray();
            return Create(new StationTypeDef(), new UID(EEntityType.Station, id), owner, modules);
        }

        private static IndustryModuleState Line(Station station, int slot) => (IndustryModuleState)station.Modules[slot].State;

        private static void VerifyFrame()
        {
            var sys = new StarSys { Stations = new[] { Port(1, false) } };
            ref var station = ref sys.Stations[0];
            Check(station.SlotCount == 10 && new Station { Frame = EStationFrame.M }.SlotCount == 20 &&
                new Station { Frame = EStationFrame.L }.SlotCount == 50, "Размеры каркасов");
            Check(!TryRefit(ref sys, 0, new[] { Module(Dock) }) && !TryRefit(ref sys, 0, new[] { Module(Reactor) }),
                "Ввод станции без дока или реактора");
            var parts = new List<StationModule> { Module(Dock, DockDemand), Module(Reactor, ReactorSupply) };
            Check(TryRefit(ref sys, 0, parts.ToArray()), "Начальная комплектация");
            parts.Add(Module(EStationModuleType.Industry, ExtraDemand));
            Check(!TryRefit(ref sys, 0, parts.ToArray()) && station.PowerDemand == DockDemand && station.Modules.Length == 2,
                "Перегрузка изменила комплектацию");
            parts.Add(Module(Reactor, ExtraSupply));
            Check(TryRefit(ref sys, 0, parts.ToArray()) && station.PowerDemand == station.PowerCapacity, "Мощность 110/110");
            while (parts.Count < station.SlotCount) parts.Add(Module(Reactor));
            Check(TryRefit(ref sys, 0, parts.ToArray()), "Последнее место каркаса");
            parts.Add(Module(Storage));
            Check(!TryRefit(ref sys, 0, parts.ToArray()), "Переполнение каркаса");
        }

        // Отклонённая сборка не меняет ни один модуль. Замена дока переносит транспорт ровно один раз.
        private static void VerifyDockRefit()
        {
            var station = Port(1, true, Module(EStationModuleType.Trade));
            var system = new StarSys { Stations = new[] { station } };
            var dock = (DockModuleState)station.Modules[0].State;
            var ship = ThinkerVerification.Transport(VerificationConsts.PlayerShipId, station.Owner);
            ship.Cargo.Add(Ore, VerificationConsts.DeliveryQuantity);
            dock.DockedShips.Add(ship);
            foreach (var type in new[] { Dock, EStationModuleType.Trade })
            {
                var parts = new List<StationModule>(station.Modules);
                parts.Insert(0, Module(type));
                Check(!TryRefit(ref system, 0, parts.ToArray()) && system.Stations[0].Modules == station.Modules &&
                    dock.DockedShips.Single() == ship, $"Повторный модуль {type} изменил станцию");
            }

            var replacement = (StationModule[])station.Modules.Clone();
            replacement[0] = Module(Dock);
            Check(TryRefit(ref system, 0, replacement), "Замена занятого дока");
            var next = ThinkerVerification.Step(new WorldSnapshot { Systems = new[] { system } }, local: 0);
            var saved = Reload(next.Systems[0], next.Turn);
            var copy = saved.Stations[0].Modules.Select(m => m.State).OfType<DockModuleState>().Single().DockedShips.Single();
            Check(copy != ship && copy.Uid.Id == ship.Uid.Id && copy.Cargo.GetAmount(Ore) == VerificationConsts.DeliveryQuantity,
                "Замена дока или загрузка изменила корабль и его груз");
        }

        private static void VerifyStorage()
        {
            var liquid = Goods("hydrocarbons");
            var gas = Goods("atmospheric_gases");
            var market = Module(EStationModuleType.Trade);
            var sys = new StarSys { Stations = new[] { Port(1, true, market, Store(ECargoType.Solid, MainStorage),
                Store(ECargoType.Solid, ExtraStorage), Store(ECargoType.Liquid, LiquidStorage)) } };
            var station = sys.Stations[0];
            var storage = station.Storage;
            Check(StationTradePlanner.TrySetTradeSettings(station, true, Ore, Ice, Other, Ore), "Настройка ассортимента");
            Check(storage.Limit(Ore) == 1000 && storage.CanAdd(liquid, LiquidStorage) && !storage.CanAdd(gas, 1), "Категории хранения");
            Check(StationTradePlanner.TrySetShares(station, ECargoType.Solid, new Dictionary<ItemKey, double>
                { [Ore] = OreShare, [Ice] = IceShare, [Other] = CarbonShare }), "Пропорции склада");
            storage.Add(Ore, OreStock);
            storage.Add(Ice, IceStock);
            storage.Add(Other, CarbonStock);
            var parts = (StationModule[])station.Modules.Clone();
            int secondStore = Array.FindLastIndex(parts, m => m.Data is StorageModuleData { Category: ECargoType.Solid });
            Check(StationTradePlanner.TrySetTradeSettings(station, true, Ore, Ice, Other, Ceramic) &&
                storage.Limit(Ore) == 1125 && storage.Limit(Ice) == 675 &&
                storage.Limit(Other) == 450 && storage.Limit(Ceramic) == 750, "Добавление товара");
            storage.Add(Ceramic, CeramicStock);
            Check(StationTradePlanner.TrySetTradeSettings(station, true, Ore, Ice, Other), "Удаление товара");
            parts[secondStore] = Store(ECargoType.Solid, MainStorage);
            Check(TryRefit(ref sys, 0, parts) && storage.Limit(Ore) == 1000 && storage.Used == 2000 &&
                sys.Containers == null, "Превышение лимита при достаточной вместимости");
            parts[secondStore] = Store(ECargoType.Solid, SmallStorage);
            Check(TryRefit(ref sys, 0, parts) && storage.Used == 1500, "Сокращение склада");
            var loaded = Reload(sys, 0);
            var excess = loaded.Containers.Single().Cargo;
            Check(excess.GetAmount(Ore) == 350 && excess.GetAmount(Ice) == 75 && excess.GetAmount(Other) == 50 &&
                excess.GetAmount(Ceramic) == 25 && loaded.Stations[0].Storage.Limit(Ore) == 750 &&
                loaded.Stations[0].Cargo.GetAmount(Ore) == 1050, "Груз и лимиты после загрузки");
        }

        // Торговля без производственной линии. Доступ и ассортимент меняются независимо.
        private static void VerifyResale()
        {
            var station = Port(1, true, Module(EStationModuleType.Trade), Store(ECargoType.Solid, MainStorage));
            var npc = Port(2, false, Module(EStationModuleType.Trade), Store(ECargoType.Solid, MainStorage));
            var system = new StarSys { Stations = new[] { station, npc } };
            var market = StationTradePlanner.MarketFor(station);
            Check(market != null && market.OrdersBuy.Count == 0 && market.OrdersSell.Count == 0 &&
                StationTradePlanner.MarketFor(npc) != null && !StationTradePlanner.TrySetTradeSettings(npc, false, Ceramic),
                "Начальные настройки торговли или доступ к управлению чужой станцией");
            var goods = new[] { Ceramic, Ceramic };
            Check(StationTradePlanner.TrySetTradeSettings(station, false, goods), "Добавление керамики");
            goods[0] = Ore;
            Check(StationTradePlanner.MarketFor(station, station.Owner) == market &&
                StationTradePlanner.MarketFor(station, npc.Owner) == null &&
                market.OrdersBuy.Count == 1 && market.OrdersBuy[Ceramic].Amount == MainStorage &&
                market.OrdersSell.Count == 0 && !SearchTradeService.TryFindBestBuyerInSystem(system, Ceramic, out _),
                "Закрытие рынка потеряло спрос или позволило продажу с пустого склада");

            var ship = ThinkerVerification.Transport(VerificationConsts.PlayerShipId, npc.Owner);
            ship.Cargo.Add(Ceramic, ResalePurchase);
            int price = market.OrdersBuy[Ceramic].Price;
            long cost = (long)price * ResalePurchase;
            station.Owner.Money = cost;
            var buy = new TradeOffer(ship, station, Ceramic, ResalePurchase, price, 0);
            Check(ExchangeService.Execute(buy).FailReason == ETradeFailReason.AccessDenied &&
                station.Owner.Money == cost && ship.Cargo.Used == ResalePurchase && station.Cargo.Used == 0,
                "Запрещённая поставка изменила деньги или товар");
            var forbidden = new ItemKey(EItemType.Quest, Ceramic.Id);
            Check(ExchangeService.Execute(new TradeOffer(ship, station, forbidden, ResalePurchase, price, 0)).FailReason ==
                ETradeFailReason.InvalidInput, "Предмет из другого каталога принят за керамику");
            Check(!StationTradePlanner.TrySetTradeSettings(station, true, Ore, forbidden) &&
                !StationTradePlanner.TrySetTradeSettings(station, true, new ItemKey(EItemType.Item, int.MaxValue)) &&
                StationTradePlanner.MarketFor(station) == null && market.OrdersBuy.ContainsKey(Ceramic),
                "Недопустимый товар частично изменил настройки");
            Check(StationTradePlanner.TrySetTradeSettings(station, true, Ceramic) &&
                SearchTradeService.TryFindBestBuyerInSystem(system, Ceramic, out _) &&
                ExchangeService.Execute(buy).Success && station.Owner.Money == 0 &&
                market.OrdersBuy[Ceramic].Amount == MainStorage - ResalePurchase, "Покупка керамики");
            StationTradePlanner.Refresh(system);
            Check(market.OrdersSell[Ceramic].Amount == ResalePurchase, "Продажа сверх остатка");
            int salePrice = market.OrdersSell[Ceramic].Price;
            var sell = new TradeOffer(station, ship, Ceramic, ResaleSale, salePrice, 0);
            Check(StationTradePlanner.TrySetTradeSettings(station, false, Ceramic) &&
                !SearchTradeService.TryFindBestSellerInSystem(system, Ceramic, out _) &&
                ExchangeService.Execute(sell).FailReason == ETradeFailReason.AccessDenied &&
                station.Owner.Money == 0 && ship.Cargo.Used == 0, "Продажа постороннему на закрытом рынке");
            Check(StationTradePlanner.TrySetTradeSettings(station, true, Ceramic) &&
                ExchangeService.Execute(sell).Success && station.Owner.Money == (long)ResaleSale * salePrice &&
                station.Cargo.GetAmount(Ceramic) == ResaleRemainder && market.OrdersSell[Ceramic].Amount == ResaleRemainder,
                "Перепродажа керамики");
            Check(StationTradePlanner.TrySetTradeSettings(station, true) && market.OrdersSell.Count == 0 &&
                market.OrdersBuy.Count == 0 && station.Cargo.Used == ResaleRemainder &&
                ExchangeService.Execute(sell).FailReason == ETradeFailReason.OrderMissing,
                "Удаление товара оставило заявку или уничтожило груз");
        }

        private static void WaitForMarket(TurnController controller) =>
            Check(SpinWait.SpinUntil(() => { controller.Tick(0); return controller.CanSave; },
                TimeSpan.FromSeconds(VerificationConsts.TimeoutSeconds)), "Не завершён пересчёт рынка");

        // Настройки, распределение места и заявки меняются сразу в N.
        private static void VerifyTradeInput()
        {
            var world = ThinkerVerification.World();
            var state = new GameStateService();
            using var calc = new TurnCalculation(patrolOnly: true);
            var controller = new TurnController(state, calc, initial: world);
            WaitForMarket(controller);
            var card = UnityEditor.AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(StationCard).CloneTree();
            var controls = new StationTradeControls(card.Q("StationTrade"), state);
            var station = world.Systems[0].Stations[1];
            int id = station.Uid.Id;
            controls.Show(0, world.Systems[0].Stations[0]);
            Check(controls.Panel.style.display.value == DisplayStyle.None && !state.TrySetStationTrade(0, 1, false),
                "Доступ игрока к настройкам NPC");
            controls.Show(0, station);
            Check(card.Q<Toggle>("ExternalTrade").value && !card.Q<Toggle>("Resale").value &&
                card.Q<DropdownField>("TradeGoods").choices.Count > 0, "Отображение настроек новой станции");
            Check(state.TrySetStationTrade(0, id, false, Ceramic) && !controller.CanSave, "Старый расчёт доступен после правки");
            Check(StationTradePlanner.MarketFor(station) == null && station.Storage.Shares.ContainsKey(Ceramic) &&
                StationTradePlanner.MarketFor(station, station.Owner).OrdersBuy.ContainsKey(Ceramic),
                "Склад и рынок не обновились до запуска пересчёта");
            WaitForMarket(controller);
            Check(state.TrySetStationTrade(0, id, false, Ceramic, Ceramic) && controller.CanSave,
                "Повтор тех же настроек запустил лишний пересчёт");
            controls.Show(0, station);
            Check(!card.Q<Toggle>("ExternalTrade").value, "Карточка не обновила доступ к рынку");
            using var file = new MemoryStream();
            controller.Save(file);
            file.Position = 0;
            controller.Load(file);
            var saved = state.Current.Systems[0].Stations[1].Module<TradeModuleData>().Settings;
            Check(!saved.AllowExternalTrade && saved.Resale.SequenceEqual(new[] { Ceramic }), "Не восстановлены настройки N");
            Check(state.TrySetStationTrade(0, id, false, Ceramic, Ore), "Повторная правка на паузе");
            WaitForMarket(controller);
            state.SetRequestedRunMode(ERunMode.Step);
            controller.Tick(0);
            var published = state.Current.Systems[0].Stations[1];
            var loaded = Reload(state.Current.Systems[0], state.CurrentTurnNumber).Stations[1];
            foreach (var port in new[] { published, loaded })
            {
                var orders = StationTradePlanner.MarketFor(port, port.Owner).OrdersBuy;
                Check(StationTradePlanner.MarketFor(port) == null && orders.ContainsKey(Ceramic) && orders.ContainsKey(Ore),
                    "Потеряны настройки при публикации или сохранении");
            }
            Check(!state.TrySetStationTrade(0, id, true), "Рынок изменён в середине хода");
        }

        // В соседней системе нет собственности игрока. Сверяем повторный расчёт с единственным ходом из N.
        private static void VerifyFullRecalculation()
        {
            var source = ThinkerVerification.World();
            var factory = Port(source.Systems[1].Stations[0].Uid.Id, false, Module(EStationModuleType.Industry), Module(Storage));
            factory.Owner = source.Systems[0].Stations[0].Owner;
            source.Systems[1].Stations[0] = factory;
            source.Systems[1].OwnerFrac = factory.Owner;
            int slot = LineSlot(factory);
            Check(StationIndustry.TryAssignRecipe(factory, slot, BatchRecipe(BatchTurns)), "Рецепт удалённой фабрики");
            factory.Cargo.Add(Ore, BatchOre);
            factory.Cargo.Add(Ice, BatchIce);
            int turn = source.Turn - BatchTurns + 1;
            Advance(source.Systems[1], ref turn, BatchTurns - 1);
            var traveler = ThinkerVerification.Transport(FreeTraderId, factory.Owner);
            traveler.Work.Mission.Order = ShipOrder.Move(UnityEngine.Vector3.up * VerificationConsts.FarContact);
            source.Systems[1].State.Ships.Add(traveler);
            var state = new GameStateService();
            using var calc = new TurnCalculation();
            var turns = new TurnController(state, calc, initial: source);
            state.SelectSystemByIndex(0);
            Check(state.ActivateLocalFromSelectedSystem(), "Не выбрана локальная система");
            WaitForMarket(turns);
            Check(!state.TryOrder(FreeTraderId, new ShipOrder { Type = EOrderType.Hold }) && turns.CanSave,
                "Принят приказ чужому транспорту");
            var ship = source.Systems[0].State.Ships.Single();
            Check(state.TryAddOrder(ship.Uid.Id, new ShipOrder { Type = EOrderType.Hold }), "Приостановка покупки");
            WaitForMarket(turns);
            Check(state.TryRemoveLastOrder(ship.Uid.Id), "Возврат к покупке");
            WaitForMarket(turns);
            Check(state.Current == source && factory.Cargo.GetAmount(Ceramic) == 0 &&
                Line(factory, slot).ProductionProgressTurns == BatchTurns - 1 && traveler.Position == UnityEngine.Vector3.zero &&
                ship.Cargo.Used == 0, "Будущее движение, сделка или выпуск попали в N");
            var baseline = ThinkerVerification.Step(source, 0);
            state.SetRequestedRunMode(ERunMode.Step);
            turns.Tick(0);
            var result = state.Current;
            var remote = result.Systems[1];
            Check(result.Turn == source.Turn + 1 && result.Turn == baseline.Turn &&
                remote.State.Ships.Single().Position == baseline.Systems[1].State.Ships.Single().Position &&
                remote.State.Ships.Single().Position != traveler.Position && remote.Stations[0].Cargo.GetAmount(Ceramic) == 1 &&
                remote.Stations[0].Cargo.Used == baseline.Systems[1].Stations[0].Cargo.Used &&
                Line(remote.Stations[0], slot).ProductionProgressTurns == 0 &&
                result.Events.Count(e => e.Command == ECommandType.Buy) == 1 &&
                result.Systems[0].Stations[0].Cargo.Used == 0 &&
                result.Systems[0].OwnerFrac.Money == baseline.Systems[0].OwnerFrac.Money &&
                remote.OwnerFrac.Money == baseline.Systems[1].OwnerFrac.Money,
                "Пересчёт изменил движение, выпуск, сделку или общий счёт");
            UnityEngine.Debug.Log("FULL_RECALCULATION_PASS");
        }

        private static void VerifyAccessInTransit()
        {
            // Закрытый рынок у заказчика не мешает собственной закупке на соседней станции.
            var world = ThinkerVerification.World();
            var home = world.Systems[0].Stations[1];
            var transport = world.Systems[0].State.Ships[0];
            var goods = transport.Work.Mission.Order.Goods;
            transport.Work = default;
            transport.Work.Behavior = EShipBehavior.Supply;
            transport.Work.SupervisorId = home.Uid.Id;
            Check(StationTradePlanner.TrySetTradeSettings(home, false, goods), "Настройка заказчика");
            var next = ThinkerVerification.Step(world, local: 0);
            Check(next.Systems[0].Stations[0].Cargo.Used == 0, "Закрытый рынок остановил свой транспорт");

            // Транспорт NPC уже получил приказ. При подлёте владелец станции закрывает рынок.
            world = ThinkerVerification.World();
            var stations = world.Systems[0].Stations;
            (stations[0].Owner, stations[1].Owner) = (stations[1].Owner, stations[0].Owner);
            world.Systems[0].State.Ships[0].Owner = stations[1].Owner;
            long balance = stations[0].Owner.Money;
            using var calc = new TurnCalculation();
            var state = new GameStateService();
            var controller = new TurnController(state, calc, initial: world);
            WaitForMarket(controller); // В первом варианте N+1 покупка уже прошла.
            Check(state.TrySetStationTrade(0, stations[0].Uid.Id, false), "Закрытие рынка продавца");
            WaitForMarket(controller);
            state.SetRequestedRunMode(ERunMode.Step);
            controller.Tick(0);
            var seller = state.Current.Systems[0].Stations[0];
            var ship = ((DockModuleState)seller.Modules.Single(m => m.Type == Dock).State).DockedShips.Single();
            Check(ship.Work.Mission.Command.Status == ECommandStatus.Failed && ship.Cargo.Used == 0 &&
                seller.Owner.Money == balance && seller.Cargo.Used == VerificationConsts.DeliveryQuantity,
                "После закрытия рынка прошла сделка по прежнему приказу");

            // При новом выборе работы тот же продавец уже закрыт и в маршрут не попадает.
            world.Systems[0].links = Array.Empty<int>();
            transport = world.Systems[0].State.Ships[0];
            transport.Work = default;
            transport.Work.SupervisorId = stations[1].Uid.Id;
            transport.Work.Behavior = EShipBehavior.Supply;
            var demand = StationTradePlanner.MarketFor(stations[1]);
            demand.OrdersBuy[goods] = new OrderBy { Key = goods, Amount = VerificationConsts.DeliveryQuantity,
                Price = VerificationConsts.SalePrice };
            Check(StationTradePlanner.TrySetTradeSettings(stations[0], false), "Закрытие рынка до вылета");
            next = ThinkerVerification.Step(world, local: 0);
            Check(next.Systems[0].State.Ships.Single().Work.Mission.Order.Type == EOrderType.None,
                "Транспорт направлен к закрытому продавцу");
        }

        private static Recipe BatchRecipe(int turns) => TestRecipe(new Recipe
        {
            Type = ERecipeType.Manufacturing, CycleTurns = turns,
            Inputs = new[] { new ItemStack(Ore, BatchOre), new ItemStack(Ice, BatchIce) },
            Outputs = new[] { new ItemStack(Ceramic, 1) }
        });

        // Фабрика сама не добывает ни минералы, ни лёд. На входе одновременно есть дефицит и избыток.
        private static void VerifyRawMaterialTrade(bool player)
        {
            var trade = Module(EStationModuleType.Trade);
            var station = Port(1, player, trade, Store(ECargoType.Solid, TradeCapacity), Module(EStationModuleType.Industry));
            var recipe = CATALOG.Recipes.Single(r => r.Key == "manufacture_ceramics");
            Check(StationIndustry.TryAssignRecipe(station, LineSlot(station), recipe) &&
                station.Storage.Limit(Ore) == TradeLimit && station.Storage.Limit(Ice) == TradeLimit,
                "Лимиты сырья для керамики");
            var system = new StarSys { Stations = new[] { station } };
            station.Cargo.Add(Ore, LowerBoundary);
            station.Cargo.Add(Ice, TradeStock);
            StationTradePlanner.Refresh(system);
            var market = (TradeModuleState)trade.State;
            Check(market.OrdersBuy.ContainsKey(Ore) == !player && !market.OrdersSell.ContainsKey(Ice) &&
                (player || market.OrdersBuy[Ore].Amount == TradeLimit - LowerBoundary),
                "Граница закупки игрока не должна закрывать внешний спрос NPC");

            // Выпуск партии за один расчёт меняет обе заявки по фактическим остаткам.
            var world = new WorldSnapshot { Systems = new[] { system } };
            for (int i = 0; i < recipe.CycleTurns; i++)
                world = ThinkerVerification.Step(world, local: 0);
            system = world.Systems[0];
            station = system.Stations[0];
            market = (TradeModuleState)Array.Find(station.Modules, m => m.Type == EStationModuleType.Trade).State;
            int oreUsed = recipe.Inputs.Single(i => i.Key == Ore).Quantity;
            int iceUsed = recipe.Inputs.Single(i => i.Key == Ice).Quantity;
            Check(market.OrdersBuy[Ore].Amount == (player ? TradeTarget : TradeLimit) - LowerBoundary + oreUsed &&
                !market.OrdersSell.ContainsKey(Ore) && market.OrdersBuy.ContainsKey(Ice) == !player &&
                (player || market.OrdersBuy[Ice].Amount == TradeLimit - TradeStock + iceUsed) &&
                !market.OrdersSell.ContainsKey(Ice) && station.Cargo.GetAmount(Ice) == TradeStock - iceUsed &&
                market.OrdersSell[Ceramic].Amount == recipe.Outputs.Single().Quantity,
                "Думатель не обновил спрос и предложение после выпуска керамики");

            station.Cargo.Add(Ore, TradeStock - station.Cargo.GetAmount(Ore));
            station.Cargo.Remove(Ice, station.Cargo.GetAmount(Ice) - TradeTarget);
            StationTradePlanner.Refresh(system);
            Check(market.OrdersBuy.ContainsKey(Ore) == !player && !market.OrdersSell.ContainsKey(Ore) &&
                market.OrdersBuy.ContainsKey(Ice) == !player && !market.OrdersSell.ContainsKey(Ice) &&
                (player || market.OrdersBuy[Ore].Amount == TradeLimit - TradeStock &&
                    market.OrdersBuy[Ice].Amount == TradeLimit - TradeTarget),
                "После поставки минералов и вывоза льда остались прежние заявки");

            // При смене рецепта минералы остаются на складе, но больше не участвуют в торговле этой линии.
            var replacement = TestRecipe(new Recipe { Type = ERecipeType.Manufacturing, CycleTurns = ShortCycle,
                Inputs = new[] { new ItemStack(Ice, 1) }, Outputs = new[] { new ItemStack(Ceramic, 1) } });
            Check(StationIndustry.TryAssignRecipe(station, LineSlot(station), replacement), "Замена рецепта фабрики");
            StationTradePlanner.Refresh(system);
            Check(!market.OrdersSell.ContainsKey(Ore) && !market.OrdersBuy.ContainsKey(Ore) &&
                station.Cargo.GetAmount(Ore) == TradeStock, "Смена рецепта оставила заявку на исключённый товар");
        }

        // Без расхода или вывоза перепродажа останавливается на лимите товара.
        private static void VerifyResaleLimit(bool player)
        {
            var station = Port(1, true, Module(EStationModuleType.Trade), Store(ECargoType.Solid, ExtraStorage));
            Check(StationTradePlanner.TrySetTradeSettings(station, true, Ceramic, Ore) &&
                station.Storage.Limit(Ceramic) == TradeLimit, "Ассортимент для проверки переполнения");
            // Сначала готовим одинаковые настройки, затем задаём владельцев проверочного мира.
            var visitor = new Fraction(VerificationConsts.SellerOwnerId, "NPC", fractionType: EFractionTypes.Regular);
            if (!player) (station.Owner, visitor) = (visitor, station.Owner);
            var supplier = ThinkerVerification.Transport(VerificationConsts.PlayerShipId, visitor);
            var system = new StarSys { Stations = new[] { station } };
            int price = StationTradePlanner.MarketFor(station).OrdersBuy[Ceramic].Price;
            station.Owner.Money = (long)price * (TradeLimit + ResalePurchase);
            for (int delivered = 0; delivered < TradeLimit; delivered += ResalePurchase)
            {
                supplier.Cargo.Add(Ceramic, ResalePurchase);
                TradeBatch(supplier, station, Ceramic, ResalePurchase);
            }

            var world = ThinkerVerification.Step(new WorldSnapshot { Systems = new[] { system } }, local: 0);
            system = world.Systems[0];
            station = system.Stations[0];
            var market = StationTradePlanner.MarketFor(station);
            Check(station.Cargo.GetAmount(Ceramic) == TradeLimit && station.Cargo.GetAmount(Ore) == 0 &&
                !market.OrdersBuy.ContainsKey(Ceramic) && market.OrdersBuy[Ore].Amount == TradeLimit,
                "Без расхода изменился запас или возобновился спрос на керамику");

            // Даже при наличии денег и места под минералы лишняя партия керамики остаётся у продавца.
            supplier.Cargo.Add(Ceramic, ResalePurchase);
            long stationMoney = station.Owner.Money, sellerMoney = visitor.Money;
            var stale = new TradeOffer(supplier, station, Ceramic, ResalePurchase, price, 0);
            Check(ExchangeService.Execute(stale).FailReason == ETradeFailReason.OrderMissing &&
                supplier.Cargo.GetAmount(Ceramic) == ResalePurchase && station.Cargo.GetAmount(Ceramic) == TradeLimit &&
                station.Owner.Money == stationMoney && visitor.Money == sellerMoney, "Продажа сверх лимита керамики");
            var collector = ThinkerVerification.Transport(VerificationConsts.PlayerShipId + 1, visitor);
            TradeBatch(station, collector, Ceramic, ResalePurchase);
            StationTradePlanner.Refresh(system);
            Check(market.OrdersBuy[Ceramic].Amount == ResalePurchase, "После вывоза не возобновилась закупка");
            TradeBatch(supplier, station, Ceramic, ResalePurchase);
            Check(station.Cargo.GetAmount(Ceramic) == TradeLimit && !market.OrdersBuy.ContainsKey(Ceramic),
                "Повторная поставка не закрыла заявку");
        }

        // Убираем по одной единице каждого вида сырья до старта и после первого хода.
        private static void VerifyMissingComponent(bool player, string recipeKey)
        {
            var recipe = CATALOG.Recipes.Single(r => r.Key == recipeKey);
            foreach (var missing in recipe.Inputs)
            {
                var station = Port(1, player, Module(EStationModuleType.Industry), Store(ECargoType.Solid, MainStorage));
                var system = new StarSys { Stations = new[] { station } };
                int slot = LineSlot(station);
                Check(StationIndustry.TryAssignRecipe(station, slot, recipe), $"Назначение {recipeKey}");
                var output = recipe.Outputs.Single();
                var cargo = station.Cargo;
                cargo.Add(Other, CarbonStock);
                foreach (var input in recipe.Inputs) cargo.Add(input.Key, input.Quantity);

                int turn = 0;
                void Interrupt(int progress)
                {
                    cargo.Remove(missing.Key, 1);
                    Advance(system, ref turn, recipe.CycleTurns);
                    Check(Line(station, slot).ProductionProgressTurns == progress && cargo.GetAmount(output.Key) == 0 &&
                        recipe.Inputs.All(i => cargo.GetAmount(i.Key) == i.Quantity - (i.Key == missing.Key ? 1 : 0)) &&
                        cargo.GetAmount(Other) == CarbonStock,
                        $"{recipeKey}, нехватка товара {missing.Id}, изменился прогресс или запас при простое");
                    cargo.Add(missing.Key, 1);
                }

                Interrupt(0);
                Advance(system, ref turn, 1);
                Interrupt(1);
                Advance(system, ref turn, recipe.CycleTurns - 1);
                Check(Line(station, slot).ProductionProgressTurns == 0 && cargo.GetAmount(output.Key) == output.Quantity &&
                    recipe.Inputs.All(i => cargo.GetAmount(i.Key) == 0) && cargo.GetAmount(Other) == CarbonStock,
                    $"{recipeKey}, после пополнения товара {missing.Id} ожидалась ровно одна партия");
            }
        }

        // Проверяем всю сделку по опубликованной цене. У NPC расчётный бюджет не меняется.
        private static void TradeBatch(ITradeActor seller, ITradeActor buyer, ItemKey key, int amount)
        {
            int price = seller is Station source
                ? StationTradePlanner.MarketFor(source).OrdersSell[key].Price
                : StationTradePlanner.MarketFor((Station)buyer).OrdersBuy[key].Price;
            int sent = seller.Cargo.GetAmount(key), received = buyer.Cargo.GetAmount(key);
            long cost = (long)price * amount;
            long ExpectedBalance(ITradeActor actor, long change) =>
                actor.Owner.FractionType == EFractionTypes.Player ? actor.Money + change : EconomyConstants.NpcInfiniteMoney;
            long sellerBalance = ExpectedBalance(seller, cost), buyerBalance = ExpectedBalance(buyer, -cost);
            var result = ExchangeService.Execute(new TradeOffer(seller, buyer, key, amount, price, 0));
            Check(price > 0 && result.Success && result.MovedAmount == amount && result.TotalCents == cost &&
                seller.Cargo.GetAmount(key) == sent - amount && buyer.Cargo.GetAmount(key) == received + amount &&
                seller.Money == sellerBalance && buyer.Money == buyerBalance,
                $"Неверная поставка или оплата товара {key.Id}, количество {amount}, цена {price}, отказ {result.FailReason}");
        }

        // Линии и заявки рассчитывает Думатель. Проверка задаёт только момент прихода транспорта.
        private static void VerifyArmorDemand(bool player)
        {
            var alloys = Goods("alloys");
            var armor = Goods("armor_module");
            var silicates = Goods("silicates");
            var composites = Goods("structural_composites");
            var kiln = Port(1, !player, Module(EStationModuleType.Trade), Store(ECargoType.Solid, MainStorage),
                Module(EStationModuleType.Industry));
            var factory = Port(2, player, Module(EStationModuleType.Trade), Store(ECargoType.Solid, AssemblyStorage),
                Module(EStationModuleType.Industry), Module(EStationModuleType.Industry));
            var trader = ThinkerVerification.Transport(VerificationConsts.PlayerShipId,
                new Fraction(ChainTraderId, "Перевозчик", fractionType: EFractionTypes.Regular));
            var world = new WorldSnapshot { Systems = new[] { new StarSys { Stations = new[] { kiln, factory } } } };
            var assembly = LineSlot(factory);
            int independent = Array.FindLastIndex(factory.Modules, m => m.Data is IndustryModuleData);
            Recipe RecipeFor(string key) => CATALOG.Recipes.Single(r => r.Key == key);
            Check(StationIndustry.TryAssignRecipe(kiln, LineSlot(kiln), RecipeFor("manufacture_ceramics")) &&
                StationIndustry.TryAssignRecipe(factory, assembly, RecipeFor("assemble_armor_module")) &&
                StationIndustry.TryAssignRecipe(factory, independent, RecipeFor("synthesize_silicates")) &&
                factory.Storage.Limit(Ceramic) == AssemblyItemLimit && factory.Storage.Limit(alloys) == AssemblyItemLimit,
                "Настройка цепочки керамики и броневых модулей");
            (player ? factory : kiln).Owner.Money = ChainPlayerBudget;
            kiln.Cargo.Add(Ore, CeramicOreSupply);
            kiln.Cargo.Add(Ice, CeramicIceSupply);
            trader.Cargo.Capacity = ChainAlloySupply + ChainCompositeSupply + ExpectedArmorCount;
            trader.Cargo.Add(composites, ChainCompositeSupply);
            trader.Cargo.Add(alloys, ChainAlloySupply);

            void RunTurns(int turns)
            {
                for (int i = 0; i < turns; i++) world = ThinkerVerification.Step(world, local: 0);
                kiln = world.Systems[0].Stations[0];
                factory = world.Systems[0].Stations[1];
            }

            void Demand(ItemKey key, int expected)
            {
                var market = StationTradePlanner.MarketFor(factory);
                if (!player) expected = AssemblyItemLimit - factory.Cargo.GetAmount(key);
                bool buying = market.OrdersBuy.TryGetValue(key, out var order);
                Check(buying == (expected > 0) && order.Amount == expected && !market.OrdersSell.ContainsKey(key),
                    $"Ход {world.Turn}, игрок {player}, товар {key.Id}, спрос {order.Amount} вместо {expected}");
            }

            void DeliverCeramics(int amount)
            {
                // Партии по десять не всегда совпадают с потребностью сборки. Остаток остаётся на рынке.
                var offers = StationTradePlanner.MarketFor(kiln).OrdersSell;
                int stock = kiln.Cargo.GetAmount(Ceramic);
                Check(offers.TryGetValue(Ceramic, out var offer) && offer.Amount == stock && stock >= amount,
                    $"Ход {world.Turn}, для поставки {amount} ед. керамики на заводе есть {stock}");
                TradeBatch(kiln, trader, Ceramic, amount);
                TradeBatch(trader, factory, Ceramic, amount);
                int rest = stock - amount;
                bool selling = StationTradePlanner.MarketFor(kiln).OrdersSell.TryGetValue(Ceramic, out var remaining);
                Check(trader.Cargo.GetAmount(Ceramic) == 0 && selling == (rest > 0) && (!selling || remaining.Amount == rest),
                    $"Ход {world.Turn}, после рейса ожидалось к продаже {rest} ед. керамики");
            }

            // Покупка до целевого запаса. Пока нет сплавов и композитов, керамика не расходуется.
            RunTurns(FirstDeliveryTurn);
            Demand(Ceramic, AssemblyTarget);
            DeliverCeramics(AssemblyTarget);
            RunTurns(FirstAssemblyOrderTurn - FirstDeliveryTurn);
            Demand(Ceramic, 0);
            Check(factory.Cargo.GetAmount(Ceramic) == AssemblyTarget && factory.Cargo.GetAmount(armor) == 0 &&
                Line(factory, assembly).ProductionProgressTurns == 0, "Сборка началась без сплавов");
            Demand(alloys, AssemblyTarget);
            TradeBatch(trader, factory, alloys, AssemblyTarget);
            Demand(composites, AssemblyTarget);
            TradeBatch(trader, factory, composites, AssemblyTarget);

            // Подвозим сплавы и композиты постоянно. Керамику после повторной поставки больше не везём до остановки.
            for (int batch = 1; batch <= BatchesBeforeShortage; batch++)
            {
                int stock = factory.Cargo.GetAmount(Ceramic);
                RunTurns(AssemblyCycleTurns);
                Check(factory.Cargo.GetAmount(Ceramic) == stock - CeramicPerModule &&
                    factory.Cargo.GetAmount(alloys) == AssemblyTarget - AlloyPerModule &&
                    factory.Cargo.GetAmount(armor) == ArmorBatchOutput, $"Неверные остатки сборки на ходу {world.Turn}");
                TradeBatch(factory, trader, armor, ArmorBatchOutput);
                Demand(alloys, AlloyPerModule);
                TradeBatch(trader, factory, alloys, AlloyPerModule);
                Demand(composites, CompositePerModule);
                TradeBatch(trader, factory, composites, CompositePerModule);
                int remaining = stock - CeramicPerModule;
                Demand(Ceramic, remaining < AssemblyMinimum ? AssemblyTarget - remaining : 0);
                if (batch != RepeatOrderBatch) continue;
                DeliverCeramics(RepeatCeramicDemand);
                Demand(Ceramic, 0);
            }

            // При нулевом запасе керамики на этой же станции продолжает работать вторая линия.
            Check(factory.Cargo.GetAmount(Ceramic) == 0 && trader.Cargo.GetAmount(armor) == BatchesBeforeShortage * ArmorBatchOutput &&
                kiln.Cargo.GetAmount(Ore) == 0 && kiln.Cargo.GetAmount(Ice) == 0 &&
                kiln.Cargo.GetAmount(Ceramic) == LastCeramicDelivery, "Баланс до остановки сборки");
            factory.Cargo.Add(Ore, IndependentOreSupply);
            factory.Cargo.Add(Goods("inorganic_carbon"), IndependentCarbonSupply);
            RunTurns(AssemblyCycleTurns);
            Demand(Ceramic, AssemblyTarget);
            Check(factory.Cargo.GetAmount(alloys) == AssemblyTarget && factory.Cargo.GetAmount(armor) == 0 &&
                Line(factory, assembly).ProductionProgressTurns == 0 &&
                factory.Cargo.GetAmount(silicates) == ExpectedSilicatesPerBatch, "Нарушена независимость линий при простое");

            // Частичная поставка. За время простоя прогресс не накапливается.
            DeliverCeramics(LastCeramicDelivery);
            Demand(Ceramic, AssemblyTarget - LastCeramicDelivery);
            RunTurns(AssemblyCycleTurns - 1);
            Check(factory.Cargo.GetAmount(armor) == 0, "Досрочный выпуск после простоя");
            RunTurns(1);
            TradeBatch(factory, trader, armor, ArmorBatchOutput);
            Demand(Ceramic, AssemblyTarget - LastCeramicDelivery + CeramicPerModule);
            Check(trader.Cargo.GetAmount(armor) == ExpectedArmorCount && trader.Cargo.GetAmount(alloys) == 0 &&
                trader.Cargo.GetAmount(composites) == 0 &&
                factory.Cargo.GetAmount(composites) == AssemblyTarget - CompositePerModule &&
                factory.Cargo.GetAmount(Ceramic) == LastCeramicDelivery - CeramicPerModule &&
                factory.Cargo.GetAmount(alloys) == AssemblyTarget - AlloyPerModule &&
                factory.Cargo.GetAmount(silicates) == 2 * ExpectedSilicatesPerBatch &&
                kiln.Cargo.GetAmount(Ceramic) == 0, "Баланс после возобновления сборки");
            UnityEngine.Debug.Log($"Проверка сборки брони. Владелец {(player ? "игрок" : "NPC")}, ход {world.Turn}, " +
                $"модулей {trader.Cargo.GetAmount(armor)}, силикатов {factory.Cargo.GetAmount(silicates)}, " +
                $"остаток керамики {factory.Cargo.GetAmount(Ceramic)}, сплавов {factory.Cargo.GetAmount(alloys)}, " +
                $"баланс игрока {(player ? factory : kiln).Owner.Money}");
        }

        // Два независимых входа и общий продукт. Каждая линия может работать без выпуска соседней.
        private static void SetIndependentLines(Station station)
        {
            var first = TestRecipe(new Recipe { Type = ERecipeType.Manufacturing, CycleTurns = ShortCycle,
                Inputs = new[] { new ItemStack(Ore, 1) }, Outputs = new[] { new ItemStack(Ceramic, 1) } });
            var second = TestRecipe(new Recipe { Type = ERecipeType.Manufacturing, CycleTurns = ShortCycle,
                Inputs = new[] { new ItemStack(Other, 1) }, Outputs = new[] { new ItemStack(Ceramic, 1) } });
            Check(StationIndustry.TryAssignRecipe(station, LineSlot(station), first) &&
                StationIndustry.TryAssignRecipe(station, Array.FindLastIndex(station.Modules, m => m.Data is IndustryModuleData), second) &&
                station.Storage.Limit(Other) == TradeLimit, "Лимит второго входа");
        }

        // Назначение, смена рецепта и замена целого модуля проверяются до изменения станции.
        private static void VerifySeparateProducts(bool player)
        {
            var mine = Port(1, player, Module(Storage), Mine(ECargoType.Solid), Module(EStationModuleType.Industry));
            var site = new StarSys { Stations = new[] { mine }, PlanetSysArr = new[] { MiningSite() } };
            var ore = CATALOG.Recipes.Single(r => r.Key == "extract_minerals");
            var ceramics = CATALOG.Recipes.Single(r => r.Key == "manufacture_ceramics");
            int miningSlot = LineSlot(mine);
            Check(StationIndustry.TryBind(site, 0, 0), "Привязка шахты для проверки разделения линий");
            bool Extract() => StationIndustry.TryAssignMine(site, 0, miningSlot, ore, OreDeposit);
            bool Process() => StationIndustry.TryAssignRecipe(mine, miningSlot + 1, ceramics);
            Check(player ? Extract() && !Process() : Process() && !Extract(), "Добыча и переработка минералов вместе");

            var first = TestRecipe(new Recipe { Type = ERecipeType.Manufacturing, CycleTurns = FactoryCycle,
                Inputs = new[] { new ItemStack(Ore, 1) }, Outputs = new[] { new ItemStack(Other, 1) } });
            var second = TestRecipe(new Recipe { Type = ERecipeType.Manufacturing, CycleTurns = FactoryCycle,
                Inputs = new[] { new ItemStack(Other, 1) }, Outputs = new[] { new ItemStack(Ceramic, 1) } });
            var loop = TestRecipe(new Recipe { Type = ERecipeType.Manufacturing, CycleTurns = FactoryCycle,
                Inputs = new[] { new ItemStack(Ore, 1) }, Outputs = new[] { new ItemStack(Ceramic, 1), new ItemStack(Ore, 1) } });
            foreach (bool reverse in new[] { false, true })
            {
                var station = Port(1, player, Module(EStationModuleType.Trade), Module(Storage),
                    Module(EStationModuleType.Industry), Module(EStationModuleType.Industry));
                var system = new StarSys { Stations = new[] { station } };
                int slot = LineSlot(station), other = slot + 1;
                var assigned = reverse ? second : first;
                var rejected = reverse ? first : second;
                Check(!StationIndustry.TryAssignRecipe(station, slot, loop) &&
                    StationIndustry.TryAssignRecipe(station, slot, assigned), "Самопотребление побочного выхода");
                var resource = assigned.Inputs[0].Key;
                station.Cargo.Add(resource, 1);
                StationTickService.TickTurn(system, 1);
                StationTradePlanner.Refresh(system);
                var market = StationTradePlanner.MarketFor(station);
                int demand = market.OrdersBuy[resource].Amount;
                var dock = station.Module<DockModuleState>();
                var modules = (StationModule[])station.Modules.Clone();
                modules[other] = Module(EStationModuleType.Industry);
                ((IndustryModuleData)modules[other].Data).RecipeId = rejected.Id;
                Check(!StationIndustry.TryAssignRecipe(station, other, rejected) &&
                    !TryRefit(ref system, 0, modules) && system.Stations[0].Modules == station.Modules &&
                    system.Stations[0].Module<DockModuleState>() == dock && station.Cargo.GetAmount(resource) == 1 &&
                    Line(station, slot).ProductionProgressTurns == 1 && market.OrdersBuy[resource].Amount == demand &&
                    ((IndustryModuleData)station.Modules[other].Data).RecipeId == 0,
                    "Попытка совместить стадии изменила станцию");
                if (reverse) continue;
                var compatible = TestRecipe(new Recipe { Type = ERecipeType.Manufacturing, CycleTurns = FactoryCycle,
                    Inputs = new[] { new ItemStack(Ice, 1) }, Outputs = rejected.Outputs });
                Check(StationIndustry.TryAssignRecipe(station, other, compatible) &&
                    !StationIndustry.TryAssignRecipe(station, other, rejected) &&
                    ((IndustryModuleData)station.Modules[other].Data).RecipeId == compatible.Id,
                    "Смена рецепта совместила стадии на станции");
            }
        }

        private static void VerifyProductionSales(bool player)
        {
            var market = Module(EStationModuleType.Trade);
            var station = Port(1, player, market, Store(ECargoType.Solid, TradeCapacity),
                Module(EStationModuleType.Industry), Module(EStationModuleType.Industry));
            SetIndependentLines(station);
            var system = new StarSys { Stations = new[] { station } };
            var orders = (TradeModuleState)market.State;
            // У игрока действует настроенный порог. NPC принимает вход до полного склада.
            void CheckTrade(int stock, int buy)
            {
                int previous = station.Cargo.GetAmount(Other);
                if (previous > stock) station.Cargo.Remove(Other, previous - stock);
                if (previous < stock) station.Cargo.Add(Other, stock - previous);
                StationTradePlanner.Refresh(system);
                if (!player) buy = TradeLimit - stock;
                orders.OrdersBuy.TryGetValue(Other, out var demand);
                Check(orders.OrdersBuy.ContainsKey(Other) == (buy > 0) && demand.Amount == buy &&
                    SearchTradeService.TryFindBestBuyerInSystem(system, Other, out _) == (buy > 0) &&
                    !orders.OrdersSell.ContainsKey(Other) && StationTradePlanner.AvailableForSale(station, Other) == 0 &&
                    !SearchTradeService.TryFindBestSellerInSystem(system, Other, out _),
                    $"Неверные заявки на ресурс при запасе {stock}");
            }

            CheckTrade(0, TradeTarget);
            CheckTrade(LowerBoundary - 1, TradeTarget - LowerBoundary + 1);
            CheckTrade(LowerBoundary, 0);
            CheckTrade(TradeTarget, 0);
            CheckTrade(TradeLimit, 0);
            CheckTrade(TradeStock, 0);

            // Цена меняется только у настоящего предложения продукции.
            var settings = (TradeModuleData)market.Data;
            double basePrice = CATALOG.ItemsById[Ceramic.Id].Price;
            station.Cargo.Add(Ceramic, CeramicStock);
            foreach (float factor in new[] { NewPriceMultiplier, 1f })
            {
                settings.PriceSellMultiplier = factor;
                StationTradePlanner.Refresh(system);
                Check(orders.OrdersSell[Ceramic].Amount == CeramicStock && orders.OrdersSell[Ceramic].Price ==
                    Math.Max(1, (int)Math.Round(basePrice * factor * EconomyConstants.CentsPerCredit, MidpointRounding.AwayFromZero)),
                    "Продажа выпуска по изменённой цене");
            }

            Check(StationTradePlanner.TrySetStockTargetPercent(station, Other, CustomStockPercent) == player,
                "Изменять настройки вручную можно только у игрока");
            if (player)
            {
                Check(StationTradePlanner.TrySetTradeSettings(station, true, Other), "Настройка ассортимента");
                CheckTrade(TradeStock, 0);
                CheckTrade(LowerBoundary, CustomStockTarget - LowerBoundary);
                var next = ThinkerVerification.Step(new WorldSnapshot { Systems = new[] { system } }, local: 0);
                var loaded = Reload(next.Systems[0], next.Turn);
                StationTradePlanner.Refresh(loaded);
                var savedMarket = StationTradePlanner.MarketFor(loaded.Stations[0]);
                Check(!savedMarket.OrdersSell.ContainsKey(Other) &&
                    savedMarket.OrdersBuy[Other].Amount == CustomStockTarget - LowerBoundary + 1,
                    "После выпуска партии и загрузки потеряна настройка закупки");
                Check(StationTradePlanner.TrySetStockTargetPercent(station, Other, 0), "Нулевая цель");
                CheckTrade(TradeLimit, 0);
                StationTradePlanner.Refresh(next.Systems[0]);
                Check(StationTradePlanner.MarketFor(next.Systems[0].Stations[0]).OrdersBuy[Other].Amount ==
                    CustomStockTarget - LowerBoundary + 1, "Изменение настройки затронуло другой снимок");
                Check(StationTradePlanner.TrySetStockTargetPercent(station, Other, IndustryTradeConstants.FullPercent),
                    "Цель на весь лимит товара");
                CheckTrade(LowerBoundary, TradeLimit - LowerBoundary);
                Check(StationTradePlanner.TrySetStockTargetPercent(station, Other, IndustryTradeConstants.StockBasePercent),
                    "Возврат к стандартной цели");

                // При нечётном лимите цель закупки округляется вверх.
                var parts = (StationModule[])station.Modules.Clone();
                int store = Array.FindIndex(parts, m => m.Type == Storage);
                parts[store] = Store(ECargoType.Solid, TradeCapacity + TradeGoodsCount);
                Check(TryRefit(ref system, 0, parts), "Расширение склада");
                CheckTrade(LowerBoundary, TradeTarget + 1 - LowerBoundary);
                parts[store] = Store(ECargoType.Solid, TradeCapacity);
                Check(TryRefit(ref system, 0, parts), "Восстановление исходного склада");
            }
            CheckTrade(TradeTarget, 0);
            StationTickService.TickTurn(system, 1);
            StationTradePlanner.Refresh(system);
            Check(station.Cargo.GetAmount(Other) == TradeTarget - 1 && !orders.OrdersSell.ContainsKey(Other) &&
                orders.OrdersSell[Ceramic].Amount == CeramicStock + 1, "Закупка заблокировала собственное производство");
        }

        // Заявка осталась от предыдущего состояния. Прямой обмен и очередь дока обязаны отказать.
        private static void VerifySaleBoundary()
        {
            var world = ThinkerVerification.World(TradeStock);
            ref var system = ref world.Systems[0];
            var parts = new List<StationModule>(system.Stations[0].Modules)
                { Module(EStationModuleType.Industry), Module(EStationModuleType.Industry) };
            parts[parts.FindIndex(m => m.Type == Storage)] = Store(ECargoType.Solid, TradeCapacity);
            Check(TryRefit(ref system, 0, parts.ToArray()), "Установка линий у продавца");
            var port = system.Stations[0];
            var market = StationTradePlanner.MarketFor(port);
            var old = market.OrdersSell[Other];
            SetIndependentLines(port);
            Check(!market.OrdersSell.ContainsKey(Other), "Назначение рецепта оставило продажу ресурса");
            market.OrdersSell[Other] = old;
            var buyer = system.State.Ships.Single();
            var offer = new TradeOffer(port, buyer, Other, VerificationConsts.DeliveryQuantity, old.Price, 0);
            Check(ExchangeService.Execute(offer).FailReason == ETradeFailReason.OrderMissing &&
                port.Cargo.GetAmount(Other) == TradeStock && buyer.Cargo.Used == 0, "Прямая покупка ресурса по старой заявке");
            var next = ThinkerVerification.Step(world, local: 0);
            var seller = next.Systems[0].Stations[0];
            var ship = seller.Module<DockModuleState>().DockedShips.Single();
            Check(ship.Work.Mission.Command.Available == 0 && ship.Cargo.GetAmount(Other) == 0 &&
                seller.Cargo.GetAmount(Other) == TradeStock - 1 && seller.Cargo.GetAmount(Ceramic) == 1 &&
                !StationTradePlanner.MarketFor(seller).OrdersSell.ContainsKey(Other), "Ресурс продан при смене рецепта");
        }

        // Демонтаж у заказчика не отменяет полёт, но лишает права купить. Разгрузка остаётся доступной.
        private static void VerifyTradeModuleRemoval()
        {
            foreach (bool bought in new[] { false, true })
            {
                var world = ThinkerVerification.World();
                var ship = world.Systems[0].State.Ships[0];
                ship.Work.SupervisorId = world.Systems[0].Stations[1].Uid.Id;
                ship.Work.Behavior = EShipBehavior.Supply;
                if (bought) world = ThinkerVerification.Step(world, local: 0);
                var home = world.Systems[0].Stations[1];
                var parts = home.Modules.Where(m => m.Type != EStationModuleType.Trade).ToArray();
                Check(TryRefit(ref world.Systems[0], 1, parts), "Демонтаж торгового модуля заказчика");
                long balance = home.Owner.Money;
                int stock = world.Systems[0].Stations[0].Cargo.Used;
                do world = ThinkerVerification.Step(world, local: 0);
                while (bought && world.Turn < VerificationConsts.DeliveryTurn);
                var ports = world.Systems[0].Stations;
                Check(ports[1].Owner.Money == balance && ports[0].Cargo.Used == stock, "Сделка без торгового модуля");
                var dock = (DockModuleState)Array.Find(ports[bought ? 1 : 0].Modules, m => m.Type == Dock).State;
                var transport = dock.DockedShips.Single();
                Check(transport.Cargo.Used == 0 && ports[1].Cargo.Used == (bought ? VerificationConsts.DeliveryQuantity : 0) &&
                    transport.Work.Mission.Command.Status == (bought ? ECommandStatus.Success : ECommandStatus.Failed),
                    "Демонтаж торгового модуля неправильно изменил рейс");
            }
        }

        // До цели не хватает 101 единицы, но транспорт должен привезти всю партию в 200.
        private static void VerifyFullSupplyLoad()
        {
            var world = ThinkerVerification.World(FullSupplyLoad);
            int start = world.Turn;
            ref var system = ref world.Systems[0];
            var parts = new List<StationModule>(system.Stations[1].Modules)
                { Module(EStationModuleType.Industry), Module(EStationModuleType.Industry) };
            parts[parts.FindIndex(m => m.Type == Storage)] = Store(ECargoType.Solid, TradeCapacity);
            Check(TryRefit(ref system, 1, parts.ToArray()), "Установка линий получателя");
            var home = system.Stations[1];
            SetIndependentLines(home);
            home.Cargo.Add(Other, LowerBoundary - 1);
            StationTradePlanner.Refresh(system);
            var ship = system.State.Ships[0];
            ship.Cargo.Capacity = FullSupplyLoad;
            ship.Owner.Money = FullSupplyLoad * VerificationConsts.SalePrice;
            ship.Work = new ShipWork { SupervisorId = home.Uid.Id, Behavior = EShipBehavior.Supply };

            world = ThinkerVerification.Step(world, local: 0);
            var dock = (DockModuleState)Array.Find(world.Systems[0].Stations[0].Modules, m => m.Type == Dock).State;
            Check(dock.DockedShips.Single().Cargo.GetAmount(Other) == FullSupplyLoad,
                "Размер закупки урезан до недостачи на складе");
            while (world.Turn < VerificationConsts.DeliveryTurn) world = ThinkerVerification.Step(world, local: 0);
            home = world.Systems[0].Stations[1];
            var market = (TradeModuleState)Array.Find(home.Modules, m => m.Type == EStationModuleType.Trade).State;
            Check(home.Cargo.GetAmount(Other) == LowerBoundary - 1 + FullSupplyLoad - (world.Turn - start) &&
                !market.OrdersBuy.ContainsKey(Other) && !market.OrdersSell.ContainsKey(Other),
                "Загрузка, расход производством или снятие спроса после полного рейса");
        }

        // Транспорт привёз больше, чем вмещает склад. Производство постепенно освобождает место.
        private static void VerifyRemainingCargo(bool trading)
        {
            // Покупка проходит по обычному маршруту. К возвращению транспорта меняем ёмкость завода.
            var world = ThinkerVerification.World(ReturnLoad);
            var transport = world.Systems[0].State.Ships.Single();
            transport.Work.SupervisorId = world.Systems[0].Stations[1].Uid.Id;
            transport.Work.Behavior = EShipBehavior.Supply;
            world.Systems[0].links = Array.Empty<int>();
            world = ThinkerVerification.Step(world, local: 0);
            ref var system = ref world.Systems[0];
            var parts = system.Stations[1].Modules.Where(m => trading || m.Type != EStationModuleType.Trade).ToList();
            parts[parts.FindIndex(m => m.Type == Storage)] = Store(ECargoType.Solid, ReturnCapacity);
            parts.Add(Module(EStationModuleType.Industry));
            Check(TryRefit(ref system, 1, parts.ToArray()), "Изменение комплектации до разгрузки");
            var home = system.Stations[1];
            var recipe = TestRecipe(new Recipe { Type = ERecipeType.Manufacturing, CycleTurns = ShortCycle,
                Inputs = new[] { new ItemStack(Other, ReturnInput) }, Outputs = new[] { new ItemStack(Ceramic, 1) } });
            Check(StationIndustry.TryAssignRecipe(home, LineSlot(home), recipe), "Настройка расхода сырья");
            while (world.Turn < VerificationConsts.DeliveryTurn - 1) world = ThinkerVerification.Step(world, local: 0);
            long money = home.Owner.Money;
            for (int i = 0; i < ReturnObservationTurns; i++)
            {
                world = ThinkerVerification.Step(world, local: trading ? 0 : -1);
                var factory = world.Systems[0].Stations[1];
                var cargo = factory.Modules.Select(m => m.State).OfType<DockModuleState>().Single().DockedShips.Single().Cargo;
                var products = factory.Cargo.GetAmount(Ceramic);
                Check((i != 0 || cargo.Used == ReturnRemainder) && factory.Owner.Money == money &&
                    cargo.GetAmount(Other) + factory.Cargo.GetAmount(Other) + products * ReturnInput == ReturnLoad,
                    $"Повторная разгрузка изменила количество сырья или деньги на ходу {world.Turn}");
            }
            Check(world.Systems[0].Stations[1].Cargo.GetAmount(Ceramic) == ExpectedReturnOutput,
                $"Фабрика не использовала остаток в трюме, торговый модуль {trading}");
        }

        // Заявка меньше партии на борту. У пустого транспорта меньший ID, но рейс ему не нужен.
        private static void VerifyCargoFirst()
        {
            var world = ThinkerVerification.World();
            var system = world.Systems[0];
            var home = system.Stations[1];
            var ready = system.State.Ships.Single();
            ready.Work = new ShipWork { SupervisorId = home.Uid.Id, Behavior = EShipBehavior.Supply };
            var loaded = ThinkerVerification.Transport(ready.Uid.Id + 1, ready.Owner);
            loaded.Work = ready.Work;
            loaded.Cargo.Add(Other, ReturnRemainder);
            home.Modules.Select(m => m.State).OfType<DockModuleState>().Single().DockedShips.Add(loaded);
            home.Modules.Select(m => m.State).OfType<TradeModuleState>().Single().OrdersBuy[Other] = new OrderBy
                { Key = Other, Amount = ReturnInput, Price = VerificationConsts.SalePrice };
            var next = ThinkerVerification.Step(world, local: 0).Systems[0];
            Check(next.Stations[1].Cargo.GetAmount(Other) == ReturnRemainder &&
                next.Stations[1].Modules.Select(m => m.State).OfType<DockModuleState>().Single().DockedShips.Single().Cargo.Used == 0 &&
                next.State.Ships.Single().Work.Mission.Order.Type == EOrderType.None &&
                next.OwnerFrac.Money == system.OwnerFrac.Money, "Лишняя закупка при наличии своего груза в доке");
        }

        // Приказ отменён после покупки. После загрузки на пути домой транспорт не должен покупать повторно.
        private static void VerifyReturnAfterCancellation()
        {
            var world = ThinkerVerification.Step(ThinkerVerification.World(), local: 0);
            var ports = world.Systems[0].Stations;
            var ship = ports[0].Modules.Select(m => m.State).OfType<DockModuleState>().Single().DockedShips.Single();
            ship.Work = new ShipWork { SupervisorId = ports[1].Uid.Id, Behavior = EShipBehavior.Supply };
            var market = ports[1].Modules.Select(m => m.State).OfType<TradeModuleState>().Single();
            market.OrdersBuy[Other] = new OrderBy { Key = Other, Amount = ReturnInput, Price = VerificationConsts.SalePrice };
            long money = ports[1].Owner.Money;
            world = ThinkerVerification.Step(world, local: 0);
            Check(world.Systems[0].State.Ships.Single().Work.Mission.Command.Type == ECommandType.Undock,
                "Транспорт с купленной партией не вылетел со станции продавца");
            world.Systems[0] = Reload(world.Systems[0], world.Turn);
            while (world.Turn < VerificationConsts.DeliveryTurn) world = ThinkerVerification.Step(world, local: 0);
            var home = world.Systems[0].Stations[1];
            Check(home.Cargo.GetAmount(Other) == VerificationConsts.DeliveryQuantity && home.Owner.Money == money,
                "После загрузки возврат партии не завершился или прошла повторная покупка");
        }

        private static void VerifyShortage(bool player)
        {
            foreach (var (ore, ice) in new[] { (0, 0), (0, BatchIce), (BatchOre, 0),
                (BatchOre - 1, BatchIce), (BatchOre, BatchIce - 1) })
            {
                var station = Port(1, player, Module(EStationModuleType.Industry), Module(Storage));
                var system = new StarSys { Stations = new[] { station } };
                int slot = LineSlot(station);
                Check(StationIndustry.TryAssignRecipe(station, slot, BatchRecipe(BatchTurns)), "Рецепт перед простоем");
                if (ore > 0) station.Cargo.Add(Ore, ore);
                if (ice > 0) station.Cargo.Add(Ice, ice);
                int turn = 0;
                Advance(system, ref turn, ShortageTurns);
                Check(Line(station, slot).ProductionProgressTurns == 0 && station.Cargo.GetAmount(Ceramic) == 0 &&
                    station.Cargo.GetAmount(Ore) == ore && station.Cargo.GetAmount(Ice) == ice,
                    $"Производство при нехватке сырья (минералы {ore}, лёд {ice})");
            }
        }

        // Доставка до расчёта хода должна возобновить работу без выпуска за дни простоя.
        private static void VerifySupply(bool player, int cycle, int delay)
        {
            var station = Port(1, player, Module(EStationModuleType.Industry), Module(Storage));
            var system = new StarSys { Stations = new[] { station } };
            int slot = LineSlot(station);
            Check(StationIndustry.TryAssignRecipe(station, slot, BatchRecipe(cycle)), "Назначение рецепта фабрики");
            int turn = 0;
            station.Cargo.Add(Ore, SupplyBatches * BatchOre);
            Advance(system, ref turn, delay);
            Check(Line(station, slot).ProductionProgressTurns == 0 && Line(station, slot).ProducedUnits == 0 &&
                station.Cargo.Used == SupplyBatches * BatchOre,
                "Прогресс или списание до поставки льда");
            station.Cargo.Add(Ice, SupplyBatches * BatchIce);
            for (int batch = 1; batch <= SupplyBatches; batch++)
            {
                Advance(system, ref turn, cycle - 1);
                Check(station.Cargo.GetAmount(Ceramic) == batch - 1, $"Ранний выпуск на ходу {turn}");
                StationTickService.TickTurn(system, ++turn);
                StationTickService.TickTurn(system, turn); // Повтор не меняет выпуск за тот же ход.
                int left = SupplyBatches - batch;
                Check(Line(station, slot).ProducedUnits == batch && station.Cargo.GetAmount(Ceramic) == batch &&
                    station.Cargo.GetAmount(Ore) == left * BatchOre &&
                    station.Cargo.GetAmount(Ice) == left * BatchIce, $"Неверный остаток после выпуска на ходу {turn}");
            }
            // Выпуск без места должен отличаться от успешного цикла и ожидания сырья.
            station.Cargo.Add(Ore, BatchOre);
            station.Cargo.Add(Ice, BatchIce);
            station.Cargo.Add(Ceramic, station.Storage.FreeFor(Ceramic));
            Advance(system, ref turn, cycle);
            Check(Line(station, slot).BlockedTurns == 1 && Line(station, slot).ProducedUnits == SupplyBatches,
                "Счётчик выпуска изменился при полном складе");
        }

        private static void VerifyInterruption(bool player)
        {
            var station = Port(1, player, Module(EStationModuleType.Industry), Module(Storage));
            var system = new StarSys { Stations = new[] { station } };
            int slot = LineSlot(station);
            Check(StationIndustry.TryAssignRecipe(station, slot, BatchRecipe(BatchTurns)), "Назначение рецепта перед простоем");
            int turn = 0;
            station.Cargo.Add(Ore, BatchOre);
            station.Cargo.Add(Ice, BatchIce);
            Advance(system, ref turn, TurnsBeforeInterruption);
            station.Cargo.Remove(Ice, BatchIce);
            Advance(system, ref turn, InterruptionTurns);
            system = Reload(system, turn);
            station = system.Stations[0];
            Check(Line(station, slot).ProductionProgressTurns == TurnsBeforeInterruption &&
                station.Cargo.GetAmount(Ore) == BatchOre, "Изменился прогресс во время простоя или загрузки");
            station.Cargo.Add(Ice, BatchIce);
            Advance(system, ref turn, BatchTurns - TurnsBeforeInterruption - 1);
            Check(station.Cargo.GetAmount(Ceramic) == 0, "Ранний выпуск прерванной партии");
            StationTickService.TickTurn(system, ++turn);
            Check(station.Cargo.Used == 1 && station.Cargo.GetAmount(Ceramic) == 1 &&
                Line(station, slot).ProductionProgressTurns == 0, $"Потеря или повтор партии на ходу {turn}");
        }

        private static void VerifyRecipeChange(bool player)
        {
            var station = Port(1, player, Module(EStationModuleType.Industry), Module(EStationModuleType.Industry), Module(Storage));
            var system = new StarSys { Stations = new[] { station } };
            int first = LineSlot(station);
            int second = Array.FindLastIndex(station.Modules, m => m.Data is IndustryModuleData);
            var original = BatchRecipe(BatchTurns);
            var replacement = BatchRecipe(FactoryCycle);
            Check(StationIndustry.TryAssignRecipe(station, first, original) &&
                StationIndustry.TryAssignRecipe(station, second, original), "Назначение двух одинаковых рецептов");
            station.Cargo.Add(Ore, BatchOre * 2);
            station.Cargo.Add(Ice, BatchIce * 2);
            int turn = 0;
            Advance(system, ref turn, BatchTurns - 1);
            Check(StationIndustry.TryAssignRecipe(station, first, replacement), "Замена рецепта первой линии");
            StationTickService.TickTurn(system, ++turn);
            Check(Line(station, first).ProductionProgressTurns == 1 && Line(station, second).ProductionProgressTurns == 0 &&
                station.Cargo.GetAmount(Ceramic) == 1 && station.Cargo.GetAmount(Ore) == BatchOre &&
                station.Cargo.GetAmount(Ice) == BatchIce, "Замена рецепта затронула вторую линию или списала сырьё");
            Advance(system, ref turn, replacement.CycleTurns - 1);
            Check(station.Cargo.Used == 2 && station.Cargo.GetAmount(Ceramic) == 2 &&
                Line(station, first).ProductionProgressTurns == 0, "Новый рецепт не прошёл полный цикл");
        }

        private static void VerifyProduction(bool player)
        {
            var station = Port(1, player, Module(EStationModuleType.Industry), Module(EStationModuleType.Industry), Module(Storage));
            var system = new StarSys { Stations = new[] { station } };
            int first = LineSlot(station);
            int second = Array.FindLastIndex(station.Modules, m => m.Data is IndustryModuleData);
            var recipe = BatchRecipe(BatchTurns);
            Check(first != second && StationIndustry.TryAssignRecipe(station, first, recipe) &&
                StationIndustry.TryAssignRecipe(station, second, recipe), "Рецепт на двух линиях");

            int turn = 0;
            station.Cargo.Add(Ore, BatchOre);
            station.Cargo.Add(Ice, BatchIce);
            Advance(system, ref turn, BatchTurns);
            Check(station.Cargo.GetAmount(Ceramic) == 1 && Line(station, second).ProductionProgressTurns == BatchTurns - 1,
                "Общее сырьё");

            Advance(system, ref turn, BatchTurns - 1);
            system = Reload(system, turn);
            station = system.Stations[0];
            station.Cargo.Add(Ore, BatchOre);
            station.Cargo.Add(Ice, BatchIce);
            StationTickService.TickTurn(system, ++turn);
            StationTickService.TickTurn(system, turn); // повтор того же хода
            Check(station.Cargo.Used == 2 && Line(station, first).ProductionProgressTurns == 1 &&
                Line(station, second).ProductionProgressTurns == 0, "Возобновление после загрузки");
            int expected = station.Cargo.GetAmount(Ceramic) + 2; // По одной партии с каждой линии.
            station.Cargo.Add(Ore, BatchOre * 2);
            station.Cargo.Add(Ice, BatchIce * 2);
            Advance(system, ref turn, BatchTurns);
            Check(station.Cargo.GetAmount(Ceramic) == expected && station.Cargo.Used == expected,
                "Две линии не израсходовали сырьё на две партии");
        }

        private static void Advance(StarSys system, ref int turn, int turns)
        {
            for (int i = 0; i < turns; i++) StationTickService.TickTurn(system, ++turn);
        }

        private static void VerifyCapacity()
        {
            var station = Port(1, true, Module(EStationModuleType.Industry), Store(ECargoType.Solid, FactoryCapacity));
            var system = new StarSys { Stations = new[] { station } };
            int slot = LineSlot(station);
            var recipe = TestRecipe(new Recipe { Type = ERecipeType.Manufacturing, CycleTurns = FactoryCycle,
                Inputs = new[] { new ItemStack(Ore, FactoryInput) }, Outputs = new[] { new ItemStack(Ceramic, FactoryOutput) } });
            Check(StationIndustry.TryAssignRecipe(station, slot, recipe), "Рецепт керамики");
            station.Cargo.Add(Ore, FactoryOre);
            station.Cargo.Add(Other, FactoryOther);
            int turn = 0;
            Advance(system, ref turn, BlockedTurns);
            Check(station.Cargo.Used == FactoryOre + FactoryOther && Line(station, slot).ProductionProgressTurns == FactoryCycle,
                "Партия без места");
            system = Reload(system, turn);
            station = system.Stations[0];
            Check(Line(station, slot).ProductionProgressTurns == FactoryCycle, "Загрузка потеряла готовую партию");
            int missingSpace = station.Cargo.Used + FactoryOutput - FactoryInput - FactoryCapacity;
            station.Cargo.Remove(Other, missingSpace);
            StationTickService.TickTurn(system, ++turn);
            Check(station.Cargo.GetAmount(Ore) == 160 && station.Cargo.GetAmount(Ceramic) == 100 &&
                Line(station, slot).ProductionProgressTurns == 0, "Обмен сырья на продукцию");

            // Списание твёрдого сырья не освобождает место для жидкой продукции.
            var liquid = Goods("industrial_chemicals");
            var mixed = TestRecipe(new Recipe { Type = ERecipeType.Chemistry, CycleTurns = 1,
                Inputs = new[] { new ItemStack(Ore, FactoryInput) },
                Outputs = new[] { new ItemStack(Ceramic, MixedOutput), new ItemStack(liquid, MixedOutput) } });
            Check(StationIndustry.TryAssignRecipe(station, slot, mixed), "Смешанная партия");
            StationTickService.TickTurn(system, ++turn);
            Check(station.Cargo.GetAmount(Ore) == 160 && station.Cargo.GetAmount(Ceramic) == 100,
                "Частичный выпуск смешанной партии");
            Check(TryRefit(ref system, 0, station.Modules.Append(Store(ECargoType.Liquid, MixedOutput)).ToArray()), "Склад жидкостей");
            StationTickService.TickTurn(system, ++turn);
            Check(station.Cargo.GetAmount(Ore) == 120 && station.Cargo.GetAmount(Ceramic) == 110 &&
                station.Cargo.GetAmount(liquid) == 10, "Выпуск смешанной партии");
        }

        private static void VerifyOutputLimit()
        {
            var station = Port(1, true, Module(EStationModuleType.Industry), Store(ECargoType.Solid, FactoryCapacity));
            var system = new StarSys { Stations = new[] { station } };
            int slot = LineSlot(station);
            var recipe = TestRecipe(new Recipe { Type = ERecipeType.Manufacturing, CycleTurns = FactoryCycle,
                Inputs = new[] { new ItemStack(Ore, FactoryInput) }, Outputs = new[] { new ItemStack(Ceramic, FactoryOutput) } });
            Check(StationIndustry.TryAssignRecipe(station, slot, recipe), "Настройка лимита выпуска");

            void Limit(int quantity)
            {
                double share = (double)quantity / FactoryCapacity;
                Check(StationTradePlanner.TrySetShares(station, ECargoType.Solid, new Dictionary<ItemKey, double>
                    { [Ore] = 1 - share, [Ceramic] = share }) && station.Storage.Limit(Ceramic) == quantity,
                    "Лимит выпуска не применился");
            }

            station.Cargo.Add(Ore, FactoryInput);
            Limit(RestrictedOutput);
            int turn = 0;
            Advance(system, ref turn, BlockedTurns);
            Check(station.Cargo.GetAmount(Ore) == FactoryInput && station.Cargo.GetAmount(Ceramic) == 0 &&
                Line(station, slot).ProductionProgressTurns == FactoryCycle, "Выпуск сверх лимита");
            Limit(FactoryOutput);
            StationTickService.TickTurn(system, ++turn);
            Check(station.Cargo.GetAmount(Ore) == 0 && station.Cargo.GetAmount(Ceramic) == FactoryOutput &&
                Line(station, slot).ProductionProgressTurns == 0, "Выпуск задержанной партии после изменения лимита");
        }

        // При той же чистоте расход текстиля на подъём и выход не зависят от трудности извлечения.
        private static void VerifyAvailabilityCosts()
        {
            var recipe = CATALOG.Recipes.Single(r => r.Key == "extract_minerals");
            foreach (var (availability, metals) in MineralInputCases)
            {
                var body = MiningSite();
                ref var deposit = ref body.Planet.ResourceDeposits[0];
                deposit.Availability = availability;
                deposit.ResourcePurity = SupplyReferencePurity;
                var plan = new ProductionStoragePlan();
                plan.AddLine(recipe, deposit);
                var mine = Port(1, false, Mine(ECargoType.Solid), plan.Stores().Single());
                var system = new StarSys { Stations = new[] { mine }, PlanetSysArr = new[] { body } };
                int slot = LineSlot(mine), turn = 0;
                Check(StationIndustry.TryBind(system, 0, 0) &&
                    StationIndustry.TryAssignMine(system, 0, slot, recipe, OreDeposit), "Не назначена контрольная шахта");
                mine = system.Stations[0];
                plan.Apply(mine.Storage);
                // Количества заданы независимо от штатного расчёта складов и стартовой поставки.
                mine.Cargo.Add(Goods("refined_metals"), metals);
                mine.Cargo.Add(Goods("textiles"), FullMineBatchTextiles);
                Advance(system, ref turn, IndustrySampleTurns);
                Check(mine.Cargo.GetAmount(Ore) == FullMineBatchOutput && mine.Cargo.Used == FullMineBatchOutput,
                    $"Расход материалов на залежи с доступностью {availability:P2}");
            }
        }

        // Шахта игрока ждёт оба материала. После загрузки учитывается уже оплаченный расход.
        private static void VerifyMiningInputs()
        {
            var mine = Port(1, true, Module(Storage), Mine(ECargoType.Solid));
            var system = new StarSys { Stations = new[] { mine }, PlanetSysArr = new[] { MiningSite() } };
            int slot = LineSlot(mine), turn = 0;
            var recipe = CATALOG.Recipes.Single(r => r.Key == "extract_minerals");
            var material = Goods("refined_metals");
            var textiles = Goods("textiles");
            Check(StationIndustry.TryBind(system, 0, 0) &&
                StationIndustry.TryAssignMine(system, 0, slot, recipe, OreDeposit), "Назначение шахты с материалами");
            mine.Cargo.Add(material, MiningMetalsPerCycle);
            Advance(system, ref turn, recipe.CycleTurns);
            Check(Line(mine, slot).ProductionProgressTurns == 0 && mine.Cargo.GetAmount(material) == MiningMetalsPerCycle &&
                mine.Cargo.GetAmount(Ore) == 0, "Шахта работала без текстиля");
            mine.Cargo.Add(textiles, MiningFirstTextiles);
            Advance(system, ref turn, recipe.CycleTurns);
            Check(mine.Cargo.GetAmount(material) == 0 && mine.Cargo.GetAmount(textiles) == 0,
                "Не списаны входы первой партии");
            system = Reload(system, turn);
            mine = system.Stations[0];
            mine.Cargo.Add(material, MiningMetalsPerCycle);
            mine.Cargo.Add(textiles, 2 * MiningNextTextiles);
            Advance(system, ref turn, recipe.CycleTurns);
            Check(mine.Cargo.GetAmount(Ore) == InitialOreYield && mine.Cargo.GetAmount(textiles) == MiningNextTextiles, "Повторное списание после загрузки");
            Advance(system, ref turn, recipe.CycleTurns);
            Check(mine.Cargo.GetAmount(Ore) == InitialOreYield && Line(mine, slot).ProductionProgressTurns == 0,
                "Нет паузы на границе нормы металлов");
            mine.Cargo.Add(material, MiningMetalsPerCycle);
            Advance(system, ref turn, recipe.CycleTurns);
            Check(mine.Cargo.GetAmount(Ore) == ThirdOreYield && mine.Cargo.GetAmount(material) == 0,
                "После поставки шахта не продолжила выпуск");
        }

        // Два ресурса одной планеты делят станцию, у каждого свой предел даже при простое.
        private static void VerifyMiningLimits()
        {
            foreach (var sample in MiningLimitCases)
                Check(new ResourceDeposit { Abundance = sample.Abundance }.MiningModuleLimit == sample.Limit,
                    $"Предел модулей при распространённости {sample.Abundance:P3}");

            var body = MiningSite();
            var minerals = body.Planet.ResourceDeposits[0];
            var water = body.Moons[0].ResourceDeposits[0];
            minerals.Abundance = LimitedOreAbundance;
            water.Abundance = LimitedIceAbundance;
            body.Planet.ResourceDeposits = new[] { minerals, water };
            body.Moons = Array.Empty<Moon>();
            var port = Port(1, true, Module(Storage), Module(Reactor));
            port.Frame = EStationFrame.M;
            var system = new StarSys { Stations = new[] { port }, PlanetSysArr = new[] { body } };
            var modules = port.Modules.Concat(Enumerable.Range(0, ExpectedOreLines + ExpectedIceLines + 1)
                .Select(_ => Mine(ECargoType.Solid))).ToArray();
            Check(TryRefit(ref system, 0, modules) && StationIndustry.TryBind(system, 0, 0), "Станция с запасной линией");
            var ore = CATALOG.Recipes.Single(r => r.Key == "extract_minerals");
            var ice = CATALOG.Recipes.Single(r => r.Key == "extract_ice");
            int first = LineSlot(system.Stations[0]);
            int next = first + ExpectedOreLines;
            int spare = next + ExpectedIceLines;
            for (int i = first; i < next; i++)
                Check(StationIndustry.TryAssignMine(system, 0, i, ore, OreDeposit), "Не заняты обе линии минералов");
            Check(!StationIndustry.TryAssignMine(system, 0, next, ore, OreDeposit), "Третья линия при 22 %");
            for (int i = next; i < spare; i++)
                Check(StationIndustry.TryAssignMine(system, 0, i, ice, IceDeposit), "Не заняты шесть линий льда");

            // Загрузка сохраняет занятость. Неудачная замена оставляет прежнюю привязку.
            system = Reload(system, 1);
            Check(StationIndustry.TryAssignMine(system, 0, first, ore, OreDeposit) &&
                !StationIndustry.TryAssignMine(system, 0, first, ice, IceDeposit) &&
                Line(system.Stations[0], first).DepositId == OreDeposit &&
                !StationIndustry.TryAssignMine(system, 0, spare, ore, OreDeposit) &&
                !StationIndustry.TryAssignMine(system, 0, spare, ice, IceDeposit), "Пределы после загрузки и отказа");
            var parts = system.Stations[0].Modules.ToArray();
            parts[spare] = modules[first]; // Чужое готовое назначение нельзя внести переоснащением.
            Check(!TryRefit(ref system, 0, parts), "Превышен предел через переоснащение");
            parts[spare] = Mine(ECargoType.Solid);
            parts[first] = Mine(ECargoType.Solid);
            Check(TryRefit(ref system, 0, parts) && StationIndustry.TryAssignMine(system, 0, next, ore, OreDeposit) &&
                StationIndustry.TryAssignMine(system, 0, spare, ice, IceDeposit), "Освобождение места при смене ресурса");
        }

        private static void VerifyParallelExtraction()
        {
            var modules = Enumerable.Range(0, MineCount).Select(_ => Mine(ECargoType.Solid))
                .Prepend(Store(ECargoType.Solid, MineCapacity)).ToArray();
            var system = new StarSys
            {
                Stations = new[] { Port(1, false, modules) },
                PlanetSysArr = new[] { new PlanetSys { Planet = new Planet { ResourceDeposits = new[]
                    { new ResourceDeposit { ResourceId = Ore.Id, DepositId = OreDeposit, ResourcePurity = MinePurity, Abundance = ParallelAbundance } } } } }
            };
            var recipe = TestRecipe(new Recipe { Type = ERecipeType.Extraction, CycleTurns = 1,
                Outputs = new[] { new ItemStack(Ore, MineOutput) } });
            Check(StationIndustry.TryBind(system, 0, 0), "Орбита для добычи");
            var station = system.Stations[0];
            for (int i = 0; i < station.Modules.Length; i++)
                if (station.Modules[i].Data is IndustryModuleData)
                    Check(StationIndustry.TryAssignMine(system, 0, i, recipe, OreDeposit), "Назначение руды");
            for (int t = 1; t <= MineTestTurns; t++)
            {
                StationTickService.TickTurn(system, t);
                Check(station.Cargo.GetAmount(Ore) == Math.Min(MineCapacity, t * ExpectedMineYield), "Пять линий на одном месторождении");
            }
            station.Cargo.Remove(Ore, ExpectedMineYield);
            StationTickService.TickTurn(system, MineTestTurns + 1);
            Check(station.Cargo.GetAmount(Ore) == MineCapacity, "Добыча не возобновилась");
        }

        // Вывозим только лёд. Порядок обхода модулей не должен влиять на распределение склада.
        private static void VerifySharedMine(bool iceFirst)
        {
            var station = Port(1, false, Store(ECargoType.Solid, SharedMineCapacity),
                Mine(ECargoType.Solid), Mine(ECargoType.Solid));
            var system = new StarSys
            {
                Stations = new[] { station },
                PlanetSysArr = new[] { new PlanetSys { Planet = new Planet { ResourceDeposits = new[]
                {
                    new ResourceDeposit { ResourceId = Ore.Id, DepositId = OreDeposit, ResourcePurity = 1f },
                    new ResourceDeposit { ResourceId = Ice.Id, DepositId = IceDeposit, ResourcePurity = 1f }
                } } } }
            };
            int first = LineSlot(station);
            int last = Array.FindLastIndex(station.Modules, m => m.Data is IndustryModuleData);
            int oreSlot = iceFirst ? last : first, iceSlot = iceFirst ? first : last;
            var ore = TestRecipe(new Recipe { Type = ERecipeType.Extraction, CycleTurns = ShortCycle,
                Outputs = new[] { new ItemStack(Ore, MineOutput) } });
            var ice = TestRecipe(new Recipe { Type = ERecipeType.Extraction, CycleTurns = ShortCycle,
                Outputs = new[] { new ItemStack(Ice, MineOutput) } });
            Check(StationIndustry.TryBind(system, 0, 0) &&
                StationIndustry.TryAssignMine(system, 0, oreSlot, ore, OreDeposit) &&
                StationIndustry.TryAssignMine(system, 0, iceSlot, ice, IceDeposit) &&
                station.Storage.Limit(Ore) == SharedMineCapacity / 2 && station.Storage.Limit(Ice) == SharedMineCapacity / 2,
                "Два ресурса не разделили склад поровну");
            int collected = 0;
            for (int turn = 1; turn <= CollectionTurns; turn++)
            {
                if (turn > 1)
                {
                    Check(station.Cargo.GetAmount(Ice) == MineOutput, $"Нет партии льда перед ходом {turn}");
                    station.Cargo.Remove(Ice, MineOutput);
                    collected += MineOutput;
                }
                StationTickService.TickTurn(system, turn);
                if (turn != CollectionTurns / 2) continue;
                system = Reload(system, turn);
                station = system.Stations[0];
                Check(!StationIndustry.TryAssignMine(system, 0, oreSlot, ice, IceDeposit), "Смена ресурса на линии NPC");
            }
            Check(collected == ExpectedCollected && station.Cargo.GetAmount(Ore) == SharedMineCapacity / 2 &&
                station.Cargo.GetAmount(Ice) == MineOutput && Line(station, oreSlot).DepositId == OreDeposit &&
                Line(station, iceSlot).DepositId == IceDeposit, $"Потеря назначения или груза (лёд первым — {iceFirst})");

            // Вторая линия продолжает выпуск при переполнении первой. Повторный расчёт того же хода
            // не удваивает простой, а при освобождении запаса вывоз немедленно становится не нужен.
            for (int i = 1; i <= NpcDispatchDelay; i++)
            {
                station.Storage.Remove(Ice, MineOutput);
                int prior = Line(station, oreSlot).BlockedTurns;
                StationTickService.TickTurn(system, CollectionTurns + i);
                StationTickService.TickTurn(system, CollectionTurns + i);
                Check(Line(station, oreSlot).BlockedTurns == prior + 1 && Line(station, iceSlot).BlockedTurns == 0,
                    "Простой одной линии изменил состояние другой");
            }
            ItemKey Blocked(int slot) => StationTickService.BlockedProduct(system, station,
                (IndustryModuleData)station.Modules[slot].Data, Line(station, slot));
            Check(Blocked(oreSlot) == Ore && Blocked(iceSlot).IsEmpty, "Выбран неверный продукт шахты");
            station.Storage.Remove(Ore, MineOutput);
            Check(Blocked(oreSlot).IsEmpty, "После снятия груза шахта продолжает вывоз");
        }

        internal static int LineSlot(Station station) =>
            Array.FindIndex(station.Modules, m => m.Data is IndustryModuleData);

        internal static void StockMine(in StarSys system, int index)
        {
            var mine = system.Stations[index];
            StationTickService.InitializeExtraction(system, mine, LineSlot(mine), IndustrySampleTurns, 0);
        }

        internal static PlanetSys MiningSite() => new()
        {
            Planet = new Planet { ResourceDeposits = new[] { new ResourceDeposit
                { DepositId = OreDeposit, ResourceId = Ore.Id, ResourcePurity = OrePurity,
                    Availability = 0f, Abundance = PlanetAbundance } } },
            Moons = new[] { new Moon { ResourceDeposits = new[] { new ResourceDeposit
                { DepositId = IceDeposit, ResourceId = Ice.Id, ResourcePurity = IcePurity,
                    Availability = DifficultDepositAvailability, Abundance = MoonAbundance } } } }
        };

        // Доступность 0 % на планете и 10 % на луне не мешает назначению и добыче после загрузки.
        private static void VerifyMiningAccess()
        {
            var system = new StarSys
            {
                PlanetSysArr = new[] { MiningSite() },
                Stations = new[] { Port(1, true, Module(Storage), Mine(ECargoType.Solid)),
                    Port(2, true, Module(Storage), Mine(ECargoType.Solid)) }
            };
            var ports = system.Stations;
            var owner = ports[PlanetStation].Owner;
            ports[MoonStation].Owner = owner;
            int oreSlot = LineSlot(ports[PlanetStation]);
            int iceSlot = LineSlot(ports[MoonStation]);
            var ore = CATALOG.Recipes.Single(r => r.Key == "extract_minerals");
            var ice = CATALOG.Recipes.Single(r => r.Key == "extract_ice");
            Check(StationIndustry.TryBind(system, PlanetStation, 0) && StationIndustry.TryBind(system, MoonStation, 0, 0),
                "Привязка станций к планете и луне");
            Check(!StationIndustry.TryAssignMine(system, PlanetStation, oreSlot, ice, OreDeposit) &&
                Line(ports[PlanetStation], oreSlot).DepositId == 0, "Назначена добыча отсутствующего ресурса");
            Check(StationIndustry.TryAssignMine(system, PlanetStation, oreSlot, ore, OreDeposit) &&
                StationIndustry.TryAssignMine(system, MoonStation, iceSlot, ice, IceDeposit),
                "Доступность не должна запрещать назначение линии игрока");

            StockMine(system, PlanetStation);
            StockMine(system, MoonStation);
            var next = ThinkerVerification.Step(new WorldSnapshot { Systems = new[] { system } }, local: 0);
            system = Reload(next.Systems[0], next.Turn);
            ports = system.Stations;
            Check(ports[PlanetStation].Owner?.FractionType == EFractionTypes.Player &&
                ports[PlanetStation].Owner == ports[MoonStation].Owner &&
                system.PlanetSysArr[0].Planet.ResourceDeposits[0].Abundance == PlanetAbundance &&
                system.PlanetSysArr[0].Moons[0].ResourceDeposits[0].Abundance == MoonAbundance &&
                system.PlanetSysArr[0].Moons[0].ResourceDeposits[0].Availability == DifficultDepositAvailability,
                "После загрузки потерян владелец станций или доступность месторождения");
            int turn = next.Turn;
            Advance(system, ref turn, ExtractionCycles * ore.CycleTurns - turn);
            Check(ports[PlanetStation].Cargo.GetAmount(Ore) == InitialOreYield &&
                ports[MoonStation].Cargo.GetAmount(Ice) == InitialIceYield,
                "После загрузки остановилась добыча на труднодоступных месторождениях");
        }

        private static void VerifyChain()
        {
            var system = new StarSys
            {
                PlanetSysArr = new[] { MiningSite() },
                Stations = new[] { Port(1, true, Module(Storage), Module(EStationModuleType.Trade), Mine(ECargoType.Solid)),
                    Port(2, false, Module(Storage), Module(EStationModuleType.Trade), Mine(ECargoType.Solid)),
                    Port(3, false, Module(Storage), Module(EStationModuleType.Trade), Module(EStationModuleType.Industry)), Port(4, false, Module(Storage), Module(EStationModuleType.Trade)) }
            };
            var ore = CATALOG.Recipes.Single(r => r.Key == "extract_minerals");
            var ice = CATALOG.Recipes.Single(r => r.Key == "extract_ice");
            var recipe = CATALOG.Recipes.Single(r => r.Key == "manufacture_ceramics");
            Check(StationIndustry.TryBind(system, PlanetStation, 0) && !StationIndustry.TryBind(system, MoonStation, 0) &&
                StationIndustry.TryBind(system, MoonStation, 0, 0), "Одна станция на орбите");
            int oreSlot = LineSlot(system.Stations[PlanetStation]);
            int iceSlot = LineSlot(system.Stations[MoonStation]);
            // У обычной колонии isHome не установлен. Население соседнего тела добыче не мешает.
            ref var body = ref system.PlanetSysArr[0];
            body.Planet.Population = SettlementRules.MinimumColonyPopulation;
            Check(!StationIndustry.TryAssignMine(system, PlanetStation, oreSlot, ore, OreDeposit), "Шахта на заселённой планете");
            body.Planet.Population = 0;
            body.Moons[0].Population = SettlementRules.MinimumColonyPopulation;
            Check(!StationIndustry.TryAssignMine(system, MoonStation, iceSlot, ice, IceDeposit) &&
                StationIndustry.TryAssignMine(system, PlanetStation, oreSlot, ore, OreDeposit),
                "Обитаемая луна влияет на добычу с планеты");
            body.Moons[0].Population = 0;
            var plant = system.Stations[Factory];
            Check(StationIndustry.TryAssignMine(system, PlanetStation, oreSlot, ore, OreDeposit) &&
                StationIndustry.TryAssignMine(system, MoonStation, iceSlot, ice, IceDeposit) &&
                StationIndustry.TryAssignRecipe(plant, LineSlot(plant), recipe), "Назначение линий");
            StockMine(system, PlanetStation);
            StockMine(system, MoonStation);

            int turn = 0;
            Advance(system, ref turn, ore.CycleTurns + 1); // сохраняем посреди второго цикла
            system = Reload(system, turn);
            var ports = system.Stations;
            Check(ports[PlanetStation].PlanetIndex == 0 && ports[PlanetStation].MoonIndex == null &&
                ports[MoonStation].MoonIndex == 0 && StationIndustry.TryAssignMine(system, MoonStation, iceSlot, ice, IceDeposit),
                "Орбита и ранее заданный рецепт после загрузки");
            int remaining = ExtractionCycles * ore.CycleTurns - turn;
            Advance(system, ref turn, remaining);
            Check(ports[PlanetStation].Cargo.GetAmount(Ore) == InitialOreYield &&
                ports[MoonStation].Cargo.GetAmount(Ice) == InitialIceYield, "Чистота и дробный выход");

            // Перевозку пока выполняет тест. Выпуск партии проходит через обычный расчёт N → N+1.
            var world = new WorldSnapshot { Turn = turn, Systems = new[] { system } };
            int orePerBatch = recipe.Inputs.Single(i => i.Key == Ore).Quantity;
            int icePerBatch = recipe.Inputs.Single(i => i.Key == Ice).Quantity;
            for (int batch = 1; batch <= SupplyBatches; batch++)
            {
                Transfer(ports[PlanetStation], ports[Factory], Ore, orePerBatch);
                Transfer(ports[MoonStation], ports[Factory], Ice, icePerBatch);
                for (int step = 0; step < recipe.CycleTurns; step++)
                {
                    var before = ports[Factory].Cargo;
                    world = ThinkerVerification.Step(world, local: 0);
                    ports = world.Systems[0].Stations;
                    Check(before.GetAmount(Ore) == orePerBatch && before.GetAmount(Ice) == icePerBatch &&
                        before.GetAmount(Ceramic) == 0, $"Расчёт изменил предыдущий снимок на ходу {world.Turn}");
                }
                Transfer(ports[Factory], ports[Buyer], Ceramic, CeramicBatchOutput);
                Check(ports[Factory].Cargo.Used == 0 && ports[Buyer].Cargo.GetAmount(Ceramic) == batch * CeramicBatchOutput,
                    $"Неверный выпуск керамики на ходу {world.Turn}");
            }
            Check(ports[PlanetStation].Cargo.GetAmount(Ore) == RemainingOre &&
                ports[MoonStation].Cargo.GetAmount(Ice) == RemainingIce,
                "Неверные остатки минералов и льда после трёх поставок");
        }

        private static void Transfer(Station source, Station destination, ItemKey key, int amount)
        {
            Check(source.Cargo.GetAmount(key) >= amount && destination.Cargo.CanAdd(key, amount), "Нет груза или места");
            source.Cargo.Remove(key, amount);
            destination.Cargo.Add(key, amount);
        }

        // Настоящий файл формата 10 содержит две шахты и фабрику на четвёртом ходу.
        private static void VerifyLegacyRecipes()
        {
            var state = new GameStateService();
            using var calc = new TurnCalculation();
            var controller = new TurnController(state, calc);
            using var file = File.OpenRead(Path.Combine(UnityEngine.Application.dataPath,
                VerificationConsts.SaveFixtures, "StationV10.bytes"));
            controller.Load(file);
            var system = state.Current.Systems[0];
            var ports = system.Stations;
            bool Uses(int station, string key)
            {
                var data = (IndustryModuleData)ports[station].Modules[LineSlot(ports[station])].Data;
                var recipe = CATALOG.Recipes.Single(r => r.Key == key);
                return data.RecipeId == recipe.Id && ReferenceEquals(data.Recipe, recipe);
            }
            Check(file.Position == file.Length && Uses(PlanetStation, "extract_minerals") &&
                Uses(MoonStation, "extract_ice") && Uses(Factory, "manufacture_ceramics"),
                "Старые линии не привязаны к каталогу");
            int turn = state.CurrentTurnNumber;
            Check(system.PlanetSysArr[0].Planet.ResourceDeposits[0].Abundance == ExpectedOldAbundance &&
                system.PlanetSysArr[0].Moons[0].ResourceDeposits[0].Abundance == ExpectedOldAbundance,
                "Неверная распространённость у месторождения прежней партии");
            Check(ports[PlanetStation].Cargo.GetAmount(Ore) == LegacyOreStock &&
                ports[MoonStation].Cargo.GetAmount(Ice) == LegacyIceStock, "Загрузка изменила накопленные товары");
            // Старая партия не содержит материалов нового рецепта. Подвозим их после проверки загрузки.
            foreach (int index in new[] { PlanetStation, MoonStation })
            {
                var port = ports[index];
                var module = port.Modules[LineSlot(port)];
                var recipe = ((IndustryModuleData)module.Data).Recipe;
                var line = (IndustryModuleState)module.State;
                var deposit = StationIndustry.Deposit(system, port, line.DepositId, line.ResourceId).Value;
                for (int i = 0; i < recipe.Inputs.Length; i++)
                {
                    int amount = ProductionStoragePlan.Input(recipe, i, 1, recipe.Outputs[0].Quantity, deposit.Availability);
                    port.Cargo.Add(recipe.Inputs[i].Key, amount);
                }
            }
            Advance(system, ref turn, MineTestTurns - turn);
            int ore = ports[PlanetStation].Cargo.GetAmount(Ore), ice = ports[MoonStation].Cargo.GetAmount(Ice);
            Check(ore == LegacyOreAfterCycle && ice == LegacyIceAfterCycle,
                $"Прогресс добычи из формата 10. Минералы {ore}, лёд {ice}");
        }

        // Между записью и чтением меняем вход, длительность и выход в отдельном проверочном каталоге.
        private static void VerifyRecipeArchive()
        {
            var original = BatchRecipe(BatchTurns);
            original.Description = "recipe_description_must_stay_in_catalog";
            var station = Port(1, true, Module(EStationModuleType.Industry), Module(Storage));
            int slot = LineSlot(station);
            Check(StationIndustry.TryAssignRecipe(station, slot, original), "Подготовка смены каталога");
            station.Cargo.Add(Ore, BatchOre);
            station.Cargo.Add(Ice, BatchIce);
            var system = new StarSys { Stations = new[] { station } };
            int turn = 0;
            Advance(system, ref turn, TurnsBeforeInterruption);
            var world = new WorldSnapshot { Systems = new[] { system }, Turn = turn };
            var updated = new Recipe { Id = original.Id, Type = original.Type, CycleTurns = ShortCycle,
                Inputs = new[] { new ItemStack(Other, FactoryInput) }, Outputs = new[] { new ItemStack(Ceramic, FactoryOutput) } };
            var loaded = Reload(world, stream =>
            {
                Check(!System.Text.Encoding.UTF8.GetString(stream.ToArray()).Contains(original.Description),
                    "В файл попало описание рецепта");
                _index[original.Id] = updated;
            });
            system = loaded.Systems[0];
            station = system.Stations[0];
            var data = (IndustryModuleData)station.Modules[slot].Data;
            Check(ReferenceEquals(data.Recipe, updated) && data.RecipeId == original.Id &&
                Line(station, slot).ProductionProgressTurns == TurnsBeforeInterruption &&
                station.Storage.Limit(Other) < station.Storage.CapacityFor(ECargoType.Solid),
                "При изменении рецепта потеряны назначение, прогресс или место для нового сырья");
            Advance(system, ref turn, 1);
            Check(station.Cargo.GetAmount(Ceramic) == 0, "Выпуск без нового сырья");
            station.Cargo.Add(Other, FactoryInput);
            Advance(system, ref turn, 1);
            Check(station.Cargo.GetAmount(Ceramic) == FactoryOutput && station.Cargo.GetAmount(Other) == 0 &&
                station.Cargo.GetAmount(Ore) == BatchOre && station.Cargo.GetAmount(Ice) == BatchIce,
                "Сокращённый цикл не завершён или потеряно прежнее сырьё");

            station.Cargo.Add(Other, FactoryInput);
            loaded.Turn = turn;
            var missing = Reload(loaded, _ => _index.Remove(updated.Id)).Systems[0];
            Advance(missing, ref turn, 1);
            var idle = missing.Stations[0];
            var line = (IndustryModuleData)idle.Modules[slot].Data;
            Check(line.RecipeId == updated.Id && line.Recipe == null && idle.Cargo.GetAmount(Other) == FactoryInput &&
                idle.Cargo.GetAmount(Ceramic) == FactoryOutput, "Неизвестный рецепт заменён или списал материалы");
        }

        private static StarSys Reload(StarSys system, int turn) =>
            Reload(new WorldSnapshot { Systems = new[] { system }, Turn = turn }).Systems[0];

        internal static WorldSnapshot Reload(WorldSnapshot world, Action<MemoryStream> beforeLoad = null)
        {
            using var calc = new TurnCalculation(patrolOnly: true);
            var state = new GameStateService();
            var controller = new TurnController(state, calc, 1, world);
            Check(SpinWait.SpinUntil(() => { controller.Tick(0); return controller.CanSave; }, TimeSpan.FromSeconds(VerificationConsts.TimeoutSeconds)),
                "Нет готового следующего хода");
            using var stream = new MemoryStream();
            controller.Save(stream);
            beforeLoad?.Invoke(stream);
            stream.Position = 0;
            controller.Load(stream);
            return state.Current;
        }
    }
}
