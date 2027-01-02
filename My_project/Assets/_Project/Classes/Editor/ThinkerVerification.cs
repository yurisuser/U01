using System;
using System.Collections.Generic;
using System.Threading;
using _Project.Items;
using _Project.Scripts.Const;
using static _Project.Scripts.Const.VerificationConsts;
using _Project.Scripts.Core;
using _Project.Scripts.Galaxy.Data;
using _Project.Scripts.NPC.Fraction;
using _Project.Scripts.Ships;
using _Project.Scripts.Simulation;
using _Project.Scripts.Simulation.Continuum;
using _Project.Scripts.Simulation.Jump;
using _Project.Scripts.Stations;
using _Project.Scripts.Thinker;
using UnityEditor;
using UnityEngine;

namespace _Project.Scripts.Editor
{
    public static class ThinkerVerification
    {
        private static readonly ItemKey Goods = new(EItemType.Item, 1);

        [MenuItem("Tools/Tests/Verify Thinker")]
        public static void Run()
        {
            VerifyGuardChoice();
            GuardCombatVerification.Run();
            StationVerification.Run();
            DockingVerification.Run();
            SupplyVerification.Run();
            FreeTradeVerification.Run();
            VerifyStationDiscovery();
            VerifyPartialDelivery();
            VerifyDirect(0);
            VerifyDirect(-1);
            VerifyTrip(0);
            VerifyTrip(-1);
            VerifyShortage();
            VerifyRecalculation();
            VerifyRemoteMarket();
            VerifyJump();
            VerifyPilot();
            VerifyPilotDecisions(autopilot: false);
            VerifyPilotDecisions(autopilot: true);
            VerifyAutopilotRoute();
            VerifyInterstellarTrip(0);
            VerifyInterstellarTrip(-1);
            VerifyBlockedEscape();
            VerifyAssignment();
            VerifyFreighterSupply();
            VerifyNextAssignment();
            VerifyTradeDraw();
            VerifyDoublePurchase();
            VerifyStationQueues();
            VerifyWarp(201f, 3);
            VerifyWarp(200f, 2);
            VerifyWarp(30f, 1);
            VerifyLastStep();
            VerifyPatrol(reverse: true);
            VerifyPatrol(reverse: false);
            VerifyLimit();
            Debug.Log("THINKER_VERIFICATION_PASS");
        }

        private static void Check(bool success, string reason)
        {
            if (!success) throw new InvalidOperationException(reason);
        }

        internal static Ship Transport(int id, Fraction owner) => TestShip(id, owner, EShipType.Transport);

        internal static Ship TestShip(int id, Fraction owner, EShipType type)
        {
            return new Ship(new UID(EEntityType.Ship, id), new UID(EEntityType.Individ, id), owner, type, Vector3.zero,
                Quaternion.identity, 100, 0, 1000, 6, true, 100, 1, type == EShipType.Transport ? "transport" : "fighter", 100);
        }

        private static Station Port(int id, Fraction owner, int amount)
        {
            var station = StationFactory.Create(new StationTypeDef { DefaultModules = new[]
            {
                EStationModuleType.Storage, EStationModuleType.Trade, EStationModuleType.Dock, EStationModuleType.Reactor
            } }, new UID(EEntityType.Station, id), owner);
            station.Cargo.Add(Goods, amount);
            var dock = Array.Find(station.Modules, m => m.Type == EStationModuleType.Dock);
            ((DockModuleData)dock.Data).DockingRange = VerificationConsts.DockingRange;
            var trade = (TradeModuleState)Array.Find(station.Modules, m => m.Type == EStationModuleType.Trade).State;
            if (amount > 0) trade.OrdersSell.Add(Goods, new OrderSell { Key = Goods, Amount = amount, Price = SalePrice });
            return station;
        }

        internal static WorldSnapshot World(int stock = DeliveryQuantity, bool initializeContacts = true)
        {
            var player = new Fraction(PlayerOwnerId, "player", 0, 0, null, EFractionTypes.Player, 300);
            var npc = new Fraction(SellerOwnerId, "seller", 0, 0, null, EFractionTypes.Regular, 0);
            var a = Port(1, npc, stock);
            var b = Port(2, player, 0);
            b.Position = Vector3.up;
            var ship = Transport(PlayerShipId, player);
            ship.PilotUid = new UID(EEntityType.Individ, PilotId);
            ship.Work.Mission.Order = ShipOrder.Deliver(1, 2, Goods, DeliveryQuantity);
            var system = new StarSys { Uid = new UID(EEntityType.Star, HomeSystemId), OwnerFrac = player, State = new LocalSysRuntimeContext(),
                Stations = new[] { a, b }, links = new[] { 1 }, PlanetSysArr = new[]
                {
                    new PlanetSys { Moons = new[] { new Moon { ResourceDeposits = new ResourceDeposit[1] } } }
                } };
            system.State.Ships.Add(ship);
            var second = new StarSys { Uid = new UID(EEntityType.Star, NeighborSystemId), OwnerFrac = player, State = new LocalSysRuntimeContext(),
                Stations = new[] { Port(3, npc, 100) }, GalaxyPosition = Vector3.right, links = new[] { 0 } };
            var world = new WorldSnapshot { Turn = 17, Systems = new[] { system, second } };
            if (initializeContacts) world.InitializeStationContacts();
            return world;
        }

        private static DockModuleState Dock(WorldSnapshot world, int station, int system = 0) =>
            (DockModuleState)world.Systems[system].Stations[station].Modules[2].State;

        internal static void Finish(TurnCalculation calc)
        {
            Check(SpinWait.SpinUntil(calc.TryCompleteTurn, TimeSpan.FromSeconds(TimeoutSeconds)), "Расчёт не завершён");
            Check(calc.TryCompleteTurn(), "Результат не удержан");
        }

        internal static WorldSnapshot Step(WorldSnapshot source, int local, WorldSnapshot buffer = null,
            ShipTurnPlayback playback = null, int? expectedLocal = null, (int id, ShipOrder order)? manual = null)
        {
            var target = buffer ?? new WorldSnapshot();
            using var calc = new TurnCalculation();
            int recorded = manual.HasValue ? WithOrder(calc, source, target, local, manual.Value, playback) :
                calc.PrepareTurn(source, target, local, playback ?? new ShipTurnPlayback());
            if (expectedLocal.HasValue) Check(recorded == expectedLocal, "Неверная система записи движения");
            if (!manual.HasValue) Finish(calc);
            return target;
        }

        // Две ветви проверки начинают с одного N. Возвращаем исходную задачу только после остановки обоих проходов.
        internal static int WithOrder(TurnCalculation calc, WorldSnapshot source, WorldSnapshot target, int local,
            (int id, ShipOrder order) edit, ShipTurnPlayback playback = null)
        {
            foreach (var system in source.Systems)
            foreach (var ship in system.Residents())
            {
                if (ship.Uid.Id != edit.id) continue;
                var original = ship.Work;
                ShipDecisions.TryEdit(ship, source.Turn, EOrderEdit.Replace, edit.order);
                int recorded = calc.PrepareTurn(source, target, local, playback ?? new ShipTurnPlayback());
                Finish(calc);
                ship.Work = original;
                return recorded;
            }
            throw new InvalidOperationException("В сценарии отсутствует адресат приказа");
        }

        // Станция попадает в радиус только посередине пролёта. Отмена не должна открывать её навсегда.
        private static void VerifyStationDiscovery()
        {
            var world = World(initializeContacts: false);
            ref var station = ref world.Systems[0].Stations[0];
            var scout = world.Systems[0].State.Ships[0];
            scout.Work = default;
            float distance = ThinkerConsts.DetectionRadius + FarContact;
            scout.Position = Vector3.down * distance;
            scout.Stats.WarpSpeed = 0;
            scout.CurrentSpeed = 2 * distance / SimulationConsts.GlobalStepSeconds;
            scout.Stats.MetricSpeed = scout.CurrentSpeed / SimulationConsts.MetricSpaceSpeedMultiplier;
            scout.Stats.Acceleration = scout.CurrentSpeed / SimulationConsts.LocalStepSeconds;
            var course = (PlayerShipId, ShipOrder.Move(Vector3.up * (distance + FarContact)));
            ref var remote = ref world.Systems[1].Stations[0];
            world.Systems[1].State.Ships.Add(Transport(PlayerShipId + 1, scout.Owner));
            var next = new WorldSnapshot();
            using var calc = new TurnCalculation();
            WithOrder(calc, world, next, 0, course);
            Check(next.Systems[0].State.Ships[0].Position.y > ThinkerConsts.DetectionRadius,
                "Корабль не успел выйти за границу радара");
            Check(next.Systems[0].Stations[0].KnownToPlayer && !station.KnownToPlayer && !remote.KnownToPlayer,
                "Короткий контакт потерян или изменил исходный снимок");
            WithOrder(calc, world, next, 0, (PlayerShipId, new ShipOrder { Type = EOrderType.Hold }));
            Check(!next.Systems[0].Stations[0].KnownToPlayer && next.Systems[1].Stations[0].KnownToPlayer,
                "Пересчёт оставил отменённое открытие или стёр сведения другой системы");
            var background = Step(world, -1, manual: course);
            Check(background.Systems[0].Stations[0].KnownToPlayer, "Фоновый пролёт не открыл станцию");

            var state = new Core.GameState.GameStateService();
            _ = new TurnController(state, calc, initial: world);
            Check(state.StationMarket(station) == null, "Просмотр неизвестной станции открыл её рынок");
            Check(remote.KnownToPlayer && state.StationMarket(remote) != null, "При запуске потерян контакт удалённого разведчика");
            world.Systems[1].State.Ships.Clear();
            world.SeatPlayer(scout.PilotUid, 0, scout.Uid.Id);
            Check(state.StationMarket(station) != null && state.StationMarket(remote) != null,
                "Первичная посадка не объединила карту стартовой системы с открытиями разведчика");
            var market = (TradeModuleState)remote.Modules[1].State;
            market.OrdersSell.Clear();
            Check(state.StationMarket(remote).OrdersSell.Count == 0, "В карточке осталась снятая заявка");
            Debug.Log("PLAYER_STATION_DISCOVERY_PASS");
        }

