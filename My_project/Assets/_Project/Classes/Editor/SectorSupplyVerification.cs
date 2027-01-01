using System;
using System.Collections.Generic;
using System.Linq;
using _Project.CONST;
using _Project.DataAccess;
using _Project.Items;
using _Project.Scripts.Galaxy.Data;
using _Project.Scripts.Galaxy.Generation;
using _Project.Scripts.Simulation;
using _Project.Scripts.Stations;
using _Project.Scripts.Thinker;
using UnityEngine;
using static _Project.Scripts.Const.StationVerificationConsts;
using static _Project.Scripts.Const.VerificationConsts;
using static _Project.Scripts.Editor.StationVerification;

namespace _Project.Scripts.Editor
{
    // Изолированный прогон ручного сектора. Снабженцы, полёты, сделки и выпуск проходят через Думатель.
    public static class SectorSupplyVerification
    {
        public static void Run()
        {
            RunScenarios(false);
        }

        public static void RunChain()
        {
            RunScenarios(true);
        }

        private static void RunScenarios(bool chain)
        {
            var args = Environment.GetCommandLineArgs();
            int parameter = Array.IndexOf(args, "-factoryModulesPerShip");
            if (parameter < 0 || parameter + 1 >= args.Length || !int.TryParse(args[parameter + 1], out int quota) || quota <= 0)
                throw new ArgumentException("Для проверки снабжения нужна квота заводов из Jobs");
            CatalogPreloader.PreloadAll(forceReload: true);
            StarNameCatalog.Initialize();
            var galaxy = GalaxyCreator.CreateWithSectorReplacement();
            // Оставляем внутренние переходы и реальные координаты. Исходные станции только читаем.
            var indices = Enumerable.Range(0, galaxy.Length).Where(i => galaxy[i].OwnerFrac?.Id == FreeholdsId).ToArray();
            Check(indices.Length == FreeholdsSystems, "Состав сектора для проверки поставок");
            var systems = indices.Select(i => galaxy[i]).ToArray();
            for (int i = 0; i < systems.Length; i++)
                systems[i].links = systems[i].links.Select(n => Array.IndexOf(indices, n)).Where(n => n >= 0).ToArray();

            if (Array.IndexOf(args, "-halfStock") >= 0) FillHalf(systems);
            var initial = new WorldSnapshot { Systems = systems };
            var order = FinalDemand();
            if (chain)
            {
                // Сравниваем снабжение раздельных предприятий при двух нормах флота и без вывоза.
                foreach (int norm in new[] { quota, SupplyLinesPerTransport }.Distinct())
                {
                    Observe(initial, order, norm, skipMines: true, trace: new SectorSupplyTrace());
                    Observe(initial, null, norm, trace: new SectorSupplyTrace());
                }
                Debug.Log("SUPPLY_CHAIN_PASS");
                return;
            }
            Observe(initial, null, quota);
            Observe(initial, order, quota);
            Observe(initial, order, quota, loss: true);
            if (quota != SupplyLinesPerTransport) Observe(initial, order, SupplyLinesPerTransport);
            // Проверяем, не создаёт ли покупатель раннюю нехватку, скупая стартовые запасы шахт.
            Observe(initial, order, quota, skipMines: true);
            if (quota != SupplyLinesPerTransport) Observe(initial, order, SupplyLinesPerTransport, skipMines: true);
            Observe(WithoutCapitalTextileFactory(initial), order, quota, mode: "missingFactory");
            Debug.Log("SUPPLY_VERIFICATION_PASS");
        }

        // Меняем только старт опыта, до первого производственного хода и назначения рейсов.
        private static void FillHalf(StarSys[] systems)
        {
            int stations = 0, positions = 0;
            long total = 0;
            foreach (var system in systems)
            {
                foreach (var port in system.Stations)
                {
                    var storage = port.Storage;
                    if (storage == null || storage.AssignedGoods.Count == 0) continue;
                    stations++;
                    foreach (var key in storage.AssignedGoods)
                    {
                        int extra = storage.GetAmount(key) - storage.Limit(key) / 2;
                        if (extra > 0) storage.Remove(key, extra);
                    }
                    foreach (var key in storage.AssignedGoods)
                    {
                        int half = storage.Limit(key) / 2;
                        int missing = half - storage.GetAmount(key);
                        if (missing > 0) storage.Add(key, missing);
                        Check(storage.GetAmount(key) == half, "Не удалось заполнить склад наполовину");
                        positions++;
                        total += half;
                    }
                }
                StationTradePlanner.Refresh(system);
            }
            Check(positions > 0, "Нет складов для проверки");
            Debug.Log($"SUPPLY_HALF stations={stations} positions={positions} stock={total}");
        }

        // Покупателю нужны только компоненты корпусов, заводское оснащение и входы мгновенной сборки.
        private static Dictionary<ItemKey, long> FinalDemand()
        {
            var demand = new Dictionary<ItemKey, long>();
            var order = ProductionCatalogVerification.CalculateOrder(0, null, demand);
            var result = new Dictionary<ItemKey, long>();
            foreach (var recipe in order.batches.Keys)
            {
                var key = recipe.Outputs.Single().Key;
                long internalUse = order.batches.Sum(b => b.Value * b.Key.Inputs.Where(p => p.Key == key).Sum(p => p.Quantity));
                if (demand[key] > internalUse) result.Add(key, demand[key] - internalUse);
            }
            return result;
        }

