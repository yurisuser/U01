using System;
using System.Collections.Generic;
using System.Linq;
using _Project.CONST;
using _Project.DataAccess;
using _Project.Items;
using _Project.Scripts.Const;
using _Project.Scripts.Galaxy.Data;
using _Project.Scripts.Ships;
using _Project.Scripts.Simulation;
using _Project.Scripts.Stations;
using _Project.Scripts.Thinker;
using UnityEngine;
using static _Project.Scripts.Const.StationVerificationConsts;
using static _Project.Scripts.Editor.StationVerification;
using static _Project.Scripts.Editor.ThinkerVerification;
using static _Project.Scripts.Stations.EStationModuleType;
using static _Project.Scripts.Stations.StationFactory;

namespace _Project.Scripts.Editor
{
    // Решения о закупках и все перелёты выполняются штатным расчётом хода.
    internal static class SupplyVerification
    {
        public static void Run()
        {
            VerifySupplierChoice();
            VerifyChoiceAcrossGoods();
            VerifySplitOffers();
            VerifyProjectedSupply();
            VerifySupplyArea();
            VerifyDeliveryQueue();
            foreach (int local in new[] { 0, -1 })
            {
                VerifyNpcDemand(local);
                VerifySharedWarehouse(local, player: false);
                VerifySharedWarehouse(local, player: true);
                VerifyOutputDispatch(local);
                VerifyResourceProtection(local);
                VerifyMarketKnowledge(local);
                VerifyPurchaseForAnotherStation(local);
                VerifySaleAfterRefit(local, redirect: false);
                VerifySaleAfterRefit(local, redirect: true);
                VerifySaleAfterRefit(local, redirect: false, playerBuys: true);
                VerifyResidualSale(local);
                VerifyLostBuyer(local);
                VerifySharedDemand(local);
            }
            Debug.Log("SUPPLY_RESALE_PASS");
            VerifyArrivalPrice(ReducedPrice, ChainPlayerBudget);
            VerifyArrivalPrice(RaisedPrice, ChainPlayerBudget);
            VerifyArrivalPrice(RaisedPrice, DispatchPrice * SupplyHold);
            int price = 100 * EconomyConstants.CentsPerCredit;
            foreach (int balance in new[] { 0, price - 1, price * (SupplyHold - 1), price * SupplyHold })
                VerifyAffordablePurchase(balance, price);
            VerifyAffordablePurchase(price * (SupplyHold - 1), price, sameOwner: true);
            VerifyAffordableSupplier(price);
            foreach (bool player in new[] { true, false })
                foreach (int fleet in new[] { 1, 2 })
                    foreach (int local in new[] { 0, -1 })
                        VerifyFactorySupply(player, fleet, local);
            Debug.Log("SUPPLY_VERIFICATION_PASS");
        }

        private static TradeModuleState Market(Station station) => StationTradePlanner.MarketFor(station);
        private static DockModuleState Berth(Station station) =>
            station.Modules.Select(m => m.State).OfType<DockModuleState>().Single();

        private static ShipWork SupplyFor(Station home) =>
            new() { SupervisorId = home.Uid.Id, Behavior = EShipBehavior.Supply };

        // Рынок с заданными котировками без производства. Транспорт начинает в доке заказчика.
        private static WorldSnapshot MarketWorld(int limit, long budget, params int[] prices)
        {
            var home = Port(1, true, Module(Storage), Module(EStationModuleType.Trade));
            home.Owner.Money = budget;
            Market(home).OrdersBuy[Ore] = new OrderBy { Key = Ore, Amount = SupplyHold, Price = limit };
            var ship = Transport(VerificationConsts.PlayerShipId, home.Owner);
            ship.Cargo.Capacity = SupplyHold;
            ship.Work = SupplyFor(home);
            Berth(home).DockedShips.Add(ship);
            var stations = new Station[prices.Length + 1];
            stations[0] = home;
            for (int i = 0; i < prices.Length; i++)
            {
                var seller = Port(i + 2, false, Module(Storage), Module(EStationModuleType.Trade));
                seller.Position = Vector3.right;
                seller.Cargo.Add(Ore, SupplyHold);
                Market(seller).OrdersSell[Ore] = new OrderSell { Key = Ore, Amount = SupplyHold, Price = prices[i] };
                stations[i + 1] = seller;
            }
            return new WorldSnapshot { Systems = new[] { new StarSys { Stations = stations, State = new LocalSysRuntimeContext() } } };
        }

        // Внешний продавец и свои снабженцы уже в доке. Проверяем оба порядка жребия и пересчёт из N.
        private static void VerifyDeliveryQueue()
        {
            const int demand = VerificationConsts.QueueDemand;
            const int price = VerificationConsts.QueuePriceCents;
            foreach (int delivered in new[] { demand, VerificationConsts.SmallDelivery })
            {
                var source = MarketWorld(price, ChainPlayerBudget, CheapOffer);
                var home = source.Systems[0].Stations[0];
                int initial = home.Storage.FreeFor(Ore) - demand;
                home.Cargo.Add(Ore, initial);
                Market(home).OrdersBuy[Ore] = new OrderBy { Key = Ore, Amount = demand, Price = price };
                var dock = Berth(home).DockedShips;
                var own = dock.Single();
                own.Cargo.Capacity = demand;
                own.Cargo.Add(Ore, delivered);
                own.Work.Mission = RouteProgram.Start(ShipOrder.DeliverFromHold(home.Uid.Id, Ore, demand));
                var seller = Transport(FreeTraderId, source.Systems[0].Stations[1].Owner);
                seller.Cargo.Add(Ore, demand);
                seller.Work.Mission = RouteProgram.Start(new ShipOrder
                {
                    Type = EOrderType.Trade, DestinationId = home.Uid.Id, Goods = Ore, Amount = demand
                });
                dock.Add(seller);
                source.InitializeStationContacts();

                var target = new WorldSnapshot();
                foreach (int turn in new[] { 0, 1 })
                {
                    source.Turn = turn;
                    Verify(Step(source, 0, target), delivered);
                    dock.Reverse();
                    Verify(Step(source, -1, target), delivered);
                    Verify(Step(source, 0, target, manual: (own.Uid.Id, new ShipOrder { Type = EOrderType.Hold })), 0);
                }

                // У второго снабженца пустой трюм. Его отказ не блокирует встречную сделку.
                var empty = Transport(own.Uid.Id + 1, home.Owner);
                empty.Work = own.Work;
                dock.Add(empty);
                for (int turn = 0; turn < 4; turn++)
                {
                    source.Turn = turn;
                    Verify(Step(source, -1, target), delivered);
                    var failed = Berth(target.Systems[0].Stations[0]).DockedShips.Single(s => s.Uid.Id == empty.Uid.Id);
                    Check(failed.Work.Current.Command.Status == ECommandStatus.Failed, "Зачтена поставка из пустого трюма");
                }

                void Verify(WorldSnapshot result, int accepted)
                {
                    var port = result.Systems[0].Stations[0];
                    var ships = Berth(port).DockedShips;
                    var supplier = ships.Single(s => s.Uid.Id == own.Uid.Id);
                    var trader = ships.Single(s => s.Uid.Id == seller.Uid.Id);
                    var sale = trader.Work.Current.Command;
                    int bought = demand - accepted;
                    long total = (long)bought * price;
                    var delivery = supplier.Work.Current.Command;
                    Check(accepted == 0 ? delivery.Type == ECommandType.Hold :
                        delivery.Type == ECommandType.Unload && delivery.Status == ECommandStatus.Success,
                        "Результат своей разгрузки перезаписан или отмена не сработала");
                    Check(port.Cargo.GetAmount(Ore) == initial + demand && port.Owner.Money == ChainPlayerBudget - total &&
                        supplier.Cargo.GetAmount(Ore) == delivered - accepted && trader.Cargo.GetAmount(Ore) == demand - bought &&
                        result.Events.Count(e => e.Command == ECommandType.Unload) == (accepted > 0 ? 1 : 0) &&
                        result.Events.Count(e => e.Command == ECommandType.Sell) == (bought > 0 ? 1 : 0),
                        "Очередь нарушила приоритет разгрузки или повторила передачу груза");
                    Check(sale.Type == ECommandType.Sell && sale.Available == bought && sale.TradeAmount == bought &&
                        sale.TradeTotalCents == total && sale.Status == (bought > 0 ? ECommandStatus.Success : ECommandStatus.Failed),
                        "Внешняя продажа не учла фактически разгруженную партию");
                }
            }
            Debug.Log("HOME_DELIVERY_QUEUE_PASS");
        }

        // Своей станции нужны минералы, но в трюме ещё есть лёд. Обе станции могут покупать остаток.
        private static WorldSnapshot ResidualWorld(bool distantBuyers = false)
        {
            var world = MarketWorld(SupplierLimit, ChainPlayerBudget, CheapOffer, SupplierLimit);
            var ports = world.Systems[0].Stations;
            Berth(ports[0]).DockedShips.Single().Cargo.Add(Ice, SupplyHold);
            ports[1].Owner.Money = ports[2].Owner.Money = ChainPlayerBudget;
            if (distantBuyers)
                ports[1].Position = ports[2].Position = Vector3.right * (ThinkerConsts.DetectionRadius + DistantBuyerRange);
            world.InitializeStationContacts();
            return world;
        }