        private static void VerifyDirect(int local)
        {
            var world = World();
            int buys = 0;
            int deliveries = 0;
            while (world.Turn < 23)
            {
                world = Step(world, local);
                foreach (var entry in world.Events)
                {
                    if (entry.Command == ECommandType.Buy) buys++;
                    if (entry.Command == ECommandType.Unload) deliveries++;
                }
            }
            Check(buys == 1 && deliveries == 1 && world.Systems[0].Stations[1].Cargo.Used == 100 &&
                Dock(world, 1).DockedShips[0].Work.CompletedOn == 23, "Рейс без прерываний");
        }

        private static void VerifyPartialDelivery()
        {
            foreach (int capacity in new[] { 0, PartialDeliveryCapacity })
            {
                var world = World();
                ref var system = ref world.Systems[0];
                var modules = new List<StationModule>(system.Stations[1].Modules);
                if (capacity == 0) modules.RemoveAt(0);
                else modules[0] = StationFactory.Store(ECargoType.Solid, capacity);
                Check(StationFactory.TryRefit(ref system, 1, modules.ToArray()), "Смена склада получателя");
                while (world.Turn < DeliveryTurn) world = Step(world, 0);
                var receiver = world.Systems[0].Stations[1];
                var dock = Array.Find(receiver.Modules, m => m.Type == EStationModuleType.Dock);
                var ship = ((DockModuleState)dock.State).DockedShips[0];
                Check(receiver.Cargo.Used == capacity && ship.Cargo.Used == DeliveryQuantity - capacity, "Остаток партии при разгрузке");
            }
        }

        private static void VerifyTrip(int local)
        {
            var start = World();
            var purchased = Step(start, local);
            var purchase = Dock(purchased, 0).DockedShips[0].Work.Mission.Command;
            Check(purchase.Type == ECommandType.Buy && purchase.Status == ECommandStatus.Success &&
                purchase.Available == DeliveryQuantity && purchase.TradeAmount == DeliveryQuantity &&
                purchase.TradeTotalCents == (long)DeliveryQuantity * SalePrice, "Потерян результат покупки при стыковке");
            Check(purchased.Systems[0].OwnerFrac.Money == 100 && Dock(purchased, 0).DockedShips[0].Cargo.Used == 100,
                "Стыковка и точная покупка должны пройти в 18");
            Check(start.Systems[0].OwnerFrac.Money == 300 && start.Systems[0].Stations[0].Cargo.Used == 100 &&
                start.Systems[0].State.Ships[0].Cargo.Used == 0, "Изменён принятый снимок");
            Check(!ReferenceEquals(start.Systems[0].PlanetSysArr[0].Moons[0].ResourceDeposits,
                purchased.Systems[0].PlanetSysArr[0].Moons[0].ResourceDeposits), "Общие недра луны");
            var flight = Step(purchased, local);
            var pirate = Transport(90, flight.Systems[0].Stations[0].Owner);
            pirate.Work.Behavior = EShipBehavior.Pirate;
            pirate.Work.Mission.Order = new ShipOrder { Type = EOrderType.Attack, TargetId = PlayerShipId };
            pirate.Equipment.Init(1);
            pirate.Equipment.W0.Weapon = new WeaponEntity { Damage = 10, Range = 5 };
            flight.Systems[0].State.Ships.Add(pirate);
            var patrol = Transport(91, flight.Systems[0].OwnerFrac);
            patrol.Work.Behavior = EShipBehavior.Guard;
            flight.Systems[0].State.Ships.Add(patrol);
            var other = Transport(43, flight.Systems[0].OwnerFrac);
            other.Position = Vector3.left * 1000;
            other.Work.Mission.Order = ShipOrder.Deliver(1, 2, Goods, 37);
            flight.Systems[0].State.Ships.Add(other);
            var attack = Step(flight, local, start);
            var victim = attack.Systems[0].State.Ships.Find(s => s.Uid.Id == PlayerShipId);
            Check(attack.Turn == 20 && victim.Stats.Hp == 90 && !victim.Work.Escaping &&
                victim.Position == Vector3.up && attack.Systems[0].State.Signals.Count == 1, "Атака в 20");
            var refuge = Step(attack, local, purchased);
            Check(Dock(refuge, 1).DockedShips[0].Work.Escaping, "Спасение в доке B в 21");
            Check(refuge.Systems[0].State.Ships.Find(s => s.Uid.Id == 91).Work.Mission.Order.Type == EOrderType.Investigate,
                "Патруль не принял вызов");
            Check(Dock(refuge, 1).DockedShips[0].Stats.Hp == 90, "Урон во время стыковки");
            Check(!other.Work.Escaping && refuge.Systems[0].State.Ships.Find(s => s.Uid.Id == 43)
                .Work.Current.Command.Type == ECommandType.Move, "Прерывание чужой задачи");
            VerifySave(refuge, local);
            var unload = Step(refuge, local, flight);
            var delivery = Dock(unload, 1).DockedShips[0].Work.Mission.Command;
            Check(delivery.Type == ECommandType.Unload && delivery.Status == ECommandStatus.Success &&
                delivery.TradeAmount == 0 && delivery.TradeTotalCents == 0, "Своя разгрузка учтена как сделка");
            Check(unload.Systems[0].Stations[1].Cargo.Used == 100 && Dock(unload, 1).DockedShips[0].Cargo.Used == 0,
                "Разгрузка в 22");
            var final = Step(unload, local, attack);
            Check(Dock(final, 1).DockedShips[0].Work.CompletedOn == 23 &&
                final.Systems[0].Stations[1].Cargo.Used == 100, "Одно завершение в 23");
        }

        private static void VerifySave(WorldSnapshot refuge, int local)
        {
            using var calc = new TurnCalculation();
            var state = new Core.GameState.GameStateService();
            var turns = new TurnController(state, calc, 1, refuge);
            if (local >= 0)
            {
                state.SelectSystemByIndex(local);
                state.ActivateLocalFromSelectedSystem();
            }
            Check(SpinWait.SpinUntil(() => { turns.Tick(0); return turns.CanSave; }, TimeSpan.FromSeconds(TimeoutSeconds)),
                "Нет готового 22");
            state.InputFormOpen = true;
            Check(!turns.CanSave && !turns.RequestSave("blocked"), "Открытая форма не закрыла сохранение");
            state.InputFormOpen = false;
            using var stream = new System.IO.MemoryStream();
            turns.Save(stream);
            stream.Position = 0;
            var restored = new Core.GameState.GameStateService();
            using var other = new TurnCalculation();
            var loaded = new TurnController(restored, other, 1);
            loaded.Load(stream);
            Check(restored.CurrentTurnNumber == 21 && Dock(restored.Current, 1).DockedShips[0].Work.Escaping,
                "Не восстановлена граница 21");
            var pirate = refuge.Systems[0].State.Ships.Find(s => s.Work.Behavior == EShipBehavior.Pirate);
            int until = pirate.OutlawUntil[HomeSystemId];
            Check(restored.Galaxy[0].State.Ships.Find(s => s.Uid.Id == pirate.Uid.Id).OutlawUntil[HomeSystemId] == until,
                "Загрузка текущего хода сдвинула розыск пирата");
            var before = refuge.Systems[0].State.Ships.Find(s => s.Uid.Id == 43);
            var after = restored.Galaxy[0].State.Ships.Find(s => s.Uid.Id == 43);
            Check(!after.Work.Escaping && after.Work.Mission.Order.Amount == 37 &&
                after.Work.Mission.Command.Type == ECommandType.Move && after.Position == before.Position &&
                after.Work.Mission.Step == before.Work.Mission.Step && after.Work.Mission.Order.TargetId == 1 &&
                Dock(restored.Current, 1).DockedShips[0].Work.Mission.Order.Amount == 100,
                "У двух транспортов перепутались параметры или прогресс рейса");
            restored.SetRequestedRunMode(Core.GameState.ERunMode.Step);
            loaded.Tick(0);
            Check(restored.CurrentTurnNumber == 22 && restored.Galaxy[0].Stations[1].Cargo.Used == 100 &&
                restored.Current.Events.FindAll(e => e.Command == ECommandType.Unload).Count == 1 &&
                restored.Current.Events.TrueForAll(e => e.Command != ECommandType.Dock) &&
                restored.Galaxy[0].OwnerFrac == Dock(restored.Current, 1).DockedShips[0].Owner &&
                restored.Galaxy[0].OwnerFrac.Money == 100, "Неверная сделка после загрузки");
            Check(restored.Galaxy[0].State.Ships.Find(s => s.Uid.Id == pirate.Uid.Id).OutlawUntil[HomeSystemId] == until,
                "Загрузка подготовленного хода сдвинула розыск пирата");
            loaded.Tick(1);
            Check(SpinWait.SpinUntil(() => { loaded.Tick(0); return loaded.CanSave; }, TimeSpan.FromSeconds(TimeoutSeconds)),
                "Нет готового 23");
            restored.SetRequestedRunMode(Core.GameState.ERunMode.Step);
            loaded.Tick(0);
            Check(Dock(restored.Current, 1).DockedShips[0].Work.CompletedOn == 23 &&
                restored.Galaxy[0].Stations[1].Cargo.Used == 100, "Повторная разгрузка");
        }

