using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using _Project.DataAccess;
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
        private static ItemKey Goods(string key) => new(EItemType.Item, CATALOG.Items.Single(x => x.Key == key).Id);
        private static ItemKey Ore => Goods("minerals");
        private static ItemKey Ice => Goods("ice");
        private static ItemKey Ceramic => Goods("ceramics");
        private static ItemKey Other => Goods("inorganic_carbon");

        public static void Run()
        {
            CatalogPreloader.PreloadAll(forceReload: true);
            VerifyFrame();
            VerifyStorage();
            VerifyProduction(false);
            VerifyProduction(true);
            VerifyCapacity();
            VerifyParallelExtraction();
            VerifyChain();
            UnityEngine.Debug.Log("STATION_VERIFICATION_PASS");
        }

        private static void Check(bool ok, string error)
        {
            if (!ok) throw new InvalidOperationException(error);
        }

        private static Station Port(int id, bool player, params StationModule[] extra)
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

        private static void VerifyStorage()
        {
            var liquid = Goods("hydrocarbons");
            var gas = Goods("atmospheric_gases");
            var market = Module(EStationModuleType.Trade);
            ((TradeModuleData)market.Data).Resale = new[] { Ore, Ice, Other, Ore };
            var sys = new StarSys { Stations = new[] { Port(1, true, market, Store(ECargoType.Solid, MainStorage),
                Store(ECargoType.Solid, ExtraStorage), Store(ECargoType.Liquid, LiquidStorage)) } };
            var station = sys.Stations[0];
            var storage = station.Storage;
            Check(storage.Limit(Ore) == 1000 && storage.CanAdd(liquid, LiquidStorage) && !storage.CanAdd(gas, 1), "Категории хранения");
            Check(station.SetShares(ECargoType.Solid, new Dictionary<ItemKey, double>
                { [Ore] = OreShare, [Ice] = IceShare, [Other] = CarbonShare }), "Пропорции склада");
            storage.Add(Ore, OreStock);
            storage.Add(Ice, IceStock);
            storage.Add(Other, CarbonStock);
            var parts = (StationModule[])station.Modules.Clone();
            int trade = Array.IndexOf(parts, market);
            int secondStore = Array.FindLastIndex(parts, m => m.Data is StorageModuleData { Category: ECargoType.Solid });
            parts[trade] = Module(EStationModuleType.Trade);
            ((TradeModuleData)parts[trade].Data).Resale = new[] { Ore, Ice, Other, Ceramic };
            Check(TryRefit(ref sys, 0, parts) && storage.Limit(Ore) == 1125 && storage.Limit(Ice) == 675 &&
                storage.Limit(Other) == 450 && storage.Limit(Ceramic) == 750, "Добавление товара");
            storage.Add(Ceramic, CeramicStock);
            parts[trade] = market;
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

        private static void VerifyProduction(bool player)
        {
            var station = Port(1, player, Module(EStationModuleType.Industry), Module(EStationModuleType.Industry), Module(Storage));
            var system = new StarSys { Stations = new[] { station } };
            int first = LineSlot(station);
            int second = Array.FindLastIndex(station.Modules, m => m.Data is IndustryModuleData);
            var recipe = new Recipe { Type = ERecipeType.Manufacturing, CycleTurns = BatchTurns,
                Inputs = new[] { new ItemStack(Ore, BatchOre), new ItemStack(Ice, BatchIce) },
                Outputs = new[] { new ItemStack(Ceramic, 1) } };
            Check(first != second && StationIndustry.TryAssignRecipe(station, first, recipe) &&
                StationIndustry.TryAssignRecipe(station, second, recipe), "Рецепт на двух линиях");

            int turn = 0;
            station.Cargo.Add(Ore, BatchOre - 1);
            station.Cargo.Add(Ice, BatchIce);
            int initialStock = station.Cargo.Used;
            Advance(system, ref turn, ShortageTurns);
            Check(Line(station, first).ProductionProgressTurns == 0 && station.Cargo.Used == initialStock,
                "Простой засчитан в цикл");
            station.Cargo.Add(Ore, 1);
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
            Check(StationIndustry.TryAssignRecipe(station, first, CATALOG.Recipes.Single(r => r.Key == "manufacture_ceramics"))
                && Line(station, first).ProductionProgressTurns == 0, "Смена рецепта");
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
            var recipe = new Recipe { Type = ERecipeType.Manufacturing, CycleTurns = FactoryCycle,
                Inputs = new[] { new ItemStack(Ore, FactoryInput) }, Outputs = new[] { new ItemStack(Ceramic, FactoryOutput) } };
            Check(StationIndustry.TryAssignRecipe(station, slot, recipe), "Рецепт керамики");
            station.Cargo.Add(Ore, FactoryOre);
            station.Cargo.Add(Other, FactoryOther);
            int turn = 0;
            Advance(system, ref turn, BlockedTurns);
            Check(station.Cargo.Used == FactoryOre + FactoryOther && Line(station, slot).ProductionProgressTurns == FactoryCycle,
                "Партия без места");
            int missingSpace = station.Cargo.Used + FactoryOutput - FactoryInput - FactoryCapacity;
            station.Cargo.Remove(Other, missingSpace);
            StationTickService.TickTurn(system, ++turn);
            Check(station.Cargo.GetAmount(Ore) == 160 && station.Cargo.GetAmount(Ceramic) == 100 &&
                Line(station, slot).ProductionProgressTurns == 0, "Обмен сырья на продукцию");

            // Списание твёрдого сырья не освобождает место для жидкой продукции.
            var liquid = Goods("industrial_chemicals");
            var mixed = new Recipe { Type = ERecipeType.Chemistry, CycleTurns = 1,
                Inputs = new[] { new ItemStack(Ore, FactoryInput) },
                Outputs = new[] { new ItemStack(Ceramic, MixedOutput), new ItemStack(liquid, MixedOutput) } };
            Check(StationIndustry.TryAssignRecipe(station, slot, mixed), "Смешанная партия");
            StationTickService.TickTurn(system, ++turn);
            Check(station.Cargo.GetAmount(Ore) == 160 && station.Cargo.GetAmount(Ceramic) == 100,
                "Частичный выпуск смешанной партии");
            Check(TryRefit(ref system, 0, station.Modules.Append(Store(ECargoType.Liquid, MixedOutput)).ToArray()), "Склад жидкостей");
            StationTickService.TickTurn(system, ++turn);
            Check(station.Cargo.GetAmount(Ore) == 120 && station.Cargo.GetAmount(Ceramic) == 110 &&
                station.Cargo.GetAmount(liquid) == 10, "Выпуск смешанной партии");
        }

        private static void VerifyParallelExtraction()
        {
            var modules = Enumerable.Range(0, MineCount).Select(_ => Mine(ECargoType.Solid))
                .Prepend(Store(ECargoType.Solid, MineCapacity)).ToArray();
            var system = new StarSys
            {
                Stations = new[] { Port(1, false, modules) },
                PlanetSysArr = new[] { new PlanetSys { Planet = new Planet { ResourceDeposits = new[]
                    { new ResourceDeposit { ResourceId = Ore.Id, DepositId = OreDeposit, ResourcePurity = MinePurity } } } } }
            };
            var recipe = new Recipe { Type = ERecipeType.Extraction, CycleTurns = 1,
                Outputs = new[] { new ItemStack(Ore, MineOutput) } };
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

        private static int LineSlot(Station station) =>
            Array.FindIndex(station.Modules, m => m.Data is IndustryModuleData);

        private static void VerifyChain()
        {
            var system = new StarSys
            {
                PlanetSysArr = new[] { new PlanetSys
                {
                    Planet = new Planet { ResourceDeposits = new[] { new ResourceDeposit
                        { DepositId = OreDeposit, ResourceId = Ore.Id, ResourcePurity = OrePurity, Availability = OreAvailability } } },
                    Moons = new[] { new Moon { ResourceDeposits = new[] { new ResourceDeposit
                        { DepositId = IceDeposit, ResourceId = Ice.Id, ResourcePurity = IcePurity } } } }
                } },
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
            var plant = system.Stations[Factory];
            Check(!StationIndustry.TryAssignMine(system, PlanetStation, oreSlot, ore, OreDeposit, a => a < LowerTechnology) &&
                StationIndustry.TryAssignMine(system, PlanetStation, oreSlot, ore, OreDeposit, a => a < HigherTechnology) &&
                StationIndustry.TryAssignMine(system, MoonStation, iceSlot, ice, IceDeposit) &&
                StationIndustry.TryAssignRecipe(plant, LineSlot(plant), recipe), "Назначение линий");

            int turn = 0;
            Advance(system, ref turn, ore.CycleTurns + 1); // сохраняем посреди второго цикла
            system = Reload(system, turn);
            var ports = system.Stations;
            Check(ports[PlanetStation].PlanetIndex == 0 && ports[PlanetStation].MoonIndex == null &&
                ports[MoonStation].MoonIndex == 0 && StationIndustry.TryAssignMine(system, MoonStation, iceSlot, ice, IceDeposit),
                "Орбита и ранее заданный рецепт после загрузки");
            int remaining = ExtractionCycles * ore.CycleTurns - turn;
            Advance(system, ref turn, remaining);
            Check(ports[PlanetStation].Cargo.Used == 5 && ports[MoonStation].Cargo.Used == 8, "Чистота и дробный выход");

            // Перевозка в этом примере выполняется только проверкой.
            Transfer(ports[PlanetStation], ports[Factory], Ore, recipe.Inputs.Single(i => i.Key == Ore).Quantity);
            Transfer(ports[MoonStation], ports[Factory], Ice, recipe.Inputs.Single(i => i.Key == Ice).Quantity);
            Advance(system, ref turn, recipe.CycleTurns);
            Transfer(ports[Factory], ports[Buyer], Ceramic, 1);
            Check(ports[Factory].Cargo.Used == 0 && ports[Buyer].Cargo.GetAmount(Ceramic) == 1, "Цепочка керамики");
        }

        private static void Transfer(Station source, Station destination, ItemKey key, int amount)
        {
            Check(source.Cargo.GetAmount(key) >= amount && destination.Cargo.CanAdd(key, amount), "Нет груза или места");
            source.Cargo.Remove(key, amount);
            destination.Cargo.Add(key, amount);
        }

        private static StarSys Reload(StarSys system, int turn)
        {
            using var calc = new TurnCalculation(patrolOnly: true);
            var state = new GameStateService();
            var controller = new TurnController(state, calc, 1, new WorldSnapshot { Systems = new[] { system }, Turn = turn });
            Check(SpinWait.SpinUntil(() => { controller.Tick(0); return controller.CanSave; }, TimeSpan.FromSeconds(VerificationConsts.TimeoutSeconds)),
                "Нет готового следующего хода");
            using var stream = new MemoryStream();
            controller.Save(stream);
            stream.Position = 0;
            controller.Load(stream);
            return state.Current.Systems[0];
        }
    }
}