        private static void RequestIce(Station port, int price, int amount) =>
            Market(port).OrdersBuy[Ice] = new OrderBy { Key = Ice, Price = price, Amount = amount };

        private static Ship Supplier(WorldSnapshot world)
        {
            var system = world.Systems[0];
            return system.State.Ships.Concat(system.Stations.SelectMany(p => Berth(p).DockedShips)).Single();
        }

        // Дожидаемся результата команды. До освобождения трюма нельзя начинать новую закупку.
        private static WorldSnapshot AwaitTransfer(WorldSnapshot world, int local, ECommandType type, bool success)
        {
            for (int i = 0; i < SupplyObservationTurns; i++)
            {
                world = Step(world, local);
                var ship = Supplier(world);
                var command = ship.Work.Mission.Command;
                if (type != ECommandType.Buy)
                    Check(!world.Events.Any(e => e.Command == ECommandType.Buy), "Новая покупка при остатке на борту");
                if (command.Type != type || command.Status == ECommandStatus.Running) continue;
                Check(command.Status == (success ? ECommandStatus.Success : ECommandStatus.Failed),
                    $"Команда {type} завершилась со статусом {command.Status}. Причина {command.Reason}");
                return world;
            }
            throw new InvalidOperationException($"Снабженец не завершил {type}");
        }

        // Станция отправляет лёд первому покупателю. Игрок может перенаправить транспорт ко второму.
        private static void VerifySaleAfterRefit(int local, bool redirect, bool playerBuys = false)
        {
            var world = ResidualWorld();
            var ports = world.Systems[0].Stations;
            if (playerBuys) // У NPC баланс фиксирован. Проверяем списание на стороне покупателя-игрока.
            {
                (ports[0].Owner, ports[1].Owner) = (ports[1].Owner, ports[0].Owner);
                Supplier(world).Owner = ports[0].Owner;
            }
            RequestIce(ports[1], SupplierLimit, SupplyHold);
            RequestIce(ports[2], CheapOffer, SupplyHold);
            world = Step(world, local);
            var ship = world.Systems[0].State.Ships.Single();
            var order = ship.Work.Mission.Order;
            Check(order.Type == EOrderType.Trade && order.DestinationId == world.Systems[0].Stations[1].Uid.Id,
                "Станция не отправила снабженца к первому покупателю");
            int buyer = redirect ? 2 : 1;
            if (redirect)
            {
                order.DestinationId = world.Systems[0].Stations[buyer].Uid.Id;
                world = Step(world, local, manual: (ship.Uid.Id, order));
            }

            RemoveHomeMarket(world);
            world = AwaitTransfer(world, local, ECommandType.Dock, true);
            VerifySaleTurn(world, local, buyer, playerBuys, restored: false);

            // Второй исход из того же дока. Модуль вернулся между стыковкой и обменом.
            var modules = world.Systems[0].Stations[0].Modules.Append(Module(EStationModuleType.Trade)).ToArray();
            Check(TryRefit(ref world.Systems[0], 0, modules), "Восстановление модуля до продажи");
            VerifySaleTurn(world, local, buyer, playerBuys, restored: true);
        }

        private static void RemoveHomeMarket(WorldSnapshot world) // Действующий рейс сохраняется.
        {
            var modules = world.Systems[0].Stations[0].Modules.Where(m => m.Type != EStationModuleType.Trade).ToArray();
            Check(TryRefit(ref world.Systems[0], 0, modules), "Демонтаж торгового модуля в пути");
        }

        // Сверяем команду, трюм, склад и расчёты до и после повтора одного хода.
        private static void VerifySaleTurn(WorldSnapshot source, int local, int buyer, bool playerBuys, bool restored)
        {
            var target = new WorldSnapshot();
            using var calc = new TurnCalculation();
            calc.PrepareTurn(source, target, local, new ShipTurnPlayback());
            Finish(calc);
            CheckResult();
            calc.PrepareTurn(source, target, local, new ShipTurnPlayback());
            Finish(calc);
            CheckResult();
            if (restored && playerBuys) // Закрываем рынок после расчёта успешной продажи.
            {
                Check(StationTradePlanner.TrySetTradeSettings(source.Systems[0].Stations[buyer], false),
                    "Не удалось закрыть рынок покупателя");
                calc.PrepareTurn(source, target, local, new ShipTurnPlayback());
                Finish(calc);
                var revised = Supplier(target);
                var refused = revised.Work.Mission.Command;
                var buyerPort = target.Systems[0].Stations[buyer];
                Check(refused.Type == ECommandType.Sell && refused.Status == ECommandStatus.Failed &&
                    refused.TradeAmount == 0 && refused.TradeTotalCents == 0 && refused.Available == 0 &&
                    !string.IsNullOrEmpty(refused.Reason) && !target.Events.Any(e => e.Command == ECommandType.Sell) &&
                    revised.Cargo.GetAmount(Ice) == SupplyHold && buyerPort.Cargo.GetAmount(Ice) == 0 &&
                    buyerPort.Owner.Money == ChainPlayerBudget, "После пересчёта остались последствия отменённой продажи");
            }
            if (!restored)
            {
                var next = Supplier(Step(target, local));
                Check(next.Work.Failure == Supplier(target).Work.Mission.Command.Reason && next.Cargo.GetAmount(Ice) == SupplyHold,
                    "Не обработан отказ в продаже");
            }

            void CheckResult()
            {
                var ports = target.Systems[0].Stations;
                var ship = Berth(ports[buyer]).DockedShips.Single();
                var command = ship.Work.Mission.Command;
                int amount = restored ? SupplyHold : 0;
                long total = (long)amount * (buyer == 1 ? SupplierLimit : CheapOffer);
                Check(command.Type == ECommandType.Sell && command.TradeAmount == amount && command.TradeTotalCents == total &&
                    ship.Work.SupervisorId == ports[0].Uid.Id &&
                    ship.Cargo.GetAmount(Ice) == SupplyHold - amount && ports[buyer].Cargo.GetAmount(Ice) == amount &&
                    ports[0].Owner.Money == (playerBuys ? EconomyConstants.NpcInfiniteMoney : ChainPlayerBudget + total) &&
                    ports[buyer].Owner.Money == (playerBuys ? ChainPlayerBudget - total : EconomyConstants.NpcInfiniteMoney),
                    "Неверная передача груза или оплата после переоснащения станции");
                if (restored)
                    Check(command.Status == ECommandStatus.Success && target.Events.Single(e => e.Command == ECommandType.Sell).Value == amount,
                        "После восстановления модуля партия должна быть продана один раз");
                else
                    Check(command.Status == ECommandStatus.Failed && command.Reason == "У станции-заказчика нет торгового модуля" &&
                        Market(ports[buyer]).OrdersBuy[Ice].Amount == SupplyHold && !target.Events.Any(e => e.Command == ECommandType.Sell),
                        "Продажа без модуля своей станции должна завершиться отказом до обмена");
            }
        }

        // Прямой приказ доставить товар на другую станцию сохраняет подчинение при покупке.
        private static void VerifyPurchaseForAnotherStation(int local)
        {
            var world = MarketWorld(SupplierLimit, ChainPlayerBudget, CheapOffer, SupplierLimit);
            var ports = world.Systems[0].Stations;
            var order = ShipOrder.Deliver(ports[1].Uid.Id, ports[2].Uid.Id, Ore, SupplyHold);
            world = Step(world, local, manual: (Supplier(world).Uid.Id, order));
            RemoveHomeMarket(world);
            world = AwaitTransfer(world, local, ECommandType.Buy, false);
            ports = world.Systems[0].Stations;
            var ship = Berth(ports[1]).DockedShips.Single();
            Check(ship.Work.Mission.Command.Reason == "У станции-заказчика нет торгового модуля" &&
                ship.Work.Mission.Order.DestinationId == ports[2].Uid.Id && ship.Cargo.Used == 0 &&
                ports[1].Cargo.GetAmount(Ore) == SupplyHold && ports[0].Owner.Money == ChainPlayerBudget &&
                !world.Events.Any(e => e.Command == ECommandType.Buy), "Смена получателя позволила обойти запрет закупки");
        }

        private static void VerifyMarketKnowledge(int local)
        {
            // Сначала выбор ограничен известной станцией. Обнаружение меняет и цену, и размер партии.
            var world = ResidualWorld(distantBuyers: true);
            var ports = world.Systems[0].Stations;
            RequestIce(ports[1], CheapOffer, SupplyHold);
            RequestIce(ports[2], SupplierLimit, SupplyHold);
            ports[1].KnownToPlayer = true;
            Check(Supplier(Step(world, local)).Work.Mission.Order.DestinationId == ports[1].Uid.Id,
                "Станция продала остаток неизвестному покупателю");
            ports[2].KnownToPlayer = true;
            RequestIce(ports[2], ExpensiveOffer, PartialDemand);
            var order = Supplier(Step(world, local)).Work.Mission.Order;
            Check(order.DestinationId == ports[2].Uid.Id && order.Amount == PartialDemand,
                "Станция не увидела новые условия покупки без наблюдения");

            world = MarketWorld(SupplierLimit, ChainPlayerBudget, CheapOffer, SupplyNearPrice);
            ports = world.Systems[0].Stations;
            ports[1].Position = ports[2].Position = Vector3.right * (ThinkerConsts.DetectionRadius + DistantBuyerRange);
            ports[1].KnownToPlayer = ports[2].KnownToPlayer = true;
            Market(ports[1]).OrdersSell[Ore] = new OrderSell { Key = Ore, Price = SupplierLimit, Amount = SupplyHold };
            Check(Supplier(Step(world, local)).Work.Mission.Order.TargetId == ports[2].Uid.Id,
                "Известный поставщик изменил цену, но станция выбрала старую");

            // Станции NPC видят доступные предложения и без посещения.
            world = MarketWorld(SupplierLimit, ChainPlayerBudget, CheapOffer);
            ports = world.Systems[0].Stations;
            ports[0].Owner = ports[1].Owner;
            Supplier(world).Owner = ports[0].Owner;
            ports[1].Position = Vector3.right * (ThinkerConsts.DetectionRadius + DistantBuyerRange);
            Check(Supplier(Step(world, local)).Work.Mission.Order.TargetId == ports[1].Uid.Id,
                "Для прямого обмена станций NPC потребовалась разведка игрока");
        }