        private static void VerifyShortage()
        {
            var next = Step(World(60), 0);
            var ship = Dock(next, 0).DockedShips[0];
            Check(ship.Work.Mission.Command.Status == ECommandStatus.Failed && ship.Work.Mission.Command.Available == 60 &&
                ship.Work.Mission.Command.TradeAmount == 0 && ship.Work.Mission.Command.TradeTotalCents == 0 &&
                ship.Owner.Money == 300 && ship.Cargo.Used == 0 && next.Systems[0].Stations[0].Cargo.Used == 60,
                "Частичная покупка при нехватке товара");
            Check(Dock(Step(next, 0), 0).DockedShips[0].Work.Failure != null, "Потеряна причина отказа");
        }

        // Два перехода между игроком и снабженцем NPC. В промежуточной системе идёт независимый полёт.
        private static void VerifyRemoteMarket()
        {
            foreach (bool open in new[] { false, true })
            {
                var world = World();
                ref var a = ref world.Systems[0];
                var b = world.Systems[1];
                var home = b.Stations[0];
                b.OwnerFrac = home.Owner;
                home.Cargo.Remove(Goods, home.Cargo.Used);
                var market = home.Module<TradeModuleState>();
                market.OrdersSell.Clear();
                market.OrdersBuy[Goods] = new OrderBy { Key = Goods, Amount = DeliveryQuantity, Price = SalePrice };
                var supplier = Transport(PlayerShipId + 1, home.Owner);
                supplier.Work = new ShipWork { SupervisorId = home.Uid.Id, Behavior = EShipBehavior.Supply };
                b.State.Ships.Add(supplier);
                a.Stations[0].Owner = a.OwnerFrac;
                var seller = a.Stations[0];
                Check(StationTradePlanner.TrySetTradeSettings(seller, !open), "Начальный доступ к продавцу");
                var traveler = a.State.Ships[0];
                a.State.Ships.Clear();
                traveler.Work.Mission.Order = ShipOrder.Move(Vector3.up * FarContact);
                var c = new StarSys { Uid = new UID(EEntityType.Star, NeighborSystemId + 1),
                    State = new LocalSysRuntimeContext(), Stations = Array.Empty<Station>(),
                    links = new[] { 0, 2 }, GalaxyPosition = Vector3.right * 0.5f };
                c.State.Ships.Add(traveler);
                b.links = new[] { 1 };
                world.Systems = new[] { a, c, b };
                var state = new Core.GameState.GameStateService();
                using var calc = new TurnCalculation();
                var turns = new TurnController(state, calc, initial: world);
                Check(SpinWait.SpinUntil(() => { turns.Tick(0); return turns.CanSave; }, TimeSpan.FromSeconds(TimeoutSeconds)),
                    "Не подготовлен первый вариант рынка");
                Check(state.TrySetStationTrade(0, seller.Uid.Id, open), "Изменение рынка продавца");
                var baseline = Step(world, -1);
                state.SetRequestedRunMode(Core.GameState.ERunMode.Step);
                Check(SpinWait.SpinUntil(() => { turns.Tick(0); return state.Current != world; }, TimeSpan.FromSeconds(TimeoutSeconds)),
                    "Не опубликован пересчёт рынка");
                var actual = state.Current.Systems[2].State.Ships[0].Work.Mission.Order;
                Check(actual.Type == (open ? EOrderType.Deliver : EOrderType.None) &&
                    actual.TargetId == baseline.Systems[2].State.Ships[0].Work.Mission.Order.TargetId &&
                    state.Current.Systems[1].State.Ships[0].Position == baseline.Systems[1].State.Ships[0].Position,
                    "Рынок игрока не изменил выбор снабженца в системе без имущества игрока");
            }
            Debug.Log("REMOTE_MARKET_RECALCULATION_PASS");
        }

        private static void VerifyRecalculation()
        {
            var source = World();
            var second = Transport(43, source.Systems[0].OwnerFrac);
            second.Work.Mission.Order = ShipOrder.Deliver(3, 2, Goods, 100);
            source.Systems[1].State.Ships.Add(second);
            var next = new WorldSnapshot();
            using var calc = new TurnCalculation();
            calc.PrepareTurn(source, next, 0, new ShipTurnPlayback());
            Finish(calc);
            var remote = Dock(next, 0, 1).DockedShips[0]; // Сравним с тем же кораблём после пересчёта.
            Check(Dock(next, 0).DockedShips[0].Cargo.Used == 100 && remote.Cargo.Used == 0, "Приоритет по снимку");
            WithOrder(calc, source, next, 0, (PlayerShipId, new ShipOrder { Type = EOrderType.Hold }));
            Check(remote == Dock(next, 0, 1).DockedShips[0] && remote.Cargo.Used == 100 &&
                remote.Owner.Money == 100 && next.Systems[0].Stations[0].Cargo.Used == 100 &&
                next.Systems[0].State.Ships[0].Cargo.Used == 0, "Пересчёт общего счёта");
            source.Systems[0].State.Ships[0].Work.Mission.Order = new ShipOrder { Type = EOrderType.Hold };
            var baseline = Step(source, 0);
            Check(remote.Owner.Money == baseline.Systems[0].OwnerFrac.Money &&
                Dock(baseline, 0, 1).DockedShips[0].Cargo.Used == remote.Cargo.Used &&
                baseline.Systems[1].Stations[0].Cargo.Used == next.Systems[1].Stations[0].Cargo.Used &&
                baseline.Events.Count == next.Events.Count, "Пересчёт расходится с прямым прогоном");
        }

