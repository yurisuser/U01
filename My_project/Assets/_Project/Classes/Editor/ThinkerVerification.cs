using System;
using System.Collections.Generic;
using System.Threading;
using _Project.Items;
using _Project.Scripts.Const;
using _Project.Scripts.Core;
using _Project.Scripts.Galaxy.Data;
using _Project.Scripts.NPC.Fraction;
using _Project.Scripts.Ships;
using _Project.Scripts.Simulation;
using _Project.Scripts.Simulation.Jump;
using _Project.Scripts.Stations;
using _Project.Scripts.Thinker;
using UnityEditor;
using UnityEngine;

namespace _Project.Scripts.Editor
{
    public static class ThinkerVerification
    {
        private static readonly ItemKey Goods = new(ItemType.Item, 1);

        [MenuItem("Tools/Tests/Verify Thinker")]
        public static void Run()
        {
            VerifyDirect(0);
            VerifyDirect(-1);
            VerifyTrip(0);
            VerifyTrip(-1);
            VerifyShortage();
            VerifyRecalculation();
            VerifyJump();
            VerifyInterstellarTrip(0);
            VerifyInterstellarTrip(-1);
            VerifyBlockedEscape();
            VerifyAssignment();
            VerifyNextAssignment();
            VerifyDoublePurchase();
            VerifyPatrol(30f, reverse: true);
            VerifyPatrol(250f, reverse: true); // К концу торможения старая точка уже за радаром.
            VerifyPatrol(30f, reverse: false);
            VerifyLimit();
            Debug.Log("THINKER_VERIFICATION_PASS");
        }

        private static void Check(bool success, string reason)
        {
            if (!success) throw new InvalidOperationException(reason);
        }

        private static Ship Transport(int id, Fraction owner)
        {
            return new Ship(new UID(EntityType.Ship, id), default, owner, EShipType.Transport, Vector3.zero,
                Quaternion.identity, 100, 0, 1000, 6, true, 100, 1, "transport", 100);
        }

        private static Station Port(int id, Fraction owner, int amount)
        {
            var storage = new StorageModuleState();
            storage.Cargo.Add(Goods, amount);
            var trade = new TradeModuleState();
            trade.OrdersSell.Add(Goods, new OrderSell { Key = Goods, Amount = amount, Price = 2 });
            return new Station
            {
                Uid = new UID(EntityType.Station, id), Owner = owner,
                Modules = new[]
                {
                    new StationModule { Type = EStationModuleType.Storage, State = storage },
                    new StationModule { Type = EStationModuleType.Trade, State = trade },
                    new StationModule { Type = EStationModuleType.Dock, State = new DockModuleState(),
                        Data = new DockModuleData { DockingRange = 0.1f } }
                }
            };
        }

        internal static WorldSnapshot World(int stock = 100)
        {
            var player = new Fraction(1, "player", 0, 0, null, EFractionTypes.Player, 300);
            var npc = new Fraction(2, "seller", 0, 0, null, EFractionTypes.Regular, 0);
            var a = Port(1, npc, stock);
            var b = Port(2, player, 0);
            b.Position = Vector3.up;
            var ship = Transport(42, player);
            ship.Work.Mission.Order = ShipOrder.Deliver(1, 2, Goods, 100);
            var system = new StarSys { OwnerFrac = player, State = new LocalSysRuntimeContext(),
                Stations = new[] { a, b }, links = new[] { 1 }, PlanetSysArr = new[]
                {
                    new PlanetSys { Moons = new[] { new Moon { ResourceDeposits = new ResourceDeposit[1] } } }
                } };
            system.State.Ships.Add(ship);
            var second = new StarSys { OwnerFrac = player, State = new LocalSysRuntimeContext(),
                Stations = new[] { Port(3, npc, 100) }, GalaxyPosition = Vector3.right, links = new[] { 0 } };
            return new WorldSnapshot { Turn = 17, Systems = new[] { system, second } };
        }

        private static DockModuleState Dock(WorldSnapshot world, int station, int system = 0) =>
            (DockModuleState)world.Systems[system].Stations[station].Modules[2].State;

        private static void Finish(TurnCalculation calc)
        {
            calc.CloseInput();
            Check(SpinWait.SpinUntil(calc.TryCompleteTurn, TimeSpan.FromSeconds(10)), "Расчёт не завершён");
            Check(calc.TryCompleteTurn(), "Результат не удержан");
        }