        // При сокращении спроса оплачивается только принятая часть. Остальное продаём без повторной покупки.
        private static void VerifyResidualSale(int local)
        {
            var world = ResidualWorld();
            var ports = world.Systems[0].Stations;
            RequestIce(ports[1], CheapOffer, SupplyHold);
            RequestIce(ports[2], SupplierLimit, SupplyHold);
            world = Step(world, local);
            var order = Supplier(world).Work.Mission.Order;
            Check(order.Type == EOrderType.Trade && order.TargetId == 0 && order.DestinationId == ports[2].Uid.Id &&
                order.Goods == Ice && order.Amount == SupplyHold, "Не выбран лучший покупатель груза");
            RequestIce(world.Systems[0].Stations[2], ReducedPrice, PartialDemand);
            world = AwaitTransfer(world, local, ECommandType.Sell, true);
            int rest = SupplyHold - PartialDemand;
            long revenue = PartialDemand * ReducedPrice;
            Check(world.Events.Single(e => e.Command == ECommandType.Sell).Value == PartialDemand &&
                Supplier(world).Cargo.GetAmount(Ice) == rest && Supplier(world).Owner.Money == ChainPlayerBudget + revenue &&
                world.Systems[0].Stations[2].Cargo.GetAmount(Ice) == PartialDemand, "Ошибка при частичной продаже");
            world = AwaitTransfer(world, local, ECommandType.Sell, true);
            revenue += rest * CheapOffer;
            Check(Supplier(world).Cargo.Used == 0 && Supplier(world).Owner.Money == ChainPlayerBudget + revenue &&
                world.Systems[0].Stations[1].Cargo.GetAmount(Ice) == rest, "Не продан остаток второму покупателю");
            var next = Supplier(Step(world, local)).Work.Mission.Order;
            Check(next.Type == EOrderType.Deliver && next.Goods == Ore && next.TargetId == ports[1].Uid.Id,
                "После полной продажи не возобновились закупки");
        }

        // Покупатель исчез в пути. В ожидании следующего поиска возвращается потребность своей станции.
        private static void VerifyLostBuyer(int local)
        {
            var world = ResidualWorld();
            RequestIce(world.Systems[0].Stations[1], SupplierLimit, SupplyHold);
            world = Step(world, local);
            Market(world.Systems[0].Stations[1]).OrdersBuy.Remove(Ice);
            world = AwaitTransfer(world, local, ECommandType.Sell, false);
            Check(!world.Events.Any(e => e.Command == ECommandType.Sell) && Supplier(world).Owner.Money == ChainPlayerBudget,
                "Пропавший спрос привёл к сделке");
            world = Step(world, local);
            int retry = world.Turn + ThinkerConsts.RetryTurns;
            Check(Supplier(world).Work.RetryAt == retry, "Неверный срок повторного поиска");
            RequestIce(world.Systems[0].Stations[2], SupplierLimit, SupplyHold);
            while (world.Turn < retry - 1)
            {
                world = Step(world, local);
                Check(Supplier(world).Work.Mission.Order.Type == EOrderType.None &&
                    Supplier(world).Cargo.GetAmount(Ice) == SupplyHold, "Ожидание продажи прервано или груз утрачен");
            }
            // Сравниваем два продолжения одного снимка с одинаковым внешним спросом.
            var sale = Supplier(Step(world, local)).Work.Mission.Order;
            Check(sale.Type == EOrderType.Trade && sale.Goods == Ice && sale.TargetId == 0,
                "Повторный поиск не нашёл покупателя");
            RequestIce(world.Systems[0].Stations[0], CheapOffer, PartialDemand);
            world = AwaitTransfer(world, local, ECommandType.Unload, true);
            Check(Supplier(world).Cargo.Used == 0 && world.Systems[0].Stations[0].Cargo.GetAmount(Ice) == SupplyHold &&
                Supplier(world).Owner.Money == ChainPlayerBudget, "Свой склад не получил приоритет перед продажей");
        }

        // Нет заявок своей станции. Два снабженца не должны продать одному покупателю одну и ту же партию.
        private static void VerifySharedDemand(int local)
        {
            var world = ResidualWorld();
            var ports = world.Systems[0].Stations;
            Market(ports[0]).OrdersBuy.Clear();
            var other = Transport(VerificationConsts.PlayerShipId + 1, ports[0].Owner);
            other.Work = SupplyFor(ports[0]);
            other.Cargo.Add(Ice, SupplyHold);
            Berth(ports[0]).DockedShips.Add(other);
            RequestIce(ports[1], SupplierLimit, SupplyHold);
            var next = Step(world, local).Systems[0];
            Check(next.State.Ships.Single().Work.Mission.Order.Type == EOrderType.Trade &&
                Berth(next.Stations[0]).DockedShips.Single().Work.Mission.Order.Type == EOrderType.None &&
                Market(next.Stations[1]).OrdersBuy[Ice].Amount == SupplyHold, "Дублирование продажи или резерв на рынке");
        }

        // Одна система, реальные месторождения и рецепт 102. Сначала даём добыче наполнить склады.
        internal static WorldSnapshot FactoryWorld(bool player, int fleet, bool small = false)
        {
            Station MineStation(int id, Vector3 position)
            {
                var station = Port(id, false, Module(Storage), Module(EStationModuleType.Trade), Mine(ECargoType.Solid));
                station.Position = position;
                return station;
            }

            var home = Port(3, player, Store(ECargoType.Solid, small ? SupplyStorage : ProductionTestStorage), Module(EStationModuleType.Trade),
                Module(EStationModuleType.Industry));
            home.Owner.Money = ChainPlayerBudget;
            var system = new StarSys
            {
                State = new LocalSysRuntimeContext(),
                PlanetSysArr = new[] { MiningSite() },
                Stations = new[] { MineStation(1, Vector3.right), MineStation(2, Vector3.left), home }
            };
            foreach (var station in system.Stations)
                station.Modules.Select(m => m.Data).OfType<DockModuleData>().Single().DockingRange = VerificationConsts.DockingRange;

            var ore = CATALOG.Recipes.Single(r => r.Key == "extract_minerals");
            var ice = CATALOG.Recipes.Single(r => r.Key == "extract_ice");
            var ceramics = CATALOG.Recipes.Single(r => r.Key == "manufacture_ceramics");
            Check(StationIndustry.TryBind(system, PlanetStation, 0) && StationIndustry.TryBind(system, MoonStation, 0, 0) &&
                StationIndustry.TryAssignMine(system, PlanetStation, LineSlot(system.Stations[PlanetStation]), ore, OreDeposit) &&
                StationIndustry.TryAssignMine(system, MoonStation, LineSlot(system.Stations[MoonStation]), ice, IceDeposit) &&
                StationIndustry.TryAssignRecipe(home, LineSlot(home), ceramics), "Назначение линий снабжения");
            StockMine(system, PlanetStation);
            StockMine(system, MoonStation);
            var world = new WorldSnapshot { Systems = new[] { system } };
            for (int i = 0; i < SupplyPreparationTurns; i++) world = Step(world, -1);

            home = world.Systems[0].Stations[Factory];
            var dock = Berth(home);
            for (int i = 0; i < fleet; i++)
            {
                var ship = Transport(VerificationConsts.PlayerShipId + i, home.Owner);
                ship.Cargo.Capacity = small ? SupplyHold : ProductionTestHold;
                ship.Work = SupplyFor(home);
                dock.DockedShips.Add(ship);
            }
            world.InitializeStationContacts();
            return world;
        }

        // В полёте и в доке корабль должен учитываться ровно один раз.
        private static (int ore, int ice) CargoInTransit(StarSys system, int fleet)
        {
            var ships = system.State.Ships.Concat(system.Stations.SelectMany(s => Berth(s).DockedShips)).ToArray();
            Check(ships.Length == fleet && ships.Select(s => s.Uid.Id).Distinct().Count() == fleet,
                "Транспорт исчез или учтён дважды");
            return (ships.Sum(s => s.Cargo.GetAmount(Ore)), ships.Sum(s => s.Cargo.GetAmount(Ice)));
        }