        // Пересадка и стыковка сохраняют пилота. Удалённая система не получает запись движения.
        private static void VerifyPilot()
        {
            var start = World();
            var pilot = new UID(EEntityType.Individ, PilotId);
            start.SeatPlayer(pilot, 0, PlayerShipId);
            var docked = Step(start, 1, expectedLocal: 0);
            Check(docked.Player.SystemIndex == 0 && Dock(docked, 0).DockedShips[0].PilotUid.Id == pilot.Id,
                "Стыковка вывела пилота из системы");
            var other = Transport(43, docked.Systems[0].OwnerFrac);
            other.PilotUid = default; // Свободное место для пересадки.
            Dock(docked, 0).DockedShips.Add(other);
            docked.SeatPlayer(pilot, 0, 43);
            Check(docked.Player.ShipId == 43 && other.PilotUid.Id == pilot.Id &&
                Dock(docked, 0).DockedShips[0].PilotUid.Type == EEntityType.None &&
                start.Player.ShipId == PlayerShipId && start.Systems[0].State.Ships[0].PilotUid.Id == pilot.Id,
                "Пересадка изменила прошлый снимок или оставила двух пилотов");

            // Автопилот продолжает уже оплаченную доставку. Игрок остаётся на №43 в доке.
            var afterTransfer = Step(docked, 0);
            var departing = afterTransfer.Systems[0].State.Ships.Find(s => s.Uid.Id == PlayerShipId);
            Check(departing != null && !departing.HasPilot && departing.Cargo.Used == 100 &&
                departing.Work.Mission.Order.Type == EOrderType.Deliver && afterTransfer.Player.ShipId == 43,
                "Автопилот не продолжил рейс после пересадки");
            var delivered = afterTransfer;
            while (delivered.Turn < 23) delivered = Step(delivered, 0);
            Check(delivered.Systems[0].Stations[1].Cargo.Used == 100 && delivered.Systems[0].OwnerFrac.Money == 100 &&
                Dock(delivered, 1).DockedShips[0].Work.CompletedOn == 23 && Dock(delivered, 0).DockedShips[0].Uid.Id == 43,
                "После пересадки потерян груз, повторена покупка или перемещён игрок");

            // Тот же исходный ход. Ручной приказ заменяет рейс, пока игрок на другом корабле.
            var state = new Core.GameState.GameStateService();
            using var calc = new TurnCalculation();
            var turns = new TurnController(state, calc, initial: afterTransfer);
            var hold = new ShipOrder { Type = EOrderType.Hold };
            Check(state.TryOrder(PlayerShipId, hold) && state.TryOrder(43, hold), "Приказ отклонён после пересадки");
            state.SetRequestedRunMode(Core.GameState.ERunMode.Step);
            Check(SpinWait.SpinUntil(() => { turns.Tick(0); return state.CurrentTurnNumber == 20; }, TimeSpan.FromSeconds(TimeoutSeconds)),
                "Не применены приказы после пересадки");
            var stopped = state.Galaxy[0].State.Ships.Find(s => s.Uid.Id == PlayerShipId);
            Check(stopped != null && !stopped.HasPilot && stopped.Work.Current.Command.Type == ECommandType.Hold &&
                stopped.Cargo.Used == 100 && state.Current.Player.ShipId == 43,
                "Приказ автопилоту изменил личное управление или груз");

            // Потеря корабля не передаёт управление другому кораблю игрока.
            var battle = World();
            battle.SeatPlayer(pilot, 0, PlayerShipId);
            battle.Systems[0].State.Ships[0].Work.Mission.Order = new ShipOrder { Type = EOrderType.Hold };
            var attacker = Transport(90, battle.Systems[0].Stations[0].Owner);
            attacker.Work.Mission.Order = new ShipOrder { Type = EOrderType.Attack, TargetId = PlayerShipId };
            attacker.Equipment.Init(1);
            attacker.Equipment.W0.Weapon = new WeaponEntity { Damage = 200, Range = 5 };
            battle.Systems[0].State.Ships.Add(attacker);
            battle.Systems[0].State.Ships.Add(Transport(43, battle.Systems[0].OwnerFrac));
            var loss = Step(battle, 1, expectedLocal: 0);
            Check(loss.Player.ShipId == 0 && !loss.Player.InTransit && loss.Player.SystemIndex < 0 &&
                loss.Player.PilotUid.Id == pilot.Id, "Потеря корабля спутана с пересадкой или прыжком");
            Step(loss, 1, expectedLocal: -1);

            // Выход временно недоступен. Одного истечения таймера недостаточно для записи B.
            var ship = start.Systems[0].State.Ships[0];
            Check(JumpPoint.TryCreate(start.Systems, 0, 1, out var from), "Нет входа");
            ship.Position = from.Center;
            ship.Work.Mission.Order = new ShipOrder { Type = EOrderType.Jump, TargetSystem = 1 };
            var transit = Step(start, 1, expectedLocal: 0);
            transit.Systems[1].links = Array.Empty<int>();
            for (int i = 0; i < ContinuumConsts.JumpDurationTurns; i++) transit = Step(transit, 1, expectedLocal: -1);
            Check(transit.Player.InTransit && transit.Transit.Count == 1, "Раннее прибытие при закрытом выходе");
            var transitState = new Core.GameState.GameStateService();
            using var transitCalc = new TurnCalculation();
            _ = new TurnController(transitState, transitCalc, initial: transit);
            Check(transitState.StationMarket(transit.Systems[0].Stations[0]) == null, "Пилот получает цены в переходе");
            transit.Systems[1].links = new[] { 0 };
            Check(JumpPoint.TryCreate(transit.Systems, 1, 0, out var exit), "Нет выхода в соседнюю систему");
            transit.Systems[1].Stations[0].Position = exit.Center;
            var arrival = Step(transit, 0, expectedLocal: 1);
            Check(arrival.Systems[1].Stations[0].KnownToPlayer, "Станция у выхода не открылась при прибытии");
            Check(arrival.Player.SystemIndex == 1 && arrival.Transit.Count == 0 && arrival.Systems[1].State.Ships.Count == 1, "Не восстановлен выход");
        }

        // Два транспорта одного владельца. Ручной приказ и личное управление независимы.
        private static void VerifyPilotDecisions(bool autopilot)
        {
            var start = World();
            var own = start.Systems[0].State.Ships[0];
            start.SeatPlayer(own.PilotUid, 0, own.Uid.Id);
            var second = Transport(43, own.Owner);
            if (autopilot) second.PilotUid = default;
            start.Systems[0].State.Ships.Add(second);
            own.Work = second.Work = new ShipWork { Behavior = EShipBehavior.Patrol };
            var idle = Step(start, 0);
            Check(idle.Systems[0].State.Ships[0].Work.Current.Order.Type == EOrderType.None &&
                idle.Systems[0].State.Ships[1].Work.Patrolling, "Думатель выбрал патруль за игрока или отключил второй корабль");

            // Оба попали под огонь. Игрок продолжает удерживать позицию, второй корабль спасается.
            var hold = new ShipOrder { Type = EOrderType.Hold };
            own.Work.Mission.Order = hold;
            own.Work.AttackedOn = second.Work.AttackedOn = start.Turn;
            own.Threats[70] = second.Threats[70] = start.Turn + ThinkerConsts.ThreatTurns;
            using var calc = new TurnCalculation();
            var target = new WorldSnapshot();
            WithOrder(calc, start, target, 0, (second.Uid.Id, hold));
            Check(target.Systems[0].State.Ships[0].Work.Current.Command.Type == ECommandType.Hold,
                "Обстрел сменил цель личного корабля без приказа");
            var sheltered = Dock(target, 0).DockedShips.Find(s => s.Uid.Id == second.Uid.Id);
            Check(sheltered != null && sheltered.Work.Escaping && sheltered.Work.Mission.Order.Type == EOrderType.Hold,
                "Второй корабль потерял ручной приказ или не отреагировал на обстрел");

            // Станция не должна занять потребность рейсом личного корабля.
            own.Work = second.Work = new ShipWork { SupervisorId = 2, Behavior = EShipBehavior.Supply };
            var demand = (TradeModuleState)start.Systems[0].Stations[1].Modules[1].State;
            demand.OrdersBuy[Goods] = new OrderBy { Key = Goods, Amount = 100, Price = 3 };
            var delivery = Step(start, 0);
            Check(Dock(delivery, 0).DockedShips.Count == 1 && Dock(delivery, 0).DockedShips[0].Uid.Id == second.Uid.Id,
                "Поручение станции не досталось свободному транспорту");
        }

        // Для патруля достаточно увидеть указанную точку, даже если её задал игрок.
        private static void VerifyAutopilotRoute()
        {
            var start = World();
            var ship = start.Systems[0].State.Ships[0];
            ship.PilotUid = default;
            ship.Work = new ShipWork { Behavior = EShipBehavior.Patrol };
            ship.Stats.MetricSpeed = 10;
            var destination = Vector3.up * 50;
            var flight = new WorldSnapshot();
            using var calc = new TurnCalculation();
            WithOrder(calc, start, flight, 0, (ship.Uid.Id, ShipOrder.Move(destination)));
            var current = flight.Systems[0].State.Ships[0];
            Check(current.Work.Current.Order.Point == destination && current.Position != destination &&
                Vector3.Distance(current.Position, destination) <= ThinkerConsts.DetectionRadius,
                "Точка в 50 единицах должна быть видна до прибытия");
            var next = Step(flight, 0);
            var work = next.Systems[0].State.Ships[0].Work;
            Check(work.CompletedOn == next.Turn && work.Patrolling && work.Current.Order.Point != destination,
                "Автопилот не засчитал видимую точку патруля");
        }

        private static void VerifyJump()
        {
            var start = World();
            start.SeatPlayer(new UID(EEntityType.Individ, PilotId), 0, PlayerShipId);
            var ship = start.Systems[0].State.Ships[0];
            Check(JumpPoint.TryCreate(start.Systems, 0, 1, out var gate), "Нет ворот");
            ship.Position = gate.Center;
            ship.Work.Mission.Order = new ShipOrder { Type = EOrderType.Jump, TargetSystem = 1 };
            using (var calc = new TurnCalculation())
            {
                var cancelled = new WorldSnapshot();
                calc.PrepareTurn(start, cancelled, 0, new ShipTurnPlayback());
                Finish(calc);
                Check(cancelled.Player.InTransit && start.Player.SystemIndex == 0, "Рабочий прыжок изменил N");
                WithOrder(calc, start, cancelled, 0, (PlayerShipId, new ShipOrder { Type = EOrderType.Hold }));
                Check(cancelled.Player.SystemIndex == 0 && cancelled.Transit.Count == 0 && cancelled.Systems[0].State.Ships.Count == 1,
                    "Прыжок не отменён до публикации");
            }
            var transit = Step(start, 0);
            Check(transit.Transit.Count == 1 && transit.Systems[0].State.Ships.Count == 0, "Двойная отправка");
            for (int day = 0; day < Const.ContinuumConsts.JumpDurationTurns; day++) transit = Step(transit, 1);
            Check(transit.Transit.Count == 0 && transit.Systems[1].State.Ships.Count == 1 &&
                transit.Systems[1].State.Ships[0].Work.Current.Command.Status == ECommandStatus.Success, "Прибытие");
        }

