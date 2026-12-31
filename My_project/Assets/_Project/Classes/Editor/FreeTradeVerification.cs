using System;
using System.Linq;
using _Project.CONST;
using _Project.Scripts.Const;
using _Project.Scripts.Galaxy.Data;
using _Project.Scripts.NPC.Fraction;
using _Project.Scripts.Ships;
using _Project.Scripts.Simulation;
using _Project.Scripts.Simulation.Jump;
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
    // Свободный транспорт не получает ни поручений, ни цен из проверочного кода во время рейса фабрики.
    internal static class FreeTradeVerification
    {
        public static void Run()
        {
            VerifyChoice();
            VerifyMarketAccess();
            VerifyEqualOffers();
            VerifyTradeArea();
            VerifyNpcTrip();
            VerifyCompetition();
            VerifySale(ExtraDemand);
            VerifySale(PartialDemand);
            VerifySale(0);
            foreach (int local in new[] { 0, -1 }) VerifyIndustry(local, true);
            VerifyIndustry(0, false);
            Debug.Log("FREE_TRADE_VERIFICATION_PASS");
        }

        private static TradeModuleState Market(Station station) => StationTradePlanner.MarketFor(station);
        private static DockModuleState Berth(Station station) =>
            station.Modules.Select(m => m.State).OfType<DockModuleState>().Single();

        private static Ship Trader(WorldSnapshot world)
        {
            var system = world.Systems[0];
            return system.State.Ships.Concat(system.Stations.SelectMany(s => Berth(s).DockedShips))
                .Single(s => s.Uid.Id == FreeTraderId);
        }

        private static Ship CreateTrader()
        {
            var owner = new Fraction(VerificationConsts.PlayerOwnerId, "trader", 0, 0, null,
                EFractionTypes.Player, ChainPlayerBudget);
            var ship = Transport(FreeTraderId, owner);
            ship.Cargo.Capacity = SupplyHold;
            ship.Work = new ShipWork { Behavior = EShipBehavior.Trade };
            return ship;
        }

        private static void Demand(Station station, int price, int amount)
        {
            if (amount == 0) Market(station).OrdersBuy.Remove(Ore);
            else Market(station).OrdersBuy[Ore] = new OrderBy { Key = Ore, Price = price, Amount = amount };
        }

        private static WorldSnapshot MarketWorld()
        {
            var stations = Enumerable.Range(1, 3).Select(id =>
                Port(id, false, Module(Storage), Module(EStationModuleType.Trade))).ToArray();
            stations[0].Cargo.Add(Ore, SupplyHold);
            Market(stations[0]).OrdersSell[Ore] = new OrderSell { Key = Ore, Price = DispatchPrice, Amount = SupplyHold };
            Berth(stations[0]).DockedShips.Add(CreateTrader());
            stations[1].Position = Vector3.right;
            Demand(stations[1], RaisedPrice, SupplyHold);
            stations[2].Position = Vector3.left * DistantBuyerRange;
            Demand(stations[2], ExpensiveOffer, SupplyHold);
            return new WorldSnapshot { Systems = new[] { new StarSys { Stations = stations, State = new LocalSysRuntimeContext() } } };
        }

        private static void VerifyChoice()
        {
            var world = MarketWorld();
            world.InitializeStationContacts();
            var ports = world.Systems[0].Stations;
            var ship = Trader(world);
            ship.Cargo.Add(Ice, PartialDemand);
            Check(Trader(Step(world, 0)).Cargo.GetAmount(Ore) == SupplyHold - PartialDemand,
                "Без покупателя на лёд торговец должен занять только свободное место");
            ship.Cargo.Remove(Ice, PartialDemand);
            ship.Owner.Money = DispatchPrice * PartialDemand;
            Check(Trader(Step(world, 0)).Cargo.GetAmount(Ore) == PartialDemand, "Не учтены средства торговца");
            // Отдельный старт с третьей станцией за пределами радара.
            world = MarketWorld();
            ports = world.Systems[0].Stations;
            ship = Trader(world);
            Demand(ports[1], DispatchPrice, SupplyHold);
            ports[2].Position = Vector3.left * (ThinkerConsts.DetectionRadius + DistantBuyerRange);
            world.InitializeStationContacts();
            var idle = Trader(Step(world, 0));
            Check(idle.Work.Mission.Order.Type == EOrderType.None && idle.Work.RetryAt == 1 + ThinkerConsts.RetryTurns,
                "Торговец выбрал рейс без прибыли или увидел неизвестную цену");
            var scout = Transport(VerificationConsts.PlayerShipId, ship.Owner);
            scout.Position = ports[2].Position;
            world.Systems[0].State.Ships.Add(scout);
            world.InitializeStationContacts();
            var informed = Step(world, 0);
            Check(Trader(informed).Work.Mission.Order.DestinationId == ports[2].Uid.Id,
                "Не использованы общие сведения фракции");

            // После ухода разведчика сохраняется флаг. Отменённой заявки больше нет и после загрузки.
            ship.Owner.Money = 0;
            var observed = Step(world, 0);
            observed.Systems[0].State.Ships.Clear();
            Demand(observed.Systems[0].Stations[2], DispatchPrice, 0);
            var loaded = Reload(observed);
            Trader(loaded).Owner.Money = ChainPlayerBudget;
            for (int i = 0; i < ThinkerConsts.RetryTurns; i++) loaded = Step(loaded, 0);
            Check(Trader(loaded).Work.Mission.Order.Type == EOrderType.None,
                "Торговец выбрал отменённую заявку по устаревшей цене");
            Demand(loaded.Systems[0].Stations[2], RaisedPrice, PartialDemand);
            for (int i = 0; i < ThinkerConsts.RetryTurns; i++) loaded = Step(loaded, -1);
            var fresh = Trader(loaded).Work.Mission.Order;
            Check(fresh.DestinationId == ports[2].Uid.Id && fresh.Amount == PartialDemand,
                "После загрузки не виден новый спрос известной станции без наблюдателя");
        }

        // Переключаем доступ через настройки владельца, затем проверяем выбор со стороны покупателя.
        private static void VerifyMarketAccess()
        {
            var world = MarketWorld();
            var ports = world.Systems[0].Stations;
            var trader = Trader(world);
            trader.Cargo.Add(Ore, SupplyHold);
            ports[2].Position = Vector3.left * (ThinkerConsts.DetectionRadius + DistantBuyerRange);
            var owner = ports[2].Owner;
            ports[2].Owner = trader.Owner;
            Check(StationTradePlanner.TrySetTradeSettings(ports[2], false), "Не удалось закрыть рынок");
            Check(Destination() == ports[2].Uid.Id, "Своя закрытая станция без наблюдателя пропущена");
            ports[2].Owner = owner;
            ports[2].KnownToPlayer = true;
            world = Reload(world);
            ports = world.Systems[0].Stations;
            Check(ports[2].KnownToPlayer && Destination() == ports[1].Uid.Id,
                "Закрытый рынок забыли или выбрали при поиске");
            ports[2].Owner = Trader(world).Owner;
            Check(StationTradePlanner.TrySetTradeSettings(ports[2], true), "Не удалось открыть рынок");
            ports[2].Owner = ports[1].Owner;
            Check(Destination() == ports[2].Uid.Id, "После открытия потребовалась повторная разведка");

            int Destination() => Trader(Step(world, 0)).Work.Mission.Order.DestinationId;
        }

        // На втором ходу прежние ключи дают разные результаты для нового рейса и продажи из трюма.
        private static void VerifyEqualOffers()
        {
            var world = MarketWorld();
            world.Turn = 1;
            var ports = world.Systems[0].Stations;
            ports[2].Position = ports[1].Position;
            world.InitializeStationContacts();
            Demand(ports[2], RaisedPrice, SupplyHold);
            int route = ports[2].Uid.Id;
            int sale = ports[1].Uid.Id;
            Check(Trader(Step(world, 0)).Work.Mission.Order.DestinationId == route, "Изменился выбор равного рейса");
            Array.Reverse(ports);
            Check(Trader(Step(world, -1)).Work.Mission.Order.DestinationId == route, "Выбор рейса зависит от порядка станций");
            Trader(world).Cargo.Add(Ore, SupplyHold);
            Check(Trader(Step(world, 0)).Work.Mission.Order.DestinationId == sale, "Изменился выбор покупателя груза");
            Array.Reverse(ports);
            Check(Trader(Step(world, -1)).Work.Mission.Order.DestinationId == sale, "Выбор покупателя зависит от порядка станций");
        }

        // На границе радиуса груз продаётся дешевле, чем ещё на один переход дальше.
        private static void VerifyTradeArea()
        {
            var world = MarketWorld();
            var ship = Trader(world);
            ship.Work.TradeRadius = IndustryTradeConstants.MaxTradeRadius;
            ship.Cargo.Add(Ore, SupplyHold);
            var ports = world.Systems[0].Stations;
            int edge = ship.Work.TradeRadius;
            Array.Resize(ref world.Systems, edge + 2);
            world.Systems[0].Stations = new[] { ports[0] };
            world.Systems[0].links = new[] { 1 };
            for (int i = 1; i < world.Systems.Length; i++)
            {
                ref var system = ref world.Systems[i];
                system.State = new LocalSysRuntimeContext();
                system.GalaxyPosition = Vector3.right * i;
                system.links = i <= edge ? new[] { i - 1, i + 1 } : new[] { i - 1 };
                system.Stations = Array.Empty<Station>();
                if (i < edge) continue;
                system.Stations = new[] { ports[i - edge + 1] };
                system.State.Ships.Add(Transport(FreeTraderId + i, ship.Owner));
            }
            var selected = Trader(Step(Reload(world), 0));
            Check(selected.Work.TradeCenter == 0 && selected.Work.TradeRadius == edge &&
                selected.Work.Mission.Order.DestinationId == ports[1].Uid.Id, "Нарушена граница района торговли");
            ship.Work.TradeCenter = 1;
            Check(Trader(Step(world, 0)).Work.Mission.Order.DestinationId == ports[2].Uid.Id,
                "При смене центра не выбрана лучшая цена в новой области");
        }

        // Второй торговец той же фракции наблюдает рынок назначения. Станции стоят прямо у ворот.
        private static void VerifyNpcTrip()
        {
            var world = MarketWorld();
            var ship = Trader(world);
            ship.Owner = new Fraction(3, "trader", 0, 0);
            ship.Work.TradeRadius = 1;
            var observer = Transport(VerificationConsts.PlayerShipId, ship.Owner);
            observer.Work.Behavior = EShipBehavior.Trade;
            var ports = world.Systems[0].Stations;
            world.Systems = new[]
            {
                new StarSys { State = new LocalSysRuntimeContext(), Stations = new[] { ports[0] }, links = new[] { 1 } },
                new StarSys { State = new LocalSysRuntimeContext(), Stations = new[] { ports[1] }, links = new[] { 0 },
                    GalaxyPosition = Vector3.right }
            };
            Check(JumpPoint.TryCreate(world.Systems, 0, 1, out var from), "Нет входа для торговца");
            Check(JumpPoint.TryCreate(world.Systems, 1, 0, out var to), "Нет выхода для торговца");
            ship.Position = world.Systems[0].Stations[0].Position = from.Center;
            observer.Position = world.Systems[1].Stations[0].Position = to.Center;
            world.Systems[1].State.Ships.Add(observer);
            bool crossed = false;
            for (int i = 0; i < VerificationConsts.ShortRunTurns; i++)
            {
                world = Step(world, 0);
                crossed |= world.Transit.Any(t => t.Ship.Uid.Id == FreeTraderId && t.Ship.Cargo.GetAmount(Ore) == SupplyHold);
                var sales = world.Events.FindAll(e => e.Command == ECommandType.Sell && e.ShipId == FreeTraderId);
                if (sales.Count == 0) continue;
                var buyer = world.Systems[1].Stations[0];
                var seller = Berth(buyer).DockedShips.Single();
                Check(crossed && buyer.Cargo.GetAmount(Ore) == SupplyHold && seller.Cargo.GetAmount(Ore) == 0 &&
                    seller.Work.TradeCenter == 0, "Потерян груз или центр торговли при переходе");
                // У обоих NPC баланс неизменен, хотя у проданной партии есть стоимость.
                var sale = seller.Work.Mission.Command;
                Check(sale.Type == ECommandType.Sell && sale.Status == ECommandStatus.Success &&
                    sale.TradeAmount == SupplyHold && sale.TradeTotalCents == (long)SupplyHold * RaisedPrice &&
                    sales.Count == 1 && sales[0].Value == sale.TradeAmount &&
                    seller.Owner.Money == EconomyConstants.NpcInfiniteMoney && buyer.Owner.Money == EconomyConstants.NpcInfiniteMoney,
                    "Неверная стоимость партии или изменение баланса NPC в межсистемном рейсе");
                return;
            }
            throw new InvalidOperationException("Торговец NPC не завершил межсистемный рейс");
        }

        // Оба видят одну партию в N. В очереди расчётов она достанется только одному.
        private static void VerifyCompetition()
        {
            var world = MarketWorld();
            var second = Transport(VerificationConsts.PlayerShipId, Trader(world).Owner);
            second.Work.Behavior = EShipBehavior.Trade;
            Berth(world.Systems[0].Stations[0]).DockedShips.Add(second);
            world.InitializeStationContacts();
            var next = Step(world, 0);
            var seller = next.Systems[0].Stations[0];
            var ships = Berth(seller).DockedShips;
            Check(ships.Count(s => s.Work.Mission.Command.Status == ECommandStatus.Success) == 1 &&
                ships.Count(s => s.Work.Mission.Command.Status == ECommandStatus.Failed) == 1 &&
                ships.Sum(s => s.Cargo.GetAmount(Ore)) == SupplyHold && seller.Cargo.GetAmount(Ore) == 0 &&
                Trader(next).Owner.Money == ChainPlayerBudget - SupplyHold * DispatchPrice,
                "Повторная продажа со склада или двойное списание средств");
        }

        // После закупки меняем цену и спрос. Рейс завершается по новому спросу, даже если стал убыточным.
        private static void VerifySale(int demand)
        {
            var source = MarketWorld();
            source.InitializeStationContacts();
            var world = Step(source, 0);
            var ports = world.Systems[0].Stations;
            var ship = Trader(world);
            long afterPurchase = ChainPlayerBudget - SupplyHold * DispatchPrice;
            int sold = Math.Min(demand, SupplyHold);
            long revenue = (long)sold * ReducedPrice;
            Check(ship.Work.Mission.Order.DestinationId == ports[1].Uid.Id && ship.Cargo.GetAmount(Ore) == SupplyHold &&
                ship.Owner.Money == afterPurchase, "Не выбран ближний рейс с большей прибылью за ход");
            world = Reload(world);
            var purchase = Trader(world).Work.Mission.Command;
            Check(purchase.Type == ECommandType.Buy && purchase.Status == ECommandStatus.Success &&
                purchase.TradeAmount == SupplyHold && purchase.TradeTotalCents == ChainPlayerBudget - afterPurchase,
                "Загрузка потеряла результат покупки");
            ports = world.Systems[0].Stations;
            Demand(ports[1], ReducedPrice, demand);
            Demand(ports[2], ReducedPrice, SupplyHold);
            for (int i = 0; i < VerificationConsts.ShortRunTurns; i++)
            {
                world = Step(world, 0);
                ship = Trader(world);
                var command = ship.Work.Mission.Command;
                if (command.Type != ECommandType.Sell) continue;
                var sales = world.Events.FindAll(e => e.Command == ECommandType.Sell && e.ShipId == ship.Uid.Id);
                Check(command.Status == (demand > 0 ? ECommandStatus.Success : ECommandStatus.Failed) &&
                    command.Available == demand && command.TradeAmount == sold && command.TradeTotalCents == revenue &&
                    (sold == 0 ? sales.Count == 0 : sales.Count == 1 && sales[0].Value == sold) &&
                    string.IsNullOrEmpty(command.Reason) == (sold > 0) &&
                    world.Systems[0].Stations[1].Cargo.GetAmount(Ore) == sold &&
                    ship.Cargo.GetAmount(Ore) == SupplyHold - sold && ship.Owner.Money == afterPurchase + revenue,
                    "Продажа по изменившейся заявке");
                var loaded = Reload(world);
                var saved = Trader(loaded).Work.Mission.Command;
                Check(saved.Type == ECommandType.Sell && saved.Status == command.Status &&
                    saved.Reason == command.Reason && saved.Available == demand &&
                    saved.TradeAmount == sold && saved.TradeTotalCents == revenue, "Загрузка изменила результат продажи");
                var next = Step(loaded, 0);
                ship = Trader(next);
                var order = ship.Work.Mission.Order;
                Check(ship.Owner.Money == afterPurchase + revenue && ship.Work.TradeCenter == 0 &&
                    (sold == SupplyHold || (order.TargetId == 0 && order.DestinationId == ports[2].Uid.Id && order.Amount == SupplyHold - sold)) &&
                    !next.Events.Any(e => e.Command == ECommandType.Sell), "Повтор сделки или потеря остатка после загрузки");
                return;
            }
            throw new InvalidOperationException("Торговец не дошёл до продажи");
        }

        // Контрольный прогон без надбавки показывает, создаёт ли выпуск сам по себе прибыльный рейс.
        private static void VerifyIndustry(int local, bool premium)
        {
            var world = SupplyVerification.FactoryWorld(false, 2);
            ref var system = ref world.Systems[0];
            var buyer = Port(4, true, Module(Storage), Module(EStationModuleType.Trade));
            buyer.Position = Vector3.up;
            Check(StationTradePlanner.TrySetTradeSettings(buyer, true, Ceramic), "Нет спроса на керамику");
            buyer.Owner = system.Stations[Factory].Owner;
            if (premium)
                buyer.Modules.Select(m => m.Data).OfType<TradeModuleData>().Single().PriceBuyMultiplier = CeramicBuyerMultiplier;
            system.Stations = system.Stations.Append(buyer).ToArray();
            StationTradePlanner.Refresh(system);
            system.State.Ships.Add(CreateTrader());
            var patrol = Transport(TradePatrolId, buyer.Owner);
            patrol.Work.Behavior = EShipBehavior.Patrol;
            system.State.Ships.Add(patrol);
            world.InitializeStationContacts();
            int price = Market(buyer).OrdersBuy[Ceramic].Price;
            int purchased = 0, sold = 0, sales = 0, supplies = 0;
            long money = ChainPlayerBudget;
            int unitCost = 0;
            for (int i = 0; i < SupplyObservationTurns; i++)
            {
                var oldFactory = world.Systems[0].Stations[Factory];
                world = Step(world, local);
                foreach (var e in world.Events)
                {
                    if (e.Command == ECommandType.Unload && e.TargetId == oldFactory.Uid.Id) supplies += e.Value;
                    if (e.ShipId != FreeTraderId) continue;
                    if (e.Command == ECommandType.Buy)
                    {
                        Check(e.TargetId == oldFactory.Uid.Id, "Свободный торговец не выбрал фабрику");
                        purchased += e.Value;
                        unitCost = Market(oldFactory).OrdersSell[Ceramic].Price;
                        money -= e.Value * unitCost;
                    }
                    if (e.Command == ECommandType.Sell)
                    {
                        Check(e.TargetId == buyer.Uid.Id, "Продажа керамики другому покупателю");
                        sales++;
                        sold += e.Value;
                        money += e.Value * price;
                    }
                }
                var ship = Trader(world);
                var guard = world.Systems[0].State.Ships.Single(s => s.Uid.Id == TradePatrolId);
                Check(guard.Work.Patrolling && guard.Position != patrol.Position, "Патруль прервал обход");
                var ports = world.Systems[0].Stations;
                var stock = ports[Factory].Cargo;
                int output = stock.GetAmount(Ceramic) + purchased;
                Check(ship.Owner.Money == money && ship.Cargo.GetAmount(Ceramic) == purchased - sold &&
                    ports.Last().Cargo.GetAmount(Ceramic) == sold && stock.GetAmount(Ore) + stock.GetAmount(Ice) +
                    output / CeramicBatchOutput * (CeramicOrePerBatch + CeramicIcePerBatch) == supplies, $"Баланс торговли на ходу {world.Turn}");
            }
            if (!premium)
            {
                var offer = Market(world.Systems[0].Stations[Factory]).OrdersSell[Ceramic];
                Check(offer.Amount > 0 && offer.Price == price && purchased == 0 && sales == 0,
                    "При равных ценах ожидался выпуск без перепродажи");
                Debug.Log($"Равные цены. На фабрике {offer.Amount} по {price}, перепродаж {sales}");
                return;
            }
            Check(sales >= MinimumDeliveriesPerResource && price > unitCost && unitCost > 0,
                $"Нет повторных продаж керамики. Куплено {purchased}, продано {sold}");
            Debug.Log($"Торговля керамикой. Локальная система {local}, рейсов {sales}, куплено {purchased} по {unitCost}, " +
                $"продано {sold} по {price}, баланс {money}");
        }
    }
}