        // После старта проверки в мир не добавляются ни грузы, ни деньги, ни приказы.
        private static void VerifyFactorySupply(bool player, int fleet, int local)
        {
            var world = FactoryWorld(player, fleet);
            var ports = world.Systems[0].Stations;
            var home = ports[Factory];
            int orePrice = Market(ports[PlanetStation]).OrdersSell[Ore].Price;
            int icePrice = Market(ports[MoonStation]).OrdersSell[Ice].Price;
            int initialDemand = player ? ProductionTestHold : home.Storage.Limit(Ore);
            Check(Market(home).OrdersBuy[Ore].Amount == initialDemand && Market(home).OrdersBuy[Ice].Amount == initialDemand,
                "Фабрика должна одновременно запросить два вида сырья");
            int oreBought = 0, iceBought = 0, unloaded = 0, output = 0;
            int oreReceived = 0, iceReceived = 0;
            (int ore, int ice) holds = default;
            for (int i = 0; i < SupplyObservationTurns; i++)
            {
                world = Step(world, local);
                ports = world.Systems[0].Stations;
                home = ports[Factory];
                if (i == 0 && fleet == 2)
                {
                    var ships = world.Systems[0].State.Ships;
                    Check(ships.Count == fleet && ships.Any(s => s.Work.Mission.Order.Goods == Ore) &&
                        ships.Any(s => s.Work.Mission.Order.Goods == Ice), "Два свободных транспорта не поделили сырьё");
                }
                foreach (var e in world.Events)
                {
                    if (e.Command == ECommandType.Buy)
                    {
                        Check(e.Value > 0 && e.Value <= ProductionTestHold && (!player || e.Value == ProductionTestHold),
                            $"Неверная партия закупки на ходу {world.Turn}");
                        if (e.TargetId == ports[PlanetStation].Uid.Id) oreBought += e.Value;
                        else if (e.TargetId == ports[MoonStation].Uid.Id) iceBought += e.Value;
                        else throw new InvalidOperationException("Покупка вне станций добычи");
                    }
                    if (e.Command == ECommandType.Unload && e.TargetId == home.Uid.Id) unloaded += e.Value;
                }

                // Списанное на керамику сырьё вместе с остатком даёт фактические поставки.
                output = home.Cargo.GetAmount(Ceramic);
                oreReceived = home.Cargo.GetAmount(Ore) + output / CeramicBatchOutput * CeramicOrePerBatch;
                iceReceived = home.Cargo.GetAmount(Ice) + output / CeramicBatchOutput * CeramicIcePerBatch;
                holds = CargoInTransit(world.Systems[0], fleet);
                Check(oreReceived + iceReceived == unloaded && oreReceived + holds.ore == oreBought &&
                    iceReceived + holds.ice == iceBought,
                    $"Нарушен баланс поставок на ходу {world.Turn}");
                long cost = (long)oreBought * orePrice + (long)iceBought * icePrice;
                Check(home.Owner.Money == (player ? ChainPlayerBudget - cost : EconomyConstants.NpcInfiniteMoney),
                    $"Неверная стоимость снабжения на ходу {world.Turn}");
            }
            int minimum = ProductionTestHold * MinimumDeliveriesPerResource;
            Check(output > 0 && oreReceived >= minimum && iceReceived >= minimum &&
                Market(home).OrdersSell[Ceramic].Amount == output,
                $"Снабжение не повторилось. Кораблей {fleet}, минералов {oreReceived}, льда {iceReceived}, выпуск {output}");
            Debug.Log($"Снабжение фабрики. Игрок {player}, транспортов {fleet}, локальная система {local}, " +
                $"куплено {oreBought}/{iceBought}, доставлено {oreReceived}/{iceReceived}, керамики {output}, " +
                $"минералов осталось {home.Cargo.GetAmount(Ore)}, льда {home.Cargo.GetAmount(Ice)}, в трюмах {holds.ore}/{holds.ice}");
        }

        private static void VerifySupplierChoice()
        {
            var world = MarketWorld(SupplierLimit, ChainPlayerBudget, ExpensiveOffer, SupplierLimit, CheapOffer);
            world.InitializeStationContacts();
            var stations = world.Systems[0].Stations;
            void Expect(Station seller, int amount = SupplyHold)
            {
                var next = Step(world, 0).Systems[0];
                var order = next.State.Ships.Single().Work.Mission.Order;
                Check(order.TargetId == seller.Uid.Id && order.Goods == Ore && order.Amount == amount,
                    $"Выбрано {order.Amount} у {order.TargetId}, ожидалось {amount} у {seller.Uid.Id}");
            }
            void Offer(int amount) =>
                Market(stations[3]).OrdersSell[Ore] = new OrderSell { Key = Ore, Price = CheapOffer, Amount = amount };

            Expect(stations[3]);
            // Перестановка одинаковых предложений не меняет выбор по ID.
            Market(stations[2]).OrdersSell[Ore] = new OrderSell { Key = Ore, Price = CheapOffer, Amount = SupplyHold };
            (stations[2], stations[3]) = (stations[3], stations[2]);
            Expect(stations[3]);
            (stations[2], stations[3]) = (stations[3], stations[2]);
            Market(stations[2]).OrdersSell[Ore] = new OrderSell { Key = Ore, Price = SupplierLimit, Amount = SupplyHold };
            // Полный рейс по предельной цене выигрывает у дешёвой партии, которой не хватает на заявку.
            Offer(SupplyHold - 1);
            Expect(stations[2]);
            Offer(1);
            Expect(stations[2]);
            Market(stations[2]).OrdersSell.Remove(Ore);
            Expect(stations[3], 1); // Единственная доступная единица лучше простоя при дефиците.
            Offer(0);
            var dock = Berth(Step(world, 0).Systems[0].Stations[0]);
            Check(dock.DockedShips.Single().Work.Mission.Order.Type == EOrderType.None,
                "Транспорт вылетел при превышении цены или пустом предложении");

            // При равном объёме экономия на дальнем предложении перестаёт окупать время в пути.
            Offer(SupplyHold);
            Market(stations[2]).OrdersSell[Ore] = new OrderSell { Key = Ore, Price = SupplyNearPrice, Amount = SupplyHold };
            Expect(stations[3]);
            var ship = Berth(stations[0]).DockedShips.Single();
            Check(stations[3].KnownToPlayer, "Для сравнения времени дальняя цена должна быть известна");
            stations[3].Position = Vector3.right * ShipSpeed.GetMetricMaxSpeed(ship) * SimulationConsts.GlobalStepSeconds * DistantSupplyTurns;
            Expect(stations[2]);

            // Если обе партии неполные, сравниваем экономию на всём грузе за ход.
            stations[3].Position = stations[2].Position;
            Offer(1);
            Market(stations[2]).OrdersSell[Ore] = new OrderSell { Key = Ore, Price = SupplyNearPrice, Amount = SmallSupplyBatch };
            Expect(stations[2], SmallSupplyBatch);
        }