        private static void VerifyInterstellarTrip(int local)
        {
            var world = World();
            Check(JumpPoint.TryCreate(world.Systems, 0, 1, out var from), "Нет входа");
            Check(JumpPoint.TryCreate(world.Systems, 1, 0, out var to), "Нет выхода");
            var ship = world.Systems[0].State.Ships[0];
            ship.Position = world.Systems[0].Stations[0].Position = from.Center;
            world.Systems[1].Stations[0].Position = to.Center;
            ship.Work.Mission.Order = ShipOrder.Deliver(1, 3, Goods, 100);
            int transits = 0;
            for (int i = 0; i < Const.ContinuumConsts.JumpDurationTurns + 6; i++)
            {
                world = Step(world, local);
                int seen = 0;
                for (int n = 0; n < world.Systems.Length; n++)
                {
                    seen += world.Systems[n].State.Ships.FindAll(vessel => vessel.Uid.Id == PlayerShipId).Count;
                    for (int j = 0; j < world.Systems[n].Stations.Length; j++)
                        seen += Dock(world, j, n).DockedShips.FindAll(vessel => vessel.Uid.Id == PlayerShipId).Count;
                }
                foreach (var entry in world.Transit)
                {
                    if (entry.Ship.Uid.Id != PlayerShipId) continue;
                    seen++;
                    transits++;
                    Check(entry.Ship.Cargo.Used == 100 && entry.Ship.Work.Mission.Order.DestinationId == 3,
                        "Потеря груза или поручения в Континууме");
                }
                Check(seen == 1, "Неверное число экземпляров корабля");
            }
            Check(transits == Const.ContinuumConsts.JumpDurationTurns &&
                world.Systems[1].Stations[0].Cargo.Used == 200 &&
                Dock(world, 0, 1).DockedShips[0].Work.CompletedOn == world.Turn,
                "Доставка после выхода из Континуума");
        }

        private static void VerifyBlockedEscape()
        {
            var start = World();
            start.Systems[0].Stations = Array.Empty<Station>();
            var ship = start.Systems[0].State.Ships[0];
            ship.Work.Mission.Order = new ShipOrder { Type = EOrderType.Hold };
            ship.Work.AttackedOn = start.Turn;
            ship.Threats[70] = 18;
            ship.Threats[71] = 20;
            var fleeing = Step(start, 0);
            var active = fleeing.Systems[0].State.Ships[0];
            Check(active.Work.Escaping && active.Work.Escape.Order.TargetSystem == 1, "Не выбраны ворота");
            active.Work.AttackedOn = fleeing.Turn;
            fleeing.Systems[0].links = Array.Empty<int>();
            var blocked = Step(fleeing, 0);
            active = blocked.Systems[0].State.Ships[0];
            Check(active.Threats.Count == 1 && active.Threats.ContainsKey(71) &&
                active.Work.Escape.Command.Status == ECommandStatus.Failed &&
                active.Work.Mission.Order.Type == EOrderType.Hold, "Повторная атака сбросила исходную задачу");
            var fallback = Step(blocked, 0);
            active = fallback.Systems[0].State.Ships[0];
            Check(active.Work.Escaping && active.Work.Escape.Order.TargetSystem < 0, "Нет ухода в открытый космос");
            active = Step(fallback, 0).Systems[0].State.Ships[0];
            Check(!active.Work.Escaping && active.Work.Mission.Order.Type == EOrderType.Hold,
                "После окончания агро забыта основная задача");
        }

        private static void VerifyAssignment()
        {
            var start = World();
            var ship = start.Systems[0].State.Ships[0];
            ship.Work = new ShipWork { SupervisorId = 2, Behavior = EShipBehavior.Supply };
            var other = Transport(43, ship.Owner);
            other.Work = ship.Work;
            start.Systems[1].State.Ships.Add(other);
            start.InitializeStationContacts();
            var demand = (TradeModuleState)start.Systems[0].Stations[1].Modules[1].State;
            demand.OrdersBuy[Goods] = new OrderBy { Key = Goods, Amount = 100, Price = 3 };
            foreach (int local in new[] { -1, 0, 1 })
            {
                var result = Step(start, local);
                Check(Dock(result, 0).DockedShips[0].Uid.Id == PlayerShipId &&
                    result.Systems[1].State.Ships[0].Work.Mission.Order.Type == EOrderType.None,
                    "Потребность станции распределена повторно");
            }

            // Потребность на полтора трюма распределяется между двумя транспортами целыми рейсами.
            int load = ship.Cargo.Capacity;
            var supply = World(2 * load);
            var fleet = supply.Systems[0].State.Ships;
            fleet[0].Work = ship.Work;
            fleet[0].Owner.Money = 2 * load * SalePrice;
            var partner = Transport(other.Uid.Id, fleet[0].Owner);
            partner.Work = ship.Work;
            fleet.Add(partner);
            var buyer = (TradeModuleState)supply.Systems[0].Stations[1].Modules[1].State;
            buyer.OrdersBuy[Goods] = new OrderBy { Key = Goods, Amount = load + load / 2, Price = SalePrice };
            var loaded = Dock(Step(supply, 0), 0).DockedShips;
            Check(loaded.Count == 2 && loaded.TrueForAll(t => t.Cargo.Used == t.Cargo.Capacity),
                "При потребности в полтора трюма оба транспорта должны получить полный груз");

            // При равной цене обе партии закрывают заявку, местная быстрее.
            var partial = World(StationVerificationConsts.SmallSupplyBatch);
            partial.Systems[1].Stations[0].KnownToPlayer = true;
            var localShip = partial.Systems[0].State.Ships[0];
            localShip.Work = ship.Work;
            localShip.Cargo.Capacity = StationVerificationConsts.SupplyHold;
            // Второй корабль подходит по объёму точно, но не должен обойти первый по ID.
            var smaller = Transport(other.Uid.Id, localShip.Owner);
            smaller.Work = ship.Work;
            smaller.Cargo.Capacity = StationVerificationConsts.SmallSupplyBatch;
            partial.Systems[0].State.Ships.Insert(0, smaller);
            var localBuyer = (TradeModuleState)partial.Systems[0].Stations[1].Modules[1].State;
            localBuyer.OrdersBuy[Goods] = new OrderBy { Key = Goods, Amount = 1, Price = SalePrice };
            var dispatched = Step(partial, 0);
            var bought = Dock(dispatched, 0).DockedShips;
            Check(bought.Count == 1 && bought[0].Uid.Id == localShip.Uid.Id &&
                bought[0].Cargo.GetAmount(Goods) == StationVerificationConsts.SmallSupplyBatch &&
                dispatched.Systems[0].State.Ships.Exists(s => s.Uid.Id == smaller.Uid.Id && s.Work.Mission.Order.Type == EOrderType.None),
                "Нарушена очередь транспортов или неверно распределена местная партия");

            // Местного предложения недостаточно для заявки, дальнее заполняет трюм.
            var shortStock = World(StationVerificationConsts.SmallSupplyBatch - 1);
            shortStock.Systems[0].State.Ships[0].Work = ship.Work;
            shortStock.Systems[0].State.Ships[0].Cargo.Capacity = StationVerificationConsts.SupplyHold;
            var market = (TradeModuleState)shortStock.Systems[0].Stations[1].Modules[1].State;
            market.OrdersBuy[Goods] = new OrderBy { Key = Goods, Amount = StationVerificationConsts.SupplyHold, Price = SalePrice };
            Check(Dock(Step(shortStock, 0), 0).DockedShips.Count == 1, "Неизвестный дальний рынок вытеснил местный");
            shortStock.Systems[1].Stations[0].KnownToPlayer = true;
            var trip = Step(shortStock, 0);
            var remote = (trip.Transit.Count == 0 ? trip.Systems[0].State.Ships[0] : trip.Transit[0].Ship).Work.Mission.Order;
            Check(remote.TargetId == shortStock.Systems[1].Stations[0].Uid.Id && remote.Amount == StationVerificationConsts.SupplyHold,
                "При нехватке товара у местного продавца не выбран полный рейс к соседнему");
        }