        // До появления заказов верфей моделируем только вывоз готовых товаров. Дефицит переносим дальше.
        private static void Collect(StarSys[] systems, Dictionary<ItemKey, long> backlog, bool skipMines, SectorSupplyTrace trace)
        {
            foreach (var system in systems)
            {
                foreach (var port in system.Stations)
                {
                    if (skipMines && port.Modules.Any(m => m.Data is IndustryModuleData line && line.MiningCategory.HasValue))
                        continue;
                    if (StationTradePlanner.MarketFor(port) is not { } market) continue;
                    foreach (var (key, offer) in market.OrdersSell)
                    {
                        if (!backlog.TryGetValue(key, out long need) || need == 0) continue;
                        int amount = (int)Math.Min(need, offer.Amount);
                        Check(port.Storage.GetAmount(key) >= amount, "Продажа сверх остатка при вывозе");
                        port.Storage.Remove(key, amount);
                        trace?.Collect(port.Uid.Id, key, amount);
                        backlog[key] -= amount;
                    }
                }
                StationTradePlanner.Refresh(system);
            }
        }

        // Корабли только у промышленных станций. Число и характеристики заданы исключительно для опыта.
        private static int AddTransports(StarSys[] systems, int quota)
        {
            int count = 0;
            foreach (var system in systems)
            foreach (var port in system.Stations)
            {
                var lines = port.Modules.Select(m => m.Data).OfType<IndustryModuleData>().Where(l => l.Recipe != null);
                // Для шахт нормы в Jobs пока нет. Их флот одинаков во всех вариантах.
                int mines = lines.Count(l => l.MiningCategory.HasValue);
                int factories = lines.Count(l => !l.MiningCategory.HasValue);
                int ships = (mines + SupplyLinesPerTransport - 1) / SupplyLinesPerTransport +
                    (factories + quota - 1) / quota;
                for (int i = 0; i < ships; i++)
                {
                    var ship = ThinkerVerification.Transport(++count, port.Owner);
                    ship.Cargo.Capacity = FreighterHold;
                    ship.Stats.WarpSpeed = SupplyTripWarpSpeed;
                    ship.Position = port.Position;
                    ship.Work = new ShipWork { SupervisorId = port.Uid.Id, Behavior = EShipBehavior.Supply };
                    port.Modules.Select(m => m.State).OfType<DockModuleState>().Single().DockedShips.Add(ship);
                }
            }
            return count;
        }

        // Прекращаем выпуск у одного поставщика. Остатки, его корабли и остальные линии сохраняются.
        private static void StopTextileLine(StarSys[] systems)
        {
            foreach (var system in systems)
            foreach (var port in system.Stations)
            foreach (var module in port.Modules)
            {
                if (module.Data is not IndustryModuleData line || line.Recipe?.Outputs[0].Key != Goods("textiles")) continue;
                module.Data = new IndustryModuleData();
                StationTradePlanner.Refresh(system);
                Debug.Log($"SUPPLY_LOSS system={system.Name} station={port.Uid.Id}");
                return;
            }
            throw new InvalidOperationException("Не найден поставщик текстиля");
        }

        // Отдельная проба до первого хода. Вместе с заводом исключаем все его линии, склады и флот.
        private static WorldSnapshot WithoutCapitalTextileFactory(WorldSnapshot initial)
        {
            var systems = (StarSys[])initial.Systems.Clone();
            ref var capital = ref systems[Array.FindIndex(systems, system => system.isHome)];
            var textile = Goods("textiles");
            var factory = capital.Stations.Single(port => port.Modules.Any(m =>
                m.Data is IndustryModuleData line && line.Recipe?.Outputs[0].Key == textile));
            capital.Stations = capital.Stations.Where(port => port.Uid.Id != factory.Uid.Id).ToArray();
            Debug.Log($"SUPPLY_MISSING_FACTORY system={capital.Name} station={factory.Uid.Id}");
            return new WorldSnapshot { Systems = systems };
        }

        private static void Observe(WorldSnapshot initial, Dictionary<ItemKey, long> order, int quota,
            bool loss = false, bool skipMines = false, SectorSupplyTrace trace = null, string mode = null)
        {
            // Первый ход создаёт независимый снимок и стартовые заявки, затем добавляем транспорт в доки.
            var world = ThinkerVerification.Step(initial, -1);
            var buffer = new WorldSnapshot();
            var playback = new ShipTurnPlayback();
            int fleet = AddTransports(world.Systems, quota);
            trace?.Prepare(world);
            var backlog = new Dictionary<ItemKey, long>();
            mode ??= loss ? "loss" : order == null ? "idle" : skipMines ? "factories" : "orders";
            var report = new SectorSupplyReport(trace);
            for (int period = 1; period <= SupplyPeriods; period++)
            {
                if (loss && period == 2) StopTextileLine(world.Systems);
                if (order != null)
                    foreach (var (key, n) in order)
                    {
                        backlog.TryGetValue(key, out long previous);
                        backlog[key] = previous + n;
                    }

                while (world.Turn < period * IndustryTradeConstants.InitialMineInputTurns)
                {
                    var next = ThinkerVerification.Step(world, -1, buffer, playback);
                    report.Measure(world, next, fleet);
                    buffer = world;
                    world = next;
                    if (order != null) Collect(world.Systems, backlog, skipMines, trace);
                    trace?.VerifyStocks(world);
                }
                report.Finish(mode, period, quota, fleet, backlog);
            }
        }
    }
}