        // Приоритет полного рейса и экономия сравниваются по всем нужным товарам, независимо от порядка заявок.
        // Публичный спрос одинаков у входов производства и у товара для перепродажи.
        private static void VerifyNpcDemand(int local)
        {
            var world = FactoryWorld(false, 2);
            var system = world.Systems[0];
            var home = system.Stations[Factory];
            var market = Market(home);
            var resale = Port(Factory + 2, false, Store(ECargoType.Solid, NpcTestLimit), Module(EStationModuleType.Trade));
            StationTradePlanner.ApplySettings(resale, new StationTradeSettings(true, new[] { Ore }));
            foreach (var station in new[] { home, resale })
            {
                Check(station.Storage.Limit(Ore) == NpcTestLimit, "Лимит контрольного склада");
                foreach (int stock in new[] { 0, NpcTestStock, NpcTestThreshold - 1, NpcTestThreshold,
                    NpcTestThreshold + 1, NpcTestTarget - 1, NpcTestTarget, NpcTestTarget + 1, NpcTestLimit })
                {
                    station.Cargo.SetAmount(Ore, stock);
                    StationTradePlanner.Refresh(new StarSys { Stations = new[] { station } });
                    var bids = Market(station);
                    bids.OrdersBuy.TryGetValue(Ore, out var bid);
                    Check(bid.Amount == NpcTestLimit - stock && bids.OrdersBuy.ContainsKey(Ore) == (stock < NpcTestLimit),
                        $"Внешний спрос при запасе {stock}");
                    var needs = StationTradePlanner.SupplyNeeds(station, bids);
                    int active = needs != null && needs.TryGetValue(Ore, out var need) ? need.Amount : 0;
                    Check(active == (stock <= NpcTestThreshold ? NpcTestTarget - stock : 0),
                        $"Активный спрос при запасе {stock}");
                }
            }

            // Остаток снятого с торговли товара занимает место в общей категории.
            resale.Cargo.SetAmount(Ore, 0);
            resale.Cargo.Add(Ice, NpcTestLimit - PartialDemand);
            StationTradePlanner.Refresh(new StarSys { Stations = new[] { resale } });
            Check(Market(resale).OrdersBuy[Ore].Amount == PartialDemand &&
                StationTradePlanner.SupplyNeeds(resale, Market(resale))[Ore].Space == PartialDemand,
                "Запрошено больше, чем помещается в хранилище категории");

            var mine = system.Stations[PlanetStation];
            var input = ((IndustryModuleData)mine.Modules[LineSlot(mine)].Data).Recipe.Inputs[0].Key;
            int limit = mine.Storage.Limit(input);
            int boundary = (int)((long)limit * NpcTestThreshold / NpcTestLimit);
            mine.Cargo.SetAmount(input, boundary + 1);
            StationTradePlanner.Refresh(system);
            var activeMine = StationTradePlanner.SupplyNeeds(mine, Market(mine));
            Check(Market(mine).OrdersBuy[input].Amount == limit - boundary - 1 && activeMine?.ContainsKey(input) != true,
                "Шахта продолжила свои закупки в зоне пассивного спроса");
            mine.Cargo.Remove(input, 1);
            StationTradePlanner.Refresh(system);
            Check(StationTradePlanner.SupplyNeeds(mine, Market(mine))[input].Space ==
                (long)limit * NpcTestTarget / NpcTestLimit - boundary, "Шахта не запросила пополнение до цели");

            // Один уже везёт партию. Второму можно заказать только остаток до 80 %.
            home.Cargo.SetAmount(Ore, NpcTestStock);
            StationTradePlanner.Refresh(system);
            Market(system.Stations[MoonStation]).OrdersSell.Remove(Ice);
            var seller = system.Stations[PlanetStation];
            Market(seller).OrdersSell[Ore] = new OrderSell { Key = Ore, Price = market.OrdersBuy[Ore].Price, Amount = NpcTestLimit };
            var fleet = Berth(home).DockedShips;
            fleet[0].Work.Mission = RouteProgram.Start(ShipOrder.DeliverFromHold(home.Uid.Id, Ore, SupplyHold));
            fleet[0].Cargo.Add(Ore, SupplyHold);
            int nextId = fleet[1].Uid.Id;
            var next = Step(world, local).Systems[0];
            var trip = next.State.Ships.Single(s => s.Uid.Id == nextId).Work.Mission.Order;
            Check(trip.Goods == Ore && trip.Amount == NpcTestTarget - NpcTestStock - SupplyHold &&
                market.OrdersBuy[Ore].Amount == NpcTestLimit - NpcTestStock, "Свой рейс учтён неверно или изменил публичную заявку");

            // С учётом летящей партии прогноз ровно на пороге. Трюм больше всей потребности.
            home.Cargo.SetAmount(Ore, NpcTestThreshold - SupplyHold);
            StationTradePlanner.Refresh(system);
            Market(system.Stations[MoonStation]).OrdersSell.Remove(Ice);
            var boundaryTrip = Step(world, local).Systems[0].State.Ships.Single(s => s.Uid.Id == nextId);
            Check(boundaryTrip.Work.Mission.Order.Amount == NpcTestTarget - NpcTestThreshold,
                "На пороге отказано в неполном рейсе до цели");
            home.Cargo.Add(Ore, 1);
            StationTradePlanner.Refresh(system);
            Market(system.Stations[MoonStation]).OrdersSell.Remove(Ice);
            Check(Berth(Step(world, local).Systems[0].Stations[Factory]).DockedShips.Count == 2,
                "После учёта своей доставки не хватает меньше порога, но второй корабль вылетел");

            home.Cargo.SetAmount(Ore, NpcTestTarget);
            StationTradePlanner.Refresh(system);
            Market(system.Stations[MoonStation]).OrdersSell.Remove(Ice); // Свободному кораблю некуда лететь за льдом.
            var arrived = Step(world, local).Systems[0].Stations[Factory];
            Check(arrived.Cargo.GetAmount(Ore) == NpcTestTarget + SupplyHold &&
                Berth(arrived).DockedShips.Count == 2, "Пассивный спрос помешал возвращению своего груза");
        }

        private static void VerifySharedWarehouse(int local, bool player)
        {
            var gas = Goods("atmospheric_gases");
            var home = Port(1, player, Store(ECargoType.Solid, NpcTestLimit), Store(ECargoType.Gas, NpcTestLimit),
                Module(EStationModuleType.Trade));
            home.Owner.Money = ChainPlayerBudget;
            StationTradePlanner.ApplySettings(home, new StationTradeSettings(true, new[] { Ore, Ice, gas }));
            home.Cargo.Add(Ceramic, NpcTestLimit - PartialDemand);
            var seller = Port(2, false, Store(ECargoType.Solid, NpcTestLimit), Store(ECargoType.Gas, NpcTestLimit),
                Module(EStationModuleType.Trade));
            seller.Cargo.Add(Ore, SupplyHold);
            seller.Cargo.Add(Ice, SupplyHold);
            seller.Cargo.Add(gas, SupplyHold);
            seller.Position = Vector3.right;
            var system = new StarSys { Stations = new[] { home, seller }, State = new LocalSysRuntimeContext() };
            StationTradePlanner.Refresh(system);
            var ships = Berth(home).DockedShips;
            for (int i = 0; i < 2; i++)
            {
                var ship = Transport(VerificationConsts.PlayerShipId + i, home.Owner);
                ship.Cargo.Capacity = SupplyHold;
                ship.Work = SupplyFor(home);
                ships.Add(ship);
            }
            var world = new WorldSnapshot { Systems = new[] { system } };
            world.InitializeStationContacts();
            var offers = Market(seller).OrdersSell;
            void Offer(ItemKey goods) => offers[goods] = new OrderSell { Key = goods, Price = 1, Amount = SupplyHold };
            Offer(Ore);
            Offer(Ice);
            var next = Step(world, local).Systems[0];
            var purchase = next.Residents().Select(s => s.Work.Mission.Order).Single(o => o.Type == EOrderType.Deliver);
            Check(purchase.Amount == PartialDemand && Market(next.Stations[0]).OrdersBuy[Ore].Amount == PartialDemand &&
                Market(next.Stations[0]).OrdersBuy[Ice].Amount == PartialDemand,
                "Два товара поделили одно место неправильно или поручение закрыло публичную заявку");

            // У своего транспорта уже есть три единицы, второй везёт столько же. Для гружёного решение — домой.
            ships[0].Cargo.Add(Ore, PartialDemand);
            var returning = ShipOrder.DeliverFromHold(home.Uid.Id, Ore, PartialDemand);
            ships[0].Work.Mission = RouteProgram.Start(returning);
            ShipDecisions.TryEdit(ships[0], world.Turn, EOrderEdit.Add, new ShipOrder { Type = EOrderType.Hold });
            ships[1].Cargo.Add(Ore, PartialDemand);
            Market(seller).OrdersBuy[Ore] = new OrderBy { Key = Ore, Price = StationTradePlanner.SalePrice(
                home.Module<TradeModuleData>(), Ore), Amount = SupplyHold };
            next = Step(world, local).Systems[0];
            var second = next.Residents().Single(s => s.Uid.Id == ships[1].Uid.Id);
            Check(second.Work.Mission.Order.Type == EOrderType.Deliver && second.Work.Mission.Order.TargetId == 0 &&
                second.Work.Mission.Order.DestinationId == home.Uid.Id, "Ожидаемая поставка перенаправила груз внешнему покупателю");

            // По личному лимиту у руды осталось одно место. Из трёх общих мест два доступны для льда.
            ships[1].Cargo.Remove(Ore, PartialDemand);
            offers.Remove(Ore);
            int oreStock = home.Storage.Limit(Ore) - 1;
            home.Cargo.Remove(Ceramic, oreStock);
            home.Cargo.Add(Ore, oreStock);
            StationTradePlanner.Refresh(system);
            second = Step(world, local).Systems[0].Residents().Single(s => s.Uid.Id == ships[1].Uid.Id);
            Check(second.Work.Mission.Order.Goods == Ice && second.Work.Mission.Order.Amount == PartialDemand - 1,
                "Приостановленный возврат вытеснил из категории больше товара, чем база могла принять");

            // Заполненная твёрдая категория не занимает газовый склад.
            home.Cargo.Add(Ceramic, PartialDemand);
            StationTradePlanner.Refresh(system);
            Offer(gas);
            second = Step(world, local).Systems[0].Residents().Single(s => s.Uid.Id == ships[1].Uid.Id);
            Check(second.Work.Mission.Order.Goods == gas && second.Work.Mission.Order.Amount == SupplyHold,
                "Переполнение твёрдой категории заблокировало закупку газа");

            if (player)
            {
                // В категории хватит места на несколько трюмов, партию ограничивает доля товара.
                ships[0].Work = SupplyFor(home);
                ships[0].Cargo.Remove(Ore, PartialDemand);
                home.Cargo.SetAmount(Ceramic, 0);
                home.Cargo.SetAmount(Ore, home.Storage.Limit(Ore) - PartialDemand);
                StationTradePlanner.Refresh(system);
                offers.Clear();
                Offer(Ore);
                next = Step(world, local).Systems[0];
                var trips = next.Residents().Select(s => s.Work.Mission.Order).Where(o => o.IsRoute).ToArray();
                Check(trips.Length == 1 && trips[0].Goods == Ore && trips[0].Amount == PartialDemand,
                    "Закупка товара для перепродажи превысила лимит его места на складе игрока");
            }
        }