        // Проверяем доставку неполного трюма грузовиком M в обеих моделях расчёта системы.
        private static void VerifyFreighterSupply()
        {
            int sample = StationVerificationConsts.FreighterSampleBatch;
            foreach (int amount in new[] { 1, sample - 1, sample, StationVerificationConsts.MetalOrderOutput })
            foreach (int local in new[] { 0, -1 })
            {
                var world = World(amount);
                var ship = world.Systems[0].State.Ships[0];
                var buyer = world.Systems[0].Stations[1];
                ship.Cargo.Capacity = StationVerificationConsts.FreighterHold;
                ship.Owner.Money = amount * SalePrice;
                ship.Work = new ShipWork { SupervisorId = buyer.Uid.Id, Behavior = EShipBehavior.Supply };
                var market = (TradeModuleState)buyer.Modules[1].State;
                market.OrdersBuy[Goods] = new OrderBy { Key = Goods, Amount = amount, Price = SalePrice };

                world = Step(world, local);
                Check(Dock(world, 0).DockedShips[0].Cargo.Used == amount && world.Systems[0].Stations[0].Cargo.Used == 0,
                    $"Грузовик M не забрал предложенные {amount} единиц");
                while (world.Turn < DeliveryTurn) world = Step(world, local);
                Check(world.Systems[0].Stations[1].Cargo.Used == amount && Dock(world, 1).DockedShips[0].Cargo.Used == 0,
                    $"Грузовик M не доставил {amount} единиц до склада");
            }
        }

        private static void VerifyNextAssignment()
        {
            var start = World(200);
            start.Systems[0].OwnerFrac.Money = 2L * DeliveryQuantity * SalePrice;
            start.Systems[0].State.Ships[0].Work.SupervisorId = 2;
            start.Systems[0].State.Ships[0].Work.Behavior = EShipBehavior.Supply;
            while (start.Turn < 22) start = Step(start, -1);

            var inbound = Transport(43, start.Systems[0].OwnerFrac);
            inbound.Work = new ShipWork { SupervisorId = 2, Behavior = EShipBehavior.Supply };
            inbound.Work.Mission.Order = ShipOrder.Deliver(3, 2, Goods, 40);
            inbound.Work.Mission.Command = new ShipCommand { Type = ECommandType.Buy, Status = ECommandStatus.Success };
            inbound.Work.Mission.Step = 2;
            inbound.Cargo.Add(Goods, 40);
            Dock(start, 0, 1).DockedShips.Add(inbound);
            var market = (TradeModuleState)start.Systems[0].Stations[1].Modules[1].State;
            market.OrdersBuy[Goods] = new OrderBy { Key = Goods, Amount = inbound.Cargo.Used, Price = SalePrice };
            foreach (int local in new[] { -1, 0, 1 })
            {
                var next = Step(start, local);
                // Разгрузившийся транспорт остаётся в доке, пока второй везёт весь запрошенный остаток.
                var first = Dock(next, 1).DockedShips.Find(s => s.Uid.Id == PlayerShipId);
                var second = next.Systems[1].State.Ships.Find(s => s.Uid.Id == 43);
                Check(first != null && first.Work.CompletedOn == 23 && first.Work.Mission.Order.Type == EOrderType.None &&
                    second != null && second.Cargo.Used == 40 && second.Work.Mission.Order.TargetId == 3 &&
                    second.Work.Mission.Order.Amount == 40, "Уже купленная партия повторно назначена другому транспорту");
            }

            // На обратном пути корабль покидает систему продавца. Переход сохраняет ожидаемую поставку.
            Dock(start, 0, 1).DockedShips.Remove(inbound);
            inbound.Work.Mission.Step++; // После покупки начинается возврат.
            inbound.Work.Mission.Command = new ShipCommand { Type = ECommandType.Jump, Target = 0, Status = ECommandStatus.Running };
            start.Transit.Add(ContinuumTransit.Create(inbound, 1, 0, ContinuumConsts.JumpDurationTurns));
            var waiting = Dock(Step(start, 0), 1).DockedShips.Find(s => s.Uid.Id == PlayerShipId);
            Check(waiting != null && waiting.Work.Mission.Order.Type == EOrderType.None,
                "Груз в гиперпереходе не учтён при распределении поставок");

            // Снимок после потери транспорта. Завершённая разгрузка первого корабля уже вошла в запас.
            start.Transit.Clear();
            var replacement = Step(start, 0).Systems[0].State.Ships.Find(s => s.Uid.Id == PlayerShipId);
            Check(replacement != null && replacement.Work.Mission.Order.TargetId == 1 &&
                replacement.Work.Mission.Order.Amount == DeliveryQuantity, "После потери транспорта станция не возобновила закупку");
        }

        // Берём три соседних ID из ревизии. Каждый раз перемешиваем уже использованный список.
        private static void VerifyTradeDraw()
        {
            var owner = World().Systems[0].OwnerFrac;
            var queue = new List<TradeRequest>();
            var wins = new int[3];
            for (int i = 0; i < wins.Length; i++)
                queue.Add(new TradeRequest(Transport(FirstBuyerId + i, owner)));
            for (int turn = 1; turn <= QueueDraws; turn++)
            {
                Settlement.Shuffle(queue, 0, queue.Count, turn, QueueStationId);
                wins[queue[0].Ship.Uid.Id - FirstBuyerId]++;
            }
            foreach (int count in wins)
                Check(Math.Abs((double)count / QueueDraws - 1.0 / wins.Length) <= MaxFirstPlaceDeviation,
                    "Перекос жеребьёвки у трёх покупателей");
            Debug.Log($"TRADE_DRAW_PASS first={string.Join(",", wins)}");
        }

        // Первым проверяем того же покупателя после перестановки кораблей, смены объёмов и загрузки N.
        private static void VerifyDoublePurchase()
        {
            foreach (int stock in new[] { DeliveryQuantity, ContestedStock })
            {
                var start = World(stock, initializeContacts: false);
                var buyers = start.Systems[0].State.Ships;
                var first = buyers[0];
                var other = Transport(PlayerShipId + 1, first.Owner);
                other.Work.Mission.Order = ShipOrder.Deliver(1, 2, Goods,
                    stock == ContestedStock ? DeliveryQuantity : QueueDemand);
                buyers.Add(other);
                start.InitializeStationContacts();
                int winner = CheckPurchase(Step(start, 0));
                buyers.Reverse();
                Check(CheckPurchase(Step(start, -1)) == winner, "Обход или выбор системы изменил покупателя");
                (first.Work.Mission.Order.Amount, other.Work.Mission.Order.Amount) =
                    (other.Work.Mission.Order.Amount, first.Work.Mission.Order.Amount);
                Check(CheckPurchase(Step(start, 0)) == winner, "Размер партии повлиял на жеребьёвку");
                Check(CheckPurchase(Step(StationVerification.Reload(start), -1)) == winner, "Загрузка изменила очередь");

                // У первого нет денег, у второго свой счёт. Вся партия должна остаться доступной.
                var next = buyers.Find(s => s.Uid.Id != winner);
                next.Owner = new Fraction(SellerOwnerId + 1, "buyer", fractionType: EFractionTypes.Regular);
                start.Systems[0].OwnerFrac.Money = 0;
                var result = Step(start, 0);
                var dock = Dock(result, 0).DockedShips;
                var failed = dock.Find(s => s.Uid.Id == winner).Work.Current.Command;
                var bought = dock.Find(s => s.Uid.Id == next.Uid.Id).Work.Current.Command;
                Check(failed.Status == ECommandStatus.Failed && failed.Reason == nameof(_Project.Trade.ETradeFailReason.NotEnougMoney) &&
                    failed.Available == stock && failed.TradeTotalCents == 0 &&
                    bought.Status == ECommandStatus.Success && bought.Available == stock &&
                    bought.TradeAmount == next.Work.Mission.Order.Amount &&
                    result.Systems[0].Stations[0].Cargo.Used == stock - bought.TradeAmount,
                    "Неоплаченная заявка уменьшила доступный остаток");

                int CheckPurchase(WorldSnapshot target)
                {
                    var ships = Dock(target, 0).DockedShips;
                    var paid = ships.Find(s => s.Work.Current.Command.Status == ECommandStatus.Success);
                    var refused = ships.Find(s => s.Work.Current.Command.Status == ECommandStatus.Failed);
                    Check(ships.Count == 2 && paid != null && refused != null, "Ожидались одна покупка и один отказ");
                    int amount = paid.Work.Mission.Order.Amount;
                    int remaining = stock - amount;
                    var rejection = refused.Work.Current.Command;
                    Check(paid.Cargo.GetAmount(Goods) == amount && refused.Cargo.Used == 0 &&
                        rejection.Available == remaining && !string.IsNullOrEmpty(rejection.Reason) &&
                        rejection.TradeAmount == 0 && rejection.TradeTotalCents == 0 &&
                        target.Systems[0].Stations[0].Cargo.Used == remaining &&
                        target.Systems[0].OwnerFrac.Money == start.Systems[0].OwnerFrac.Money - amount * SalePrice,
                        "Неверный остаток, причина отказа или оплата при конкуренции покупателей");
                    return paid.Uid.Id;
                }
            }
        }