        private static WorldSnapshot Step(WorldSnapshot source, int local, WorldSnapshot buffer = null,
            ShipTurnPlayback playback = null)
        {
            var target = buffer ?? new WorldSnapshot();
            using var calc = new TurnCalculation();
            calc.PrepareTurn(source, target, local, playback ?? new ShipTurnPlayback(), null);
            Finish(calc);
            return target;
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
                    if (entry.Command == CommandType.Buy) buys++;
                    if (entry.Command == CommandType.Unload) deliveries++;
                }
            }
            Check(buys == 1 && deliveries == 1 && world.Systems[0].Stations[1].Cargo.Used == 100 &&
                Dock(world, 1).DockedShips[0].Work.CompletedOn == 23, "Рейс без прерываний");
        }

        private static void VerifyTrip(int local)
        {
            var start = World();
            var purchased = Step(start, local);
            Check(purchased.Systems[0].OwnerFrac.Money == 100 && Dock(purchased, 0).DockedShips[0].Cargo.Used == 100,
                "Стыковка и точная покупка должны пройти в 18");
            Check(start.Systems[0].OwnerFrac.Money == 300 && start.Systems[0].Stations[0].Cargo.Used == 100 &&
                start.Systems[0].State.Ships[0].Cargo.Used == 0, "Изменён принятый снимок");
            Check(!ReferenceEquals(start.Systems[0].PlanetSysArr[0].Moons[0].ResourceDeposits,
                purchased.Systems[0].PlanetSysArr[0].Moons[0].ResourceDeposits), "Общие недра луны");
            var flight = Step(purchased, local);
            var pirate = Transport(90, flight.Systems[0].Stations[0].Owner);
            pirate.Work.Behavior = ShipBehavior.Pirate;
            pirate.Work.Mission.Order = new ShipOrder { Type = OrderType.Attack, TargetId = 42 };
            pirate.Equipment.Init(1);
            pirate.Equipment.W0.Weapon = new WeaponEntity { Damage = 10, Range = 5 };
            flight.Systems[0].State.Ships.Add(pirate);
            var patrol = Transport(91, flight.Systems[0].OwnerFrac);
            patrol.Work.Behavior = ShipBehavior.Guard;
            flight.Systems[0].State.Ships.Add(patrol);
            var other = Transport(43, flight.Systems[0].OwnerFrac);
            other.Position = Vector3.left * 1000;
            other.Work.Mission.Order = ShipOrder.Deliver(1, 2, Goods, 37);
            flight.Systems[0].State.Ships.Add(other);
            var attack = Step(flight, local, start);
            var victim = attack.Systems[0].State.Ships.Find(s => s.Uid.Id == 42);
            Check(attack.Turn == 20 && victim.Stats.Hp == 90 && !victim.Work.Escaping &&
                victim.Position == Vector3.up && attack.Systems[0].State.Signals.Count == 1, "Атака в 20");
            var refuge = Step(attack, local, purchased);
            Check(Dock(refuge, 1).DockedShips[0].Work.Escaping, "Спасение в доке B в 21");
            Check(refuge.Systems[0].State.Ships.Find(s => s.Uid.Id == 91).Work.Mission.Order.Type == OrderType.Investigate,
                "Патруль не принял вызов");
            Check(Dock(refuge, 1).DockedShips[0].Stats.Hp == 90, "Урон во время стыковки");
            Check(!other.Work.Escaping && refuge.Systems[0].State.Ships.Find(s => s.Uid.Id == 43)
                .Work.Current.Command.Type == CommandType.Move, "Прерывание чужой задачи");
            VerifySave(refuge, local);
            var unload = Step(refuge, local, flight);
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
            Check(SpinWait.SpinUntil(() => { turns.Tick(0); return turns.CanSave; }, TimeSpan.FromSeconds(10)),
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
            var before = refuge.Systems[0].State.Ships.Find(s => s.Uid.Id == 43);
            var after = restored.Galaxy[0].State.Ships.Find(s => s.Uid.Id == 43);
            Check(!after.Work.Escaping && after.Work.Mission.Order.Amount == 37 &&
                after.Work.Mission.Command.Type == CommandType.Move && after.Position == before.Position &&
                after.Work.Mission.Step == before.Work.Mission.Step && after.Work.Mission.Order.TargetId == 1 &&
                Dock(restored.Current, 1).DockedShips[0].Work.Mission.Order.Amount == 100,
                "У двух транспортов перепутались параметры или прогресс рейса");
            restored.SetRequestedRunMode(Core.GameState.ERunMode.Step);
            loaded.Tick(0);
            Check(restored.CurrentTurnNumber == 22 && restored.Galaxy[0].Stations[1].Cargo.Used == 100 &&
                restored.Current.Events.FindAll(e => e.Command == CommandType.Unload).Count == 1 &&
                restored.Current.Events.TrueForAll(e => e.Command != CommandType.Dock) &&
                restored.Galaxy[0].OwnerFrac == Dock(restored.Current, 1).DockedShips[0].Owner &&
                restored.Galaxy[0].OwnerFrac.Money == 100, "Неверная сделка после загрузки");
            loaded.Tick(1);
            Check(SpinWait.SpinUntil(() => { loaded.Tick(0); return loaded.CanSave; }, TimeSpan.FromSeconds(10)),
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
            Check(ship.Work.Mission.Command.Status == CommandStatus.Failed && ship.Work.Mission.Command.Available == 60 &&
                ship.Owner.Money == 300 && ship.Cargo.Used == 0 && next.Systems[0].Stations[0].Cargo.Used == 60,
                "Частичная покупка при нехватке товара");
            Check(Dock(Step(next, 0), 0).DockedShips[0].Work.Failure != null, "Потеряна причина отказа");
        }

        private static void VerifyRecalculation()
        {
            var source = World();
            var second = Transport(43, source.Systems[0].OwnerFrac);
            second.Work.Mission.Order = ShipOrder.Deliver(3, 2, Goods, 100);
            source.Systems[1].State.Ships.Add(second);
            var next = new WorldSnapshot();
            using var calc = new TurnCalculation();
            calc.PrepareTurn(source, next, 0, new ShipTurnPlayback(), null);
            Finish(calc);
            var remote = Dock(next, 0, 1).DockedShips[0]; // Сравним с тем же кораблём после пересчёта.
            Check(Dock(next, 0).DockedShips[0].Cargo.Used == 100 && remote.Cargo.Used == 0, "Приоритет по снимку");
            calc.Revise(new Dictionary<int, ShipOrder> { [42] = new ShipOrder { Type = OrderType.Hold } });
            Finish(calc);
            Check(remote == Dock(next, 0, 1).DockedShips[0] && remote.Cargo.Used == 100 &&
                remote.Owner.Money == 100 && next.Systems[0].Stations[0].Cargo.Used == 100 &&
                next.Systems[0].State.Ships[0].Cargo.Used == 0, "Пересчёт общего счёта");
            source.Systems[0].State.Ships[0].Work.Mission.Order = new ShipOrder { Type = OrderType.Hold };
            var baseline = Step(source, 0);
            Check(remote.Owner.Money == baseline.Systems[0].OwnerFrac.Money &&
                Dock(baseline, 0, 1).DockedShips[0].Cargo.Used == remote.Cargo.Used &&
                baseline.Systems[1].Stations[0].Cargo.Used == next.Systems[1].Stations[0].Cargo.Used &&
                baseline.Events.Count == next.Events.Count, "Пересчёт расходится с прямым прогоном");
        }

        private static void VerifyJump()
        {
            var start = World();
            var ship = start.Systems[0].State.Ships[0];
            Check(JumpPoint.TryCreate(start.Systems, 0, 1, out var gate), "Нет ворот");
            ship.Position = gate.Center;
            ship.Work.Mission.Order = new ShipOrder { Type = OrderType.Jump, TargetSystem = 1 };
            using (var calc = new TurnCalculation())
            {
                var cancelled = new WorldSnapshot();
                calc.PrepareTurn(start, cancelled, 0, new ShipTurnPlayback(), null);
                Finish(calc);
                calc.Revise(new Dictionary<int, ShipOrder> { [42] = new ShipOrder { Type = OrderType.Hold } });
                Finish(calc);
                Check(cancelled.Transit.Count == 0 && cancelled.Systems[0].State.Ships.Count == 1,
                    "Прыжок не отменён до публикации");
            }
            var transit = Step(start, 0);
            Check(transit.Transit.Count == 1 && transit.Systems[0].State.Ships.Count == 0, "Двойная отправка");
            for (int day = 0; day < Const.ContinuumConsts.JumpDurationTurns; day++) transit = Step(transit, 1);
            Check(transit.Transit.Count == 0 && transit.Systems[1].State.Ships.Count == 1 &&
                transit.Systems[1].State.Ships[0].Work.Current.Command.Status == CommandStatus.Success, "Прибытие");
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
                    seen += world.Systems[n].State.Ships.FindAll(vessel => vessel.Uid.Id == 42).Count;
                    for (int j = 0; j < world.Systems[n].Stations.Length; j++)
                        seen += Dock(world, j, n).DockedShips.FindAll(vessel => vessel.Uid.Id == 42).Count;
                }
                foreach (var entry in world.Transit)
                {
                    if (entry.Ship.Uid.Id != 42) continue;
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
            ship.Work.Mission.Order = new ShipOrder { Type = OrderType.Hold };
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
                active.Work.Escape.Command.Status == CommandStatus.Failed &&
                active.Work.Mission.Order.Type == OrderType.Hold, "Повторная атака сбросила исходную задачу");
            var fallback = Step(blocked, 0);
            active = fallback.Systems[0].State.Ships[0];
            Check(active.Work.Escaping && active.Work.Escape.Order.TargetSystem < 0, "Нет ухода в открытый космос");
            active = Step(fallback, 0).Systems[0].State.Ships[0];
            Check(!active.Work.Escaping && active.Work.Mission.Order.Type == OrderType.Hold,
                "После окончания агро забыта основная задача");
        }

        private static void VerifyAssignment()
        {
            var start = World();
            var ship = start.Systems[0].State.Ships[0];
            ship.Work = new ShipWork { SupervisorId = 2, Behavior = ShipBehavior.Supply };
            var other = Transport(43, ship.Owner);
            other.Work = ship.Work;
            start.Systems[1].State.Ships.Add(other);
            var demand = (TradeModuleState)start.Systems[0].Stations[1].Modules[1].State;
            demand.OrdersBuy[Goods] = new OrderBy { Key = Goods, Amount = 100, Price = 3 };
            foreach (int local in new[] { -1, 0, 1 })
            {
                var result = Step(start, local);
                Check(Dock(result, 0).DockedShips[0].Uid.Id == 42 &&
                    result.Systems[1].State.Ships[0].Work.Mission.Order.Type == OrderType.None,
                    "Потребность станции распределена повторно");
            }
        }

        private static void VerifyNextAssignment()
        {
            var start = World(200);
            start.Systems[0].State.Ships[0].Work.SupervisorId = 2;
            start.Systems[0].State.Ships[0].Work.Behavior = ShipBehavior.Supply;
            while (start.Turn < 22) start = Step(start, -1);

            var inbound = Transport(43, start.Systems[0].OwnerFrac);
            inbound.Work = new ShipWork { SupervisorId = 2, Behavior = ShipBehavior.Supply };
            inbound.Work.Mission.Order = ShipOrder.Deliver(3, 2, Goods, 40);
            inbound.Work.Mission.Command = new ShipCommand { Type = CommandType.Buy, Status = CommandStatus.Success };
            inbound.Work.Mission.Step = 2;
            inbound.Cargo.Add(Goods, 40);
            Dock(start, 0, 1).DockedShips.Add(inbound);
            Dock(start, 0, 1).Occupied.Add(inbound.Uid);
            var market = (TradeModuleState)start.Systems[0].Stations[1].Modules[1].State;
            market.OrdersBuy[Goods] = new OrderBy { Key = Goods, Amount = 100, Price = 3 };
            foreach (int local in new[] { -1, 0, 1 })
            {
                var next = Step(start, local);
                var first = next.Systems[0].State.Ships.Find(s => s.Uid.Id == 42);
                var second = next.Systems[1].State.Ships.Find(s => s.Uid.Id == 43);
                Check(first != null && first.Work.CompletedOn == 23 && first.Work.Mission.Order.Amount == 60 &&
                    first.Work.Mission.Order.TargetId == 1 && second != null && second.Cargo.Used == 40 &&
                    second.Work.Mission.Order.TargetId == 3 && second.Work.Mission.Order.Amount == 40,
                    "Станция должна учитывать только предстоящие поставки");
            }
        }

        private static void VerifyDoublePurchase()
        {
            var start = World();
            var first = start.Systems[0].State.Ships[0];
            var other = Transport(43, first.Owner);
            other.Work.Mission.Order = ShipOrder.Deliver(1, 2, Goods, 40);
            start.Systems[0].State.Ships.Add(other);
            foreach (int local in new[] { 0, -1 })
            {
                var result = Step(start, local);
                var ships = Dock(result, 0).DockedShips;
                Check(ships.Count == 2 && ships.FindAll(s => s.Work.Current.Command.Status == CommandStatus.Success).Count == 1,
                    "Двойная продажа остатка");
                int sold = ships[0].Cargo.Used + ships[1].Cargo.Used;
                Check((sold == 40 || sold == 100) && result.Systems[0].Stations[0].Cargo.Used == 100 - sold &&
                    result.Systems[0].OwnerFrac.Money == 300 - sold * 2, "Неверные остатки при двух заявках");
            }
        }

        // Воспроизводим тот же выбор точки C и задаём выход к B точно по курсу либо строго с обратной стороны.
        private static void VerifyPatrol(float exitSpeed, bool reverse)
        {
            var start = World();
            var ship = start.Systems[0].State.Ships[0];
            ship.Work = new ShipWork { Behavior = ShipBehavior.Patrol };
            ship.Stats = new ShipStats { Hp = 420, MetricSpeed = 30, WarpSpeed = 30, Agility = 1, Acceleration = 2 };
            var nextPoint = Step(start, -1).Systems[0].State.Ships[0].Work.Current.Order.Point;
            var direction = nextPoint.normalized * (reverse ? -1f : 1f);
            var point = direction * SimulationConsts.WarpExitRadiusMetric;
            ship.Rotation = Quaternion.LookRotation(Vector3.forward, direction);
            ship.CurrentSpeed = exitSpeed;
            ship.Warp = new ShipWarpState { Phase = EShipWarpPhase.Warp, LockedDirection = direction,
                HasWarpDestination = true, WarpDestination = point };
            ship.Work.Mission.Order = ShipOrder.Move(point);
            ship.Work.Mission.Command = new ShipCommand { Type = CommandType.Move, Point = point, Status = CommandStatus.Running };

            var path = new ShipTurnPlayback();
            var world = Step(start, 0, playback: path);
            var brake = world.Systems[0].State.Ships[0];
            var remote = Step(start, -1).Systems[0].State.Ships[0];
            float max = ShipSpeed.GetMetricMaxSpeed(ship);
            Check(brake.Warp.Phase == EShipWarpPhase.MetricBrake && brake.Work.CompletedOn == world.Turn &&
                brake.Work.Current.Command.Point == nextPoint && brake.CurrentSpeed == max &&
                remote.Position == brake.Position && remote.Work.Current.Command.Point == nextPoint,
                "Торможение и новое поручение должны совпадать на обеих картах");
            int steps = SimulationConsts.LocalStepsPerTurn;
            for (int i = 1; i <= steps; i++)
            {
                path.Seek(i == steps ? 1d : (i - 0.5d) / steps);
                float t = (float)i / steps;
                float distance = (exitSpeed + Mathf.Lerp(exitSpeed, max, t)) * 0.5f * t * SimulationConsts.GlobalStepSeconds;
                Check(Vector3.Distance(path.Current[0].Position, direction * distance) < 0.001f &&
                    Vector3.Dot(path.Current[0].Rotation * Vector3.up, direction) > 0.99999f,
                    $"Неверный курс или скорость торможения на шаге {i}");
            }

            // При манёвренности 1 рад/с крейсеру нужны два хода на разворот на 180 градусов.
            int turns = reverse ? 2 : 0;
            for (int turn = 0; turn < turns; turn++)
            {
                world = Step(world, 0, playback: path);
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
            var charging = Step(world, 0).Systems[0].State.Ships[0];
            Check(charging.Warp.Phase == EShipWarpPhase.Charging && charging.Warp.WarpDestination == nextPoint &&
                charging.CurrentSpeed == max, "Пропущена первая граница зарядки");
        }

        private static void VerifyLimit()
        {
            int count = 0;
            while (count < 200) RouteProgram.Enter(ref count, 42, 1);
            try { RouteProgram.Enter(ref count, 42, 1); }
            catch (InvalidOperationException) { return; }
            throw new InvalidOperationException("Пропущен блок 201");
        }
    }
}