        private static void VerifyOutputDispatch(int local)
        {
            var factory = Port(1, false, Store(ECargoType.Solid, ProductionTestStorage), Module(EStationModuleType.Trade),
                Module(EStationModuleType.Industry));
            int slot = LineSlot(factory);
            var recipe = CATALOG.Recipes.Single(r => r.Key == "manufacture_ceramics");
            Check(StationIndustry.TryAssignRecipe(factory, slot, recipe), "Настройка вывоза керамики");
            factory.Cargo.Add(Ore, NpcTestLimit);
            factory.Cargo.Add(Ice, NpcTestLimit);
            factory.Cargo.Add(Ceramic, NpcTestLimit);
            // Спроса хватает на два трюма, поэтому второй рейс может исключить только учёт первого.
            int capacity = 2 * SupplyHold;
            var buyer = Port(2, true, Store(ECargoType.Solid, capacity), Module(EStationModuleType.Trade));
            buyer.Owner.Money = ChainPlayerBudget;
            buyer.Position = Vector3.right;
            buyer.Module<TradeModuleData>().PriceBuyMultiplier = 1f / 2;
            Check(StationTradePlanner.TrySetTradeSettings(buyer, true, Ceramic), "Настройка покупателя керамики");
            var world = new WorldSnapshot { Systems = new[] { new StarSys { Stations = new[] { factory, buyer },
                State = new LocalSysRuntimeContext() } } };
            world.InitializeStationContacts();
            IndustryModuleState Line(WorldSnapshot w) =>
                (IndustryModuleState)w.Systems[0].Stations[0].Modules[slot].State;
            void AddShip(WorldSnapshot w, bool docked = true)
            {
                var home = w.Systems[0].Stations[0];
                var dock = Berth(home);
                var ship = Transport(VerificationConsts.PlayerShipId + dock.DockedShips.Count, home.Owner);
                ship.Cargo.Capacity = SupplyHold;
                ship.Work = SupplyFor(home);
                ship.Position = home.Position;
                if (docked) dock.DockedShips.Add(ship);
                else w.Systems[0].State.Ships.Add(ship);
            }

            for (int i = 0; i < NpcDispatchDelay + recipe.CycleTurns - 2; i++) world = Step(world, local);
            Check(Line(world).BlockedTurns == NpcDispatchDelay - 1, "Неверное начало простоя");
            var interrupted = Step(world, local);
            interrupted.Systems[0].Stations[0].Cargo.Remove(Ore, NpcTestLimit);
            Check(Line(Step(interrupted, local)).BlockedTurns == 0, "Нехватка входа засчитана как переполнение");
            var ready = Step(world, local);
            AddShip(world);
            Check(!Step(world, local).Events.Any(e => e.Command == ECommandType.Load), "Вывоз до ста ходов");
            Check(Line(ready).BlockedTurns == NpcDispatchDelay, "Не накоплены сто ходов простоя");

            AddShip(ready);
            VerifyBuyerPolicies(ready, local);
            var loaded = Step(ready, local);
            Check(loaded.Events.Single(e => e.Command == ECommandType.Load).Value == SupplyHold &&
                !loaded.Events.Any(e => e.Command == ECommandType.Buy) && Line(loaded).BlockedTurns == 0 &&
                loaded.Systems[0].Stations[0].Cargo.GetAmount(Ceramic) == NpcTestLimit - SupplyHold + CeramicBatchOutput &&
                Supplier(loaded).Cargo.GetAmount(Ceramic) == SupplyHold, "Погрузка и выпуск задержанной партии");
            int price = Market(loaded.Systems[0].Stations[1]).OrdersBuy[Ceramic].Price;
            Check(price < Market(loaded.Systems[0].Stations[0]).OrdersSell[Ceramic].Price, "Покупатель должен предлагать ниже отпускной");
            var sold = AwaitTransfer(loaded, local, ECommandType.Sell, true);
            Check(Supplier(sold).Cargo.Used == 0 && sold.Systems[0].Stations[1].Owner.Money ==
                ChainPlayerBudget - (long)price * SupplyHold, "Неверная оплата за вывоз");
            loaded.Systems[0].Stations[1].Cargo.Add(Ceramic, capacity - PartialDemand);
            StationTradePlanner.Refresh(loaded.Systems[0]);
            var partial = AwaitTransfer(loaded, local, ECommandType.Sell, true);
            Check(Supplier(partial).Cargo.GetAmount(Ceramic) == SupplyHold - PartialDemand &&
                partial.Systems[0].Stations[1].Owner.Money == ChainPlayerBudget - (long)price * PartialDemand,
                "Потерян остаток после частичной продажи вывезенной продукции");

            // Корабль исполняет назначенный рейс. Ранее в очереди другой покупатель освободил склад.
            var changed = Reload(ready);
            var assigned = Supplier(loaded).Work.Mission.Order;
            Supplier(changed).Work.Mission = RouteProgram.Start(assigned);
            var source = changed.Systems[0].Stations[0];
            source.Cargo.Remove(Ceramic, CeramicBatchOutput);
            StationTradePlanner.Refresh(changed.Systems[0]);
            var cancelled = Step(changed, local);
            Check(Supplier(cancelled).Work.Mission.Command.Type == ECommandType.Load &&
                Supplier(cancelled).Work.Mission.Command.Status == ECommandStatus.Failed &&
                Supplier(cancelled).Cargo.Used == 0 && !cancelled.Events.Any(e => e.Command == ECommandType.Load) &&
                cancelled.Systems[0].Stations[0].Storage.GetAmount(Ceramic) == NpcTestLimit &&
                Line(cancelled).BlockedTurns == 0, "После освобождения места произошла лишняя погрузка");

            var paused = Reload(ready);
            Supplier(paused).Work.Mission = RouteProgram.Start(assigned);
            ShipDecisions.TryEdit(Supplier(paused), paused.Turn, EOrderEdit.Add, new ShipOrder { Type = EOrderType.Hold });
            AddShip(paused);
            Check(!Step(paused, local).Events.Any(e => e.Command == ECommandType.Load),
                "Приостановленный вывоз продублирован свободным кораблём");

            AddShip(ready);
            Check(Market(ready.Systems[0].Stations[1]).OrdersBuy[Ceramic].Amount == capacity, "Спрос на два трюма");
            var competing = Step(ready, local);
            Check(competing.Events.Count(e => e.Command == ECommandType.Load) == 1 &&
                Berth(competing.Systems[0].Stations[0]).DockedShips.Count(s => s.Work.Mission.Order.LoadFromHome) == 1,
                "Двойное назначение вывоза одного товара");
            ready.Systems[0].Stations[1].Cargo.Add(Ceramic, capacity - SupplyHold + 1);
            StationTradePlanner.Refresh(ready.Systems[0]);
            Check(!Step(ready, local).Events.Any(e => e.Command == ECommandType.Load), "Покупатель не принимает всю партию");
            var incoming = Reload(ready);
            Check(Line(incoming).BlockedTurns == NpcDispatchDelay, "При загрузке потерян срок простоя");
            Berth(incoming.Systems[0].Stations[0]).DockedShips.Clear();
            incoming.Systems[0].Stations[1].Cargo.Remove(Ceramic, capacity - SupplyHold + 1);
            StationTradePlanner.Refresh(incoming.Systems[0]);
            AddShip(incoming, docked: false);
            var docked = AwaitTransfer(incoming, local, ECommandType.Load, true);
            var restored = Reload(docked);
            Check(Supplier(restored).Work.Mission.Order.LoadFromHome && Supplier(restored).Cargo.Used == SupplyHold &&
                Supplier(AwaitTransfer(restored, local, ECommandType.Sell, true)).Cargo.Used == 0,
                "Погрузка при стыковке или продолжение рейса после загрузки");
            Debug.Log($"OUTPUT_DISPATCH_PASS local={local}");
        }

        // На одном рынке сначала проверяем допуск покупателя, затем выбор между двумя допустимыми.
        private static void VerifyBuyerPolicies(WorldSnapshot ready, int local)
        {
            var world = Reload(ready);
            var ship = Supplier(world);
            var ports = world.Systems[0].Stations;
            var near = ports[1];
            var far = Port(3, false, Store(ECargoType.Solid, NpcTestLimit), Module(EStationModuleType.Trade));
            far.Position = Vector3.right * ShipSpeed.GetMetricMaxSpeed(ship) * SimulationConsts.GlobalStepSeconds * DistantSupplyTurns;
            world.Systems[0].Stations = new[] { ports[0], near, far };
            int minimum = Market(ports[0]).OrdersSell[Ceramic].Price;
            void Bid(Station buyer, int price, int amount) =>
                Market(buyer).OrdersBuy[Ceramic] = new OrderBy { Key = Ceramic, Price = price, Amount = amount };

            void Expect(int residual)
            {
                var export = Supplier(Step(world, local)).Work.Mission.Order;
                Check(export.LoadFromHome && export.DestinationId == near.Uid.Id && export.Amount == SupplyHold,
                    "Для простоя не выбран ближайший покупатель на всю партию");
                ship.Cargo.Add(Ceramic, SupplyHold);
                var sale = Supplier(Step(world, local)).Work.Mission.Order;
                Check(sale.Type == EOrderType.Trade && sale.TargetId == 0 && sale.DestinationId == far.Uid.Id &&
                    sale.Amount == residual, "Остаток в трюме не предложен покупателю с лучшей допустимой ценой");
                ship.Cargo.Remove(Ceramic, SupplyHold);
            }
            Bid(near, minimum - 1, SupplyHold);
            Bid(far, minimum + 2, PartialDemand);
            Expect(PartialDemand);
            Bid(near, minimum + 1, SupplyHold);
            Bid(far, minimum + 2, SupplyHold);
            Expect(SupplyHold);
        }