        // Два продавца и пустой док между ними. Более ранняя очередь сдвигает вторую в списке команд.
        private static void VerifyStationQueues()
        {
            var source = World(initializeContacts: false);
            ref var system = ref source.Systems[0];
            var seller = system.Stations[0];
            var home = system.Stations[1];
            var earlier = Port(QueueStationId, seller.Owner, DeliveryQuantity);
            system.Stations = new[] { earlier, home, seller };
            var ships = system.State.Ships;
            var buyer = Transport(PlayerShipId + 1, system.OwnerFrac);
            buyer.Work.Mission.Order = ships[0].Work.Mission.Order;
            ships.Add(buyer);
            source.InitializeStationContacts();
            int winner = Winner(Step(source, -1), 2);

            for (int id = FirstBuyerId; id < FirstBuyerId + 2; id++)
            {
                var other = Transport(id, system.OwnerFrac);
                other.Work.Mission.Order = ShipOrder.Deliver(earlier.Uid.Id, home.Uid.Id, Goods, DeliveryQuantity);
                ships.Add(other);
            }
            long cost = DeliveryQuantity * SalePrice;
            system.OwnerFrac.Money = 2 * cost;
            var both = Step(source, 0);
            int first = Winner(both, 0);
            Check(Winner(both, 2) == winner && both.Systems[0].OwnerFrac.Money == 0, "Смешались очереди двух станций");

            // С общего счёта можно оплатить только одну партию. Первой остаётся станция из начала снимка.
            system.OwnerFrac.Money = cost;
            ships.Reverse();
            var limited = Step(source, -1);
            Check(Winner(limited, 0) == first && limited.Systems[0].Stations[2].Cargo.Used == DeliveryQuantity &&
                Dock(limited, 2).DockedShips.TrueForAll(s => s.Work.Current.Command.Status == ECommandStatus.Failed),
                "Нарушена очерёдность станций при общем счёте");
            Debug.Log("TRADE_QUEUE_PASS");

            static int Winner(WorldSnapshot world, int station)
            {
                var dock = Dock(world, station).DockedShips;
                var paid = dock.FindAll(s => s.Work.Current.Command.Status == ECommandStatus.Success);
                Check(dock.Count == 2 && paid.Count == 1 && paid[0].Cargo.Used == DeliveryQuantity &&
                    world.Systems[0].Stations[station].Cargo.Used == 0, "Не прошла покупка на одной из станций");
                return paid[0].Uid.Id;
            }
        }

        // Длина задана от конца зарядки до выхода, без последующего точного подлёта.
        private static void VerifyWarp(float distance, int turns)
        {
            var world = World(initializeContacts: false);
            var ship = world.Systems[0].State.Ships[0];
            ship.Stats = new ShipStats { Hp = 150, MetricSpeed = 50, WarpSpeed = 50, Agility = 3, Acceleration = 8 };
            ship.CurrentSpeed = ShipSpeed.GetMetricMaxSpeed(ship);
            ship.Position = Vector3.down * ship.CurrentSpeed * SimulationConsts.GlobalStepSeconds * SimulationConsts.WarpChargeTurns;
            ship.Work.Mission.Order = ShipOrder.Move(Vector3.up * (distance + SimulationConsts.WarpExitRadiusMetric));
            world.Systems[0].Stations[0].Position = Vector3.up * (distance + ThinkerConsts.DetectionRadius - 1);
            world.InitializeStationContacts();
            var path = new ShipTurnPlayback();
            for (int i = 0; i < SimulationConsts.WarpChargeTurns; i++)
                world = Step(world, 0);
            Check(world.Systems[0].State.Ships[0].Position.magnitude < 0.0001f, "Неверная точка входа в варп");
            float perTurn = distance / turns;
            for (int t = 0; t < turns; t++)
            {
                var remote = Step(world, -1).Systems[0].State.Ships[0];
                world = Step(world, 0, playback: path);
                var moving = world.Systems[0].State.Ships[0];
                Check(moving.Warp.Phase == EShipWarpPhase.Warp && moving.Warp.RemainingTurns == turns - t &&
                    moving.Position == remote.Position && Mathf.Abs(moving.CurrentSpeed * SimulationConsts.GlobalStepSeconds - perTurn) < 0.0001f,
                    $"Неверная скорость варпа при пути {distance}, ход {t + 1}");
                for (int i = 0; i < SimulationConsts.LocalStepsPerTurn; i++)
                {
                    double p = (i + 0.5d) / SimulationConsts.LocalStepsPerTurn;
                    path.Seek(p);
                    float y = Mathf.Lerp(path.Previous[0].Position.y, path.Current[0].Position.y, path.Interpolation);
                    Check(Mathf.Abs(y - perTurn * (t + (float)p)) < 0.0001f && y < distance,
                        $"Задержка в варпе при пути {distance}, ход {t + 1}, шаг {i + 1}");
                }
                Check(Mathf.Abs(moving.Position.y - (t + 1) * perTurn) < 0.0001f, "Ошибка позиции на границе варпа");
                Check(!world.Systems[0].Stations[0].KnownToPlayer, "Варповый участок открыл станцию до выхода в метрику");
                if (turns == 3 && t == 0) world = ReloadWarp(world);
            }
            var arrived = Step(world, 0).Systems[0];
            var metric = arrived.State.Ships[0];
            Check(metric.Warp.Phase == EShipWarpPhase.Metric && metric.Position.y > distance,
                "Точный подлёт не начался сразу после варпа");
            Check(arrived.Stations[0].KnownToPlayer, "Не обнаружена станция у выхода из варпа");

            // Повторяем выход под огнём. После гибели разведчика метрического пролёта уже не будет.
            var attacker = Transport(90, world.Systems[0].Stations[0].Owner);
            attacker.Position = world.Systems[0].State.Ships[0].Position;
            attacker.Work.Mission.Order = new ShipOrder { Type = EOrderType.Attack, TargetId = PlayerShipId };
            attacker.Equipment.Init(1);
            attacker.Equipment.W0.Weapon = new WeaponEntity { Damage = 200, Range = 5 };
            world.Systems[0].State.Ships.Add(attacker);
            var loss = Step(world, -1).Systems[0];
            Check(!loss.State.Ships.Exists(s => s.Uid.Id == PlayerShipId) && loss.Stations[0].KnownToPlayer &&
                !world.Systems[0].Stations[0].KnownToPlayer, "Гибель при выходе из варпа изменила границу открытия");
        }

        // Загружаем границу внутри полёта и пересчитываем продолжение по сохранённому снимку.
        private static WorldSnapshot ReloadWarp(WorldSnapshot world)
        {
            using var calc = new TurnCalculation();
            var state = new Core.GameState.GameStateService();
            var turns = new TurnController(state, calc, 1, world);
            Check(SpinWait.SpinUntil(() => { turns.Tick(0); return turns.CanSave; }, TimeSpan.FromSeconds(TimeoutSeconds)),
                "Не подготовлено сохранение в варпе");
            using var stream = new System.IO.MemoryStream();
            turns.Save(stream);
            stream.Position = 0;
            turns.Load(stream);
            var restored = state.Current.Systems[0].State.Ships[0];
            Check(restored.Warp.RemainingTurns == 3 && restored.CurrentSpeed == world.Systems[0].State.Ships[0].CurrentSpeed,
                "Потерян ход варпа при загрузке");
            // В старом формате счётчик был нулевым. Остаток пути тоже делится на полные ходы.
            world.Systems[0].State.Ships[0].Warp.RemainingTurns = 0;
            Check(Step(world, -1).Systems[0].State.Ships[0].Position == Step(state.Current, -1).Systems[0].State.Ships[0].Position,
                "После загрузки старого снимка корабль вышел из варпа досрочно");
            return state.Current;
        }

        // На последнем шаге один корабль продолжает полёт, другой уходит, третий прибывает.
        private static void VerifyLastStep()
        {
            var ships = World().Systems[0].State.Ships;
            var path = new ShipTurnPlayback();
            ships.Add(Transport(43, ships[0].Owner));
            path.Record(ships);
            ships[0].Position = Vector3.up;
            ships[1] = Transport(44, ships[0].Owner);
            path.Record(ships);
            path.Seek(0.5);
            Check(path.Interpolation == 0.5f && path.Current[0].Position == Vector3.up &&
                path.Current[1].Uid.Id == 43, "Последний шаг не интерполирован или состав изменился заранее");
            path.Seek(1);
            Check(path.Current[1].Uid.Id == 44, "Не показано прибытие на границе хода");
        }

        // Сравниваем ID назначенной цели, порядок кораблей в снимке может меняться.
        private static int GuardTarget(WorldSnapshot world)
        {
            var guard = world.Systems[0].State.Ships.Find(s => s.Uid.Id == GuardId);
            var task = guard.Work.Mission;
            Check(task.Order.Type == EOrderType.Attack && task.Command.Type == ECommandType.Fire &&
                task.Command.Target == task.Order.TargetId, "Патруль не передал назначенную цель в команду огня");
            Check(task.Order.TargetId == LocalOutlawId || task.Order.TargetId == ForeignOutlawId,
                "Патруль выбрал цель вне списка нарушителей");
            return task.Order.TargetId;
        }