        private static void VerifyResourceProtection(int local)
        {
            var world = FactoryWorld(true, 2, small: true);
            var ports = world.Systems[0].Stations;
            var home = ports[Factory];
            int space = home.Storage.FreeFor(Ore);
            Market(home).OrdersBuy.Remove(Ice);
            Market(home).OrdersBuy[Ore] = new OrderBy { Key = Ore, Amount = SupplyTargetStock, Price = SupplierLimit };
            Market(ports[PlanetStation]).OrdersSell[Ore] = new OrderSell { Key = Ore, Price = CheapOffer, Amount = space + 1 };
            var fleet = Berth(home).DockedShips;
            fleet[0].Cargo.Capacity = 1;
            fleet[1].Cargo.Capacity = space + 1;
            var flying = Step(world, local).Systems[0].State.Ships;
            Check(flying.Count == 2 && flying.Sum(s => s.Work.Mission.Order.Amount) == space,
                $"Проверка лимита сырья. Место {space}, рейсы {flying.Count}, назначено {flying.Sum(s => s.Work.Mission.Order.Amount)}");

            world = FactoryWorld(true, 1, small: true);
            ports = world.Systems[0].Stations;
            home = ports[Factory];
            home.Cargo.Add(Ore, home.Storage.FreeFor(Ore));
            Supplier(world).Cargo.Add(Ore, 1);
            StationTradePlanner.Refresh(world.Systems[0]);
            Market(ports[MoonStation]).OrdersBuy[Ore] = new OrderBy { Key = Ore, Amount = 1, Price = SupplierLimit };
            var waiting = Step(world, local);
            Check(Berth(waiting.Systems[0].Stations[Factory]).DockedShips.Single().Cargo.GetAmount(Ore) == 1 &&
                Supplier(waiting).Work.Mission.Order.Type != EOrderType.Trade, "Полный склад разрешил продажу сырья");
            home.Cargo.Remove(Ore, 1);
            Check(!Market(home).OrdersBuy.ContainsKey(Ore) &&
                Supplier(AwaitTransfer(world, local, ECommandType.Unload, true)).Cargo.Used == 0,
                "Без открытой заявки станция не приняла свой ресурс");

            world = ResidualWorld();
            RequestIce(world.Systems[0].Stations[1], SupplierLimit, SupplyHold);
            world = AwaitTransfer(world, local, ECommandType.Dock, true);
            home = world.Systems[0].Stations[0];
            var parts = home.Modules.Append(Module(EStationModuleType.Industry)).ToArray();
            Check(TryRefit(ref world.Systems[0], 0, parts) &&
                StationIndustry.TryAssignRecipe(world.Systems[0].Stations[0], parts.Length - 1,
                    CATALOG.Recipes.Single(r => r.Key == "manufacture_ceramics")), "Установка потребителя льда");
            var blocked = AwaitTransfer(world, local, ECommandType.Sell, false);
            Check(Supplier(blocked).Cargo.GetAmount(Ice) == SupplyHold &&
                blocked.Systems[0].Stations[1].Cargo.GetAmount(Ice) == 0, "После смены рецепта снабженец продал сырьё");
        }

        private static void VerifyChoiceAcrossGoods()
        {
            var world = FactoryWorld(true, 1, small: true);
            var stations = world.Systems[0].Stations;
            var orders = Market(stations[Factory]).OrdersBuy;
            orders.Clear();
            orders.Add(Ore, new OrderBy { Key = Ore, Amount = SupplyHold, Price = SupplierLimit });
            orders.Add(Ice, new OrderBy { Key = Ice, Amount = SupplyHold, Price = SupplierLimit });
            Market(stations[PlanetStation]).OrdersSell[Ore] = new OrderSell { Key = Ore, Price = SupplyNearPrice, Amount = SupplyHold };
            var ice = Market(stations[MoonStation]).OrdersSell;
            ice[Ice] = new OrderSell { Key = Ice, Price = CheapOffer, Amount = SupplyHold };
            Check(Step(world, 0).Systems[0].State.Ships.Single().Work.Mission.Order.Goods == Ice,
                "Первая заявка скрыла более выгодный рейс за вторым товаром");
            ice[Ice] = new OrderSell { Key = Ice, Price = CheapOffer, Amount = SupplyHold - 1 };
            Check(Step(world, 0).Systems[0].State.Ships.Single().Work.Mission.Order.Goods == Ore,
                "Неполная партия получила приоритет перед полным рейсом за другим товаром");
        }

        // Два частичных предложения вместе закрывают спрос. Каждое доступно обоим кораблям.
        private static void VerifySplitOffers()
        {
            var world = MarketWorld(SupplierLimit, ChainPlayerBudget, CheapOffer, SupplyNearPrice);
            world.InitializeStationContacts();
            var ports = world.Systems[0].Stations;
            var other = Transport(VerificationConsts.PlayerShipId + 1, ports[0].Owner);
            other.Cargo.Capacity = SupplyHold;
            other.Work = SupplyFor(ports[0]);
            Berth(ports[0]).DockedShips.Add(other);
            int half = SupplyHold / 2;
            foreach (var station in ports.Skip(1))
            {
                var offer = Market(station).OrdersSell[Ore];
                offer.Amount = half;
                Market(station).OrdersSell[Ore] = offer;
            }
            var trips = Step(world, 0).Systems[0].State.Ships.Select(s => s.Work.Mission.Order).ToArray();
            Check(trips.Length == 2 && trips.All(t => t.Amount == half && t.Goods == Ore) &&
                trips.Select(t => t.TargetId).Distinct().Count() == 2, "Одна и та же партия обещана двум своим транспортам");
        }

        // Склад фабрики на 20 единиц. На границе прогноз закрывает отправки, хотя до цели ещё есть недостача.
        private static void VerifyProjectedSupply()
        {
            foreach (bool custom in new[] { false, true })
            foreach (int local in new[] { 0, -1 })
            {
                var world = FactoryWorld(true, 2, small: true);
                var system = world.Systems[0];
                var home = system.Stations[Factory];
                int lower = custom ? SupplyCustomLowerStock : SupplyLowerStock;
                home.Cargo.Add(Ore, lower - 1);
                if (custom) Check(StationTradePlanner.TrySetStockTargetPercent(home, Ore, SupplyCustomTarget), "Настройка цели фабрики");
                StationTradePlanner.Refresh(system);
                Market(system.Stations[MoonStation]).OrdersSell.Remove(Ice); // Изолируем выбор по минералам.
                var fleet = Berth(home).DockedShips;
                fleet[0].Cargo.Capacity = 1;
                int demand = Market(home).OrdersBuy[Ore].Amount;
                Check(demand == SupplyTargetStock - SupplyLowerStock + 1, "Неверная исходная потребность фабрики");
                var next = Step(world, local).Systems[0];
                Check(next.State.Ships.Count == 1 && next.State.Ships.Single().Work.Mission.Order.Amount == 1 &&
                    Berth(next.Stations[Factory]).DockedShips.Count == 1, "На нижней границе отправлен лишний транспорт");

                // Тот же рейс уже назначен ранее. Остаток до цели равен единице, дефицита по прогнозу нет.
                fleet[0].Cargo.Capacity = SupplyHold;
                var seller = system.Stations[PlanetStation];
                fleet[0].Work.Mission.Order = ShipOrder.Deliver(seller.Uid.Id, home.Uid.Id, Ore, demand - 1);
                next = Step(world, local).Systems[0];
                Check(next.State.Ships.Count == 1 && next.Stations[Factory].Cargo.GetAmount(Ore) == lower - 1 &&
                    Market(next.Stations[Factory]).OrdersBuy[Ore].Amount == demand, "Ожидаемая поставка изменила склад, рынок или вызвала второй рейс");

                // Ждать поверх рейса сохраняет его в прогнозе, замена снимает назначение.
                var original = fleet[0].Work;
                var hold = new ShipOrder { Type = EOrderType.Hold };
                ShipDecisions.TryEdit(fleet[0], world.Turn, EOrderEdit.Add, hold);
                next = Step(world, local).Systems[0];
                Check(next.State.Ships.Count == 0 && Berth(next.Stations[Factory]).DockedShips.Count == fleet.Count,
                    "Ждать поверх поставки вызвало дублирующий рейс");
                ShipDecisions.TryEdit(fleet[0], world.Turn, EOrderEdit.Remove, default);
                ShipDecisions.TryEdit(fleet[0], world.Turn, EOrderEdit.Replace, hold);
                next = Step(world, local).Systems[0];
                Check(next.State.Ships.Single().Uid.Id == fleet[1].Uid.Id,
                    "Замена рейса оставила отменённую поставку в прогнозе");
                fleet[0].Work = original;

                // Срыв возвращает потребность сразу при следующем распределении, без ожидания старой партии.
                fleet[0].Work.Mission.Command = new ShipCommand { Type = ECommandType.Buy, Status = ECommandStatus.Failed };
                next = Step(world, local).Systems[0];
                Check(next.State.Ships.Single().Uid.Id == fleet[1].Uid.Id &&
                    next.State.Ships.Single().Work.Mission.Order.Goods == Ore, "После срыва поставки заявка осталась закрытой");

                // Ещё один рейс нужен, пока даже с ожидаемым грузом запас ниже границы.
                fleet[0].Work.Mission.Command = default;
                fleet[0].Work.Mission.Order = ShipOrder.Deliver(seller.Uid.Id, home.Uid.Id, Ore, 1);
                home.Cargo.Remove(Ore, 1);
                StationTradePlanner.Refresh(system);
                Market(system.Stations[MoonStation]).OrdersSell.Remove(Ice);
                next = Step(world, local).Systems[0];
                Check(next.State.Ships.Count == 2 && next.State.Ships.All(s => s.Work.Mission.Order.Goods == Ore),
                    "Прогноз ниже границы, но оставшийся спрос пропущен");

                // Два поручения вернуть одну и ту же единицу со своего борта не закрывают нехватку двух.
                var cargo = ShipOrder.DeliverFromHold(home.Uid.Id, Ore, 1);
                fleet[0].Cargo.Add(Ore, 1);
                ShipDecisions.TryEdit(fleet[0], world.Turn, EOrderEdit.Replace, cargo);
                ShipDecisions.TryEdit(fleet[0], world.Turn, EOrderEdit.Add, cargo);
                ShipDecisions.TryEdit(fleet[0], world.Turn, EOrderEdit.Add, hold);
                next = Step(world, local).Systems[0];
                Check(next.State.Ships.Single().Uid.Id == fleet[1].Uid.Id,
                    "Один и тот же груз на борту учтён дважды");
            }
        }

        // На пятом переходе предложение по предельной цене, на шестом тот же товар дешевле.
        private static void VerifySupplyArea()
        {
            var world = MarketWorld(SupplierLimit, ChainPlayerBudget, SupplierLimit, CheapOffer);
            var ports = world.Systems[0].Stations;
            Berth(ports[0]).DockedShips.Single().Stats.WarpSpeed = SupplyTripWarpSpeed;
            Array.Resize(ref world.Systems, SupplyEdgeJumps + 2);
            world.Systems[0].Stations = new[] { ports[0] };
            world.Systems[0].links = new[] { 1 };
            for (int i = 1; i < world.Systems.Length; i++)
            {
                ref var system = ref world.Systems[i];
                system.State = new LocalSysRuntimeContext();
                system.GalaxyPosition = Vector3.right * i;
                system.links = i <= SupplyEdgeJumps ? new[] { i - 1, i + 1 } : new[] { i - 1 };
                system.Stations = i < SupplyEdgeJumps ? Array.Empty<Station>() : new[] { ports[i - SupplyEdgeJumps + 1] };
            }

            Check(Supplier(Step(world, 0)).Work.Mission.Order.Type == EOrderType.None,
                "Известный путь к звезде открыл рынок необнаруженной станции");
            world.Systems[SupplyEdgeJumps].Stations[0].KnownToPlayer = true;
            world.Systems[SupplyEdgeJumps + 1].Stations[0].KnownToPlayer = true; // Шестой переход вне радиуса.
            // Сравниваем полный рейс с локальным расчётом системы покупателя и без него.
            foreach (int local in new[] { 0, -1 })
            {
                var trip = Step(world, local);
                var order = trip.Systems[0].State.Ships.Single().Work.Mission.Order;
                Check(order.TargetId == ports[1].Uid.Id && order.Amount == SupplyHold,
                    "Снабженец не выбрал продавца на границе пяти переходов");
                while (trip.Turn < SupplyTripTurnLimit && trip.Systems[0].Stations[0].Cargo.GetAmount(Ore) == 0)
                    trip = Step(trip, local);
                var home = trip.Systems[0].Stations[0];
                Check(home.Cargo.GetAmount(Ore) == SupplyHold && home.Owner.Money == ChainPlayerBudget - SupplyHold * SupplierLimit &&
                    trip.Systems[SupplyEdgeJumps].Stations[0].Cargo.GetAmount(Ore) == 0 &&
                    trip.Systems[SupplyEdgeJumps + 1].Stations[0].Cargo.GetAmount(Ore) == SupplyHold,
                    $"Нарушена доставка или оплата дальнего рейса. Ход {trip.Turn}, склад {home.Cargo.GetAmount(Ore)}, баланс {home.Owner.Money}");
                Debug.Log($"Снабжение за {SupplyEdgeJumps} переходов. Локальная система {local}, разгрузка на ходу {trip.Turn}");
            }

            // Шестой переход недоступен даже при отсутствии других предложений.
            Market(ports[1]).OrdersSell.Remove(Ore);
            var idle = Berth(Step(world, 0).Systems[0].Stations[0]).DockedShips.Single();
            Check(idle.Work.Mission.Order.Type == EOrderType.None, "Снабженец вышел за предел закупки");

            // Отправная точка поиска остаётся у станции, даже если транспорт рядом с продавцом.
            var dock = Berth(ports[0]);
            world.Systems[SupplyEdgeJumps].State.Ships.Add(dock.DockedShips.Single());
            dock.DockedShips.Clear();
            var nearby = Step(world, 0).Systems[SupplyEdgeJumps].State.Ships.Single();
            Check(nearby.Work.Mission.Order.Type == EOrderType.None, "Радиус закупки сместился вместе с транспортом");

            // Новый коридор сокращает путь до пяти переходов. Пересчитываем область по новому снимку.
            world.Systems[0].links = new[] { 1, 2 };
            world.Systems[2].links = new[] { 1, 3, 0 };
            var rerouted = Step(world, 0).Systems[SupplyEdgeJumps].State.Ships.Single();
            Check(rerouted.Work.Mission.Order.TargetId == ports[2].Uid.Id, "Короткий путь к поставщику не учтён");
        }

        private static void VerifyAffordableSupplier(int price)
        {
            var world = MarketWorld(price, (long)price * SupplyHold, price, price * 9 / 10);
            var ports = world.Systems[0].Stations;
            Market(ports[2]).OrdersSell[Ore] = new OrderSell { Key = Ore, Price = price * 9 / 10, Amount = SupplyHold - 1 };
            world.InitializeStationContacts();
            var full = Step(world, 0).Systems[0].State.Ships.Single().Work.Mission.Order;
            ports[0].Owner.Money -= price;
            var partial = Step(world, 0).Systems[0].State.Ships.Single().Work.Mission.Order;
            Check(full.TargetId == ports[1].Uid.Id && full.Amount == SupplyHold &&
                partial.TargetId == ports[2].Uid.Id && partial.Amount == SupplyHold - 1,
                "Станция сравнила предложения до ограничения партии по бюджету");
        }

        private static void VerifyAffordablePurchase(int budget, int price, bool sameOwner = false)
        {
            int expected = Math.Min(SupplyHold, budget / price);
            var world = MarketWorld(price, budget, price);
            if (sameOwner) world.Systems[0].Stations[1].Owner = world.Systems[0].Stations[0].Owner;
            world.InitializeStationContacts();
            world = Step(world, 0);
            var home = world.Systems[0].Stations[0];
            Check(home.Owner.Money == budget, "Выдача поручения изменила баланс владельца");
            if (expected == 0)
            {
                Check(Berth(home).DockedShips.Single().Work.Mission.Order.Type == EOrderType.None,
                    "Снабженец вылетел без денег на одну единицу");
                return;
            }
            Check(world.Systems[0].State.Ships.Single().Work.Mission.Order.Amount == expected, "Объём закупки сверх бюджета");
            for (int i = 0; i < VerificationConsts.ShortRunTurns; i++)
            {
                world = Step(world, 0);
                var stations = world.Systems[0].Stations;
                var ship = Berth(stations[1]).DockedShips.SingleOrDefault();
                if (ship == null) continue;
                long endingBalance = sameOwner ? budget : budget - (long)expected * price;
                Check(ship.Cargo.GetAmount(Ore) == expected && stations[1].Cargo.GetAmount(Ore) == SupplyHold - expected &&
                    stations[0].Owner.Money == endingBalance, "Не оплачена доступная партия");
                return;
            }
            throw new InvalidOperationException("Снабженец не добрался до продавца");
        }

        // Смена цены после вылета не переназначает рейс. Платёж возможен только при наличии денег.
        private static void VerifyArrivalPrice(int price, long budget)
        {
            var source = MarketWorld(DispatchLimit, budget, DispatchPrice);
            source.InitializeStationContacts();
            var world = Step(source, 0);
            var seller = world.Systems[0].Stations[1];
            Check(world.Systems[0].State.Ships.Single().Work.Mission.Order.TargetId == seller.Uid.Id,
                "Транспорт не вылетел по исходной цене");
            Market(seller).OrdersSell[Ore] = new OrderSell { Key = Ore, Price = price, Amount = SupplyHold };
            for (int i = 0; i < VerificationConsts.ShortRunTurns; i++)
            {
                world = Step(world, 0);
                var stations = world.Systems[0].Stations;
                var dock = Berth(stations[1]);
                if (dock.DockedShips.Count == 0) continue;
                var ship = dock.DockedShips.Single();
                bool paid = budget >= price * SupplyHold;
                int bought = paid ? SupplyHold : 0;
                Check(ship.Work.Mission.Command.Type == ECommandType.Buy &&
                    ship.Work.Mission.Command.Status == (paid ? ECommandStatus.Success : ECommandStatus.Failed) &&
                    ship.Work.Mission.Command.Available == SupplyHold && ship.Work.Mission.Command.TradeAmount == bought &&
                    ship.Work.Mission.Command.TradeTotalCents == (long)price * bought &&
                    stations[0].Owner.Money == budget - price * bought && ship.Cargo.GetAmount(Ore) == bought &&
                    stations[1].Cargo.GetAmount(Ore) == SupplyHold - bought, $"Неверная сделка по цене прибытия {price}");
                return;
            }
            throw new InvalidOperationException("После изменения цены транспорт не прибыл к продавцу");
        }
    }
}