        private static void VerifyGuardChoice()
        {
            var owner = new Fraction(PlayerOwnerId, "local");
            var system = new StarSys { Uid = new UID(EEntityType.Star, HomeSystemId), OwnerFrac = owner, State = new LocalSysRuntimeContext() };
            var source = new WorldSnapshot { Systems = new[] { system } };
            var ships = system.State.Ships;
            var guard = TestShip(GuardId, owner, EShipType.Fighter);
            guard.Work.Behavior = EShipBehavior.Guard;
            var neutral = Transport(PlayerShipId, owner);
            var near = TestShip(LocalOutlawId, owner, EShipType.Fighter);
            var far = TestShip(ForeignOutlawId, new Fraction(SellerOwnerId, "visitor"), EShipType.Fighter);
            neutral.Position = Vector3.right * PeacefulContact;
            near.Position = Vector3.right * NearContact;
            far.Position = Vector3.right * FarContact;
            near.OutlawUntil[HomeSystemId] = far.OutlawUntil[HomeSystemId] = ShortRunTurns + ThinkerConsts.OutlawTurns;
            // Дальний нарушитель обстреливает транспорт. У свободного патруля нет вызова и личной угрозы.
            far.Work.Mission.Order = new ShipOrder { Type = EOrderType.Attack, TargetId = neutral.Uid.Id };
            far.Equipment.Init(1);
            far.Equipment.W0.Weapon = new WeaponEntity { Damage = 1, Range = FarContact };
            ships.AddRange(new[] { guard, neutral, near, far });

            var first = Step(source, 0);
            Check(first.Events.Exists(e => e.Command == ECommandType.Fire && e.ShipId == ForeignOutlawId &&
                e.TargetId == PlayerShipId), "Дальний нарушитель не обстрелял транспорт");
            int chosen = GuardTarget(first);
            ships.Reverse();
            Check(GuardTarget(Step(source, 0)) == chosen, "Перестановка контактов изменила цель патруля");
            Check(GuardTarget(Step(StationVerification.Reload(source), -1)) == chosen,
                "Загрузка исходного хода или фоновый расчёт изменили цель");

            // Независимое назначение другого патруля и повторный расчёт не меняют исходный выбор.
            var second = TestShip(SecondGuardId, owner, EShipType.Fighter);
            second.Work.Behavior = EShipBehavior.Guard;
            ships.Insert(0, second);
            using (var calc = new TurnCalculation())
            {
                var target = new WorldSnapshot();
                calc.PrepareTurn(source, target, 0, new ShipTurnPlayback());
                Finish(calc);
                Check(GuardTarget(target) == chosen, "Чужой выбор изменил назначение патруля");
                int manual = chosen == LocalOutlawId ? ForeignOutlawId : LocalOutlawId;
                WithOrder(calc, source, target, 0, (GuardId, new ShipOrder { Type = EOrderType.Attack, TargetId = manual }));
                Check(GuardTarget(target) == manual, "Жеребьёвка заменила прямой приказ");
                calc.PrepareTurn(source, target, 0, new ShipTurnPlayback());
                Finish(calc);
                Check(GuardTarget(target) == chosen, "Пересчёт изменил выбор патруля");
            }
            ships.Remove(second);
            VerifyPursuit(source, first);

            // Нарушитель той же фракции остаётся целью. Второй выходит за радиус, затем истекает первый статус.
            far.Position = Vector3.right * (ThinkerConsts.DetectionRadius + FarContact);
            Check(GuardTarget(Step(source, 0)) == LocalOutlawId, "Патруль пропустил единственного местного нарушителя");
            near.OutlawUntil[HomeSystemId] = source.Turn;
            guard.OutlawUntil[HomeSystemId] = far.OutlawUntil[HomeSystemId]; // Себя патруль преследовать не может.
            var idle = Step(source, 0).Systems[0].State.Ships.Find(s => s.Uid.Id == GuardId);
            Check(idle.Work.Mission.Order.Type == EOrderType.Move, "Без допустимых целей патруль должен продолжить обход");
            Debug.Log("GUARD_CHOICE_PASS");
        }

        // Находим ход, когда новое назначение сменило бы цель. Начатая погоня должна продолжиться.
        private static void VerifyPursuit(WorldSnapshot source, WorldSnapshot previous)
        {
            int chosen = GuardTarget(previous);
            for (int turn = 1; turn < ShortRunTurns; turn++)
            {
                source.Turn = turn;
                var fresh = Step(source, -1);
                if (GuardTarget(fresh) == chosen)
                {
                    previous = fresh;
                    continue;
                }
                var contacts = previous.Systems[0].State.Ships;
                var a = contacts.Find(s => s.Uid.Id == LocalOutlawId);
                var b = contacts.Find(s => s.Uid.Id == ForeignOutlawId);
                (a.Position, b.Position) = (b.Position, a.Position);
                Check(GuardTarget(Step(previous, 0)) == chosen, "На следующем ходу патруль сменил цель погони");
                return;
            }
            throw new InvalidOperationException("В серии новых назначений патруль всегда выбирал одну цель");
        }

        // Воспроизводим тот же выбор точки C и задаём выход к B точно по курсу либо строго с обратной стороны.
        private static void VerifyPatrol(bool reverse)
        {
            var start = World();
            var ship = start.Systems[0].State.Ships[0];
            ship.Work = new ShipWork { Behavior = EShipBehavior.Patrol };
            ship.Stats = new ShipStats { Hp = 420, MetricSpeed = 30, WarpSpeed = 30, Agility = 1, Acceleration = 2 };
            var nextPoint = Step(start, -1).Systems[0].State.Ships[0].Work.Current.Order.Point;
            var direction = nextPoint.normalized * (reverse ? -1f : 1f);
            var point = direction * SimulationConsts.WarpExitRadiusMetric;
            ship.Rotation = Quaternion.LookRotation(Vector3.forward, direction);
            ship.CurrentSpeed = ShipSpeed.GetWarpSpeed(ship);
            ship.Warp = new ShipWarpState { Phase = EShipWarpPhase.Warp, LockedDirection = direction,
                HasWarpDestination = true, WarpDestination = point, RemainingTurns = 1 };
            ship.Work.Mission.Order = ShipOrder.Move(point);
            ship.Work.Mission.Command = new ShipCommand { Type = ECommandType.Move, Point = point, Status = ECommandStatus.Running };

            var path = new ShipTurnPlayback();
            var world = Step(start, 0, playback: path);
            var first = world.Systems[0].State.Ships[0];
            var remote = Step(start, -1).Systems[0].State.Ships[0];
            float max = ShipSpeed.GetMetricMaxSpeed(ship);
            Check(first.Work.CompletedOn == world.Turn && first.Work.Current.Command.Point == nextPoint &&
                first.CurrentSpeed == max && remote.Position == first.Position &&
                remote.Work.Current.Command.Point == nextPoint, "При выходе из варпа нет движения к новой точке");
            int steps = SimulationConsts.LocalStepsPerTurn;
            // При манёвренности 1 рад/с крейсеру нужны два хода на разворот на 180 градусов.
            int turns = reverse ? 2 : 0;
            for (int turn = 0; turn < turns; turn++)
            {
                if (turn > 0) world = Step(world, 0, playback: path);
                var moving = world.Systems[0].State.Ships[0];
                Check(moving.Warp.Phase == EShipWarpPhase.Metric && moving.CurrentSpeed == max &&
                    moving.Work.Current.Command.Point == nextPoint, "Потеря скорости или цели на развороте");
                for (int i = 1; i <= steps; i++)
                {
                    path.Seek(i == steps ? 1d : (i - 0.5d) / steps);
                    var a = path.Previous[0];
                    var b = path.Current[0];
                    float angle = Quaternion.Angle(a.Rotation, b.Rotation);
                    Check(Mathf.Abs(Vector3.Distance(a.Position, b.Position) - max * SimulationConsts.LocalStepSeconds) < 0.00004f &&
                        angle < 1.2f && (turn > 0 || angle > 1f), $"Остановка или рывок на шаге {i}");
                }
            }
            var charging = reverse ? Step(world, 0).Systems[0].State.Ships[0] : first;
            Check(charging.Warp.Phase == EShipWarpPhase.Charging && charging.Warp.WarpDestination == nextPoint &&
                charging.CurrentSpeed == max, "Пропущена первая граница зарядки");
        }

        private static void VerifyLimit()
        {
            int count = 0;
            while (count < ThinkerConsts.BlockLimit) RouteProgram.Enter(ref count, PlayerShipId, 1);
            try { RouteProgram.Enter(ref count, PlayerShipId, 1); }
            catch (InvalidOperationException) { return; }
            throw new InvalidOperationException($"Пропущен блок {ThinkerConsts.BlockLimit + 1}");
        }
    }
}
