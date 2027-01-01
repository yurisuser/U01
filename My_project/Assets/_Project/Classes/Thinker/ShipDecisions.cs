using System;
using System.Collections.Generic;
using UnityEngine;
using _Project.Scripts.Const;
using _Project.Scripts.Galaxy.Config;
using _Project.Scripts.Ships;
using _Project.Scripts.Simulation.Ships.Movement;
using _Project.Scripts.Stations;

namespace _Project.Scripts.Thinker
{
    internal static class ShipDecisions
    {
        // Доступ проверяет ядро. Здесь отклоняем невозможную постановку до любых изменений задачи.
        internal static bool CanAssign(Ship ship, ShipOrder order)
        {
            switch (order.Type)
            {
                case EOrderType.Attack:
                    if (order.TargetId <= 0 || order.TargetId == ship.Uid.Id) return false;
                    for (int i = 0; i < ship.Equipment.WeaponSlotsCount; i++)
                        if (ship.Equipment.GetWeaponSlot(i).Weapon.Damage > 0) return true;
                    return false;
                case EOrderType.Deliver:
                case EOrderType.Trade:
                    return !order.LoadFromHome && order.TargetId >= 0 && order.DestinationId > 0 && !order.Goods.IsEmpty && order.Amount > 0;
                case EOrderType.Jump:
                    return order.TargetSystem >= 0;
                case EOrderType.Hold:
                case EOrderType.Move:
                    return true;
                default:
                    return false; // Внутренние реакции Думателя не являются приказами игрока.
            }
        }

        // Результат N принадлежит прежней вершине. Даже завершённая задача снимается только один раз.
        internal static bool TryEdit(Ship ship, int turn, EOrderEdit edit, ShipOrder order)
        {
            ref var work = ref ship.Work;
            if (edit == EOrderEdit.Remove && work.Mission.Order.Type == EOrderType.None) return false;
            bool finished = Consume(ref work, turn + 1); // Тот же номер обработки результата N, что и при обычном Plan.
            if (edit == EOrderEdit.Remove)
            {
                if (!finished) work.Pop();
                return true;
            }
            if (edit == EOrderEdit.Add || finished)
            {
                work.Mission.ArmedResistance = false; // Право довести бой до конца действует только в непрерывной погоне.
                work.Suspend();
            }
            work.Mission = RouteProgram.Start(order);
            work.Mission.Starting = true;
            return true;
        }

        // Свободный транспорт может запросить работу сразу после выгрузки или продажи.
        internal static bool RequestsSupply(Ship ship, TurnIndex index)
        {
            ref var work = ref ship.Work;
            if (!ship.IsActive || work.Behavior != EShipBehavior.Supply || work.Escaping || work.Suspended != null ||
                work.RetryAt > index.Source.Turn + 1 || index.IsPlayerShip(ship)) return false;
            var task = work.Mission;
            return task.Order.Type == EOrderType.None || (task.Command.Type is ECommandType.Unload or ECommandType.Sell &&
                task.Command.Status == ECommandStatus.Success);
        }

        public static void Plan(Ship ship, int system, TurnIndex index, Dictionary<int, ShipOrder> assigned)
        {
            int turn = index.Source.Turn + 1;
            ref var work = ref ship.Work;
            int id = ship.Uid.Id;
            bool automatic = !index.IsPlayerShip(ship);
            if (work.Behavior == EShipBehavior.Trade) work.TradeCenter ??= system;
            int count = 0;
            RouteProgram.Enter(ref count, id, turn);
            // Сначала завершаем варп. Радар и обычный выбор работы действуют с первого хода в метрике.
            ShipWarpProcessor.AdvancePhase(ship);
            if (automatic && work.Patrolling &&
                work.Mission.Command.Type == ECommandType.Move && work.Mission.Command.Status == ECommandStatus.Running &&
                ship.Warp.Phase == EShipWarpPhase.Metric &&
                Vector3.Distance(ship.Position, work.Mission.Order.Point) <= ThinkerConsts.DetectionRadius)
                work.Mission.Command.Status = ECommandStatus.Success;

            // Учитываем результат до выбора следующего поручения.
            if (work.Escaping)
            {
                if (EscapeCompleted(ship))
                {
                    work.EscapedOn = turn;
                    work.Escape = default;
                }
                else if (work.Escape.Command.Status == ECommandStatus.Failed)
                    work.Escape = Escape(ship, system, index,
                        work.Escape.Order.TargetId > 0 ? ECommandType.Dock : ECommandType.Jump);
            }
            else Consume(ref work, turn);

            if (assigned.TryGetValue(id, out var job)) work.Mission = RouteProgram.Start(job);
            bool starting = work.Mission.Starting;
            if (starting)
            {
                work.Mission.Starting = false;
                work.Failure = null;
                if (ship.Warp.Phase == EShipWarpPhase.Metric) ship.Warp = default;
            }

            // Сначала проверяем прежнюю цель. Потеря контакта с ней не должна скрыть новое нападение.
            Ship contact = null;
            if (!work.Escaping && work.Mission.AttackRule != EAttackRule.None)
                contact = ReviewGuardAttack(ship, system, index);

            // Личную цель выбирает игрок. У наёмного пилота и автопилота действует самосохранение.
            if (automatic && !work.Escaping && work.AttackedOn > 0 && work.AttackedOn == turn - 1 &&
                index.DockOf(ship) == 0)
            {
                if (ship.Type == EShipType.Transport)
                {
                    if (work.Mission.AttackRule != EAttackRule.None) work.Pop(); // Бой прерван спасением.
                    work.Escape = Escape(ship, system, index, ECommandType.None);
                }
                else if (!starting) Defend(ship, system, index);
            }

            if (automatic && !starting && !work.Escaping && work.Behavior == EShipBehavior.Guard &&
                work.Mission.Order.Type == EOrderType.Move && index.Source.Systems[system].State.Signals.Count > 0)
                work.Pop(); // Обычный патруль уступает место вызову.

            if (automatic && !starting && !work.Escaping && work.Mission.Order.Type == EOrderType.None && turn >= work.RetryAt)
            {
                work.Mission = RouteProgram.Start(DefaultOrder(ship, system, index, ref count));
                if (work.Behavior == EShipBehavior.Guard && work.Mission.Order.Type == EOrderType.Attack)
                    work.Mission.AttackRule = EAttackRule.Outlaw;
                if (work.Mission.Order.Type == EOrderType.None) work.RetryAt = turn + ThinkerConsts.RetryTurns;
            }
            ref var frame = ref (work.Escaping ? ref work.Escape : ref work.Mission);
            if (frame.Order.Type == EOrderType.None) return;
            if (frame.Order.Type == EOrderType.Attack && frame.Command.Status == ECommandStatus.Failed) return;
            frame.Command = Next(ship, system, index, ref frame, ref count, contact);
        }

        private static void Defend(Ship ship, int system, TurnIndex index)
        {
            ref var work = ref ship.Work;
            if (work.Behavior != EShipBehavior.Guard)
            {
                work.Mission = RouteProgram.Start(new ShipOrder { Type = EOrderType.Attack, TargetId = work.AttackerId });
                return;
            }
            // Действующая самооборона не прерывается другой реакцией того же приоритета.
            if (work.Mission.AttackRule == EAttackRule.SelfDefense) return;
            var response = GuardTarget(ship, system, index, defending: true);
            if (response.Type == EOrderType.Attack)
                work.Mission = new TaskFrame { Order = response, AttackRule = EAttackRule.SelfDefense };
        }

        // Для самообороны нужны выстрелы в N. Старые угрозы и ответ уже преследуемой цели не меняют задачу.
        private static ShipOrder GuardTarget(Ship guard, int system, TurnIndex index, bool defending)
        {
            var sector = index.Source.Systems[system];
            if (!defending && sector.OwnerFrac == null) return default;
            int id = guard.Uid.Id;
            List<ShipOrder> targets = null;
            foreach (var other in sector.State.Ships)
            {
                int target = other.Uid.Id;
                if (target == id || !Visible(guard, other)) continue;
                if (defending)
                {
                    if (!index.FiredAt(target, id)) continue;
                    var order = guard.Work.Mission.Order;
                    if (order.Type == EOrderType.Attack && order.TargetId == target) continue;
                }
                else if (!LocalLaw.IsOutlaw(other, sector, index.Source.Turn + 1)) continue;
                (targets ??= new List<ShipOrder>()).Add(new ShipOrder { Type = EOrderType.Attack, TargetId = target });
            }
            int operation = defending ? ThinkerConsts.GuardDefenseSeed : ThinkerConsts.GuardTargetSeed;
            return targets == null ? default : OrderChoice.Pick(targets, index.Source.Turn + 1, id, operation);
        }

        // Координаты в снимке N сами по себе не дают патрулю контакт.
        private static Ship ReviewGuardAttack(Ship guard, int system, TurnIndex index)
        {
            ref var pursuit = ref guard.Work.Mission;
            var sector = index.Source.Systems[system];
            foreach (var other in sector.State.Ships)
            {
                if (other.Uid.Id != pursuit.Order.TargetId || !Visible(guard, other)) continue;
                bool defending = pursuit.AttackRule == EAttackRule.SelfDefense && guard.Threats.ContainsKey(other.Uid.Id);
                bool enforcing = sector.OwnerFrac != null && LocalLaw.LawfulFire(guard, other, sector, index.Source.Turn + 1);
                if (guard.Work.Behavior == EShipBehavior.Guard && (defending || enforcing)) return other;
                guard.Work.Pop(); // Отмена без успеха, ошибки и задержки перед выбором следующей работы.
                return null;
            }
            // Сохраняем приказ и результат до Consume. Право на новый бой не переносим.
            pursuit = new TaskFrame { Order = pursuit.Order, Command = Fail("Цель потеряна") };
            return null;
        }

        private static bool Visible(Ship guard, Ship other) => other.IsActive &&
            (guard.Position - other.Position).sqrMagnitude <= ThinkerConsts.DetectionRadius * ThinkerConsts.DetectionRadius;

        private static bool Consume(ref ShipWork work, int turn)
        {
            ref var task = ref work.Mission;
            var command = task.Command;
            if (command.Status == ECommandStatus.Failed)
            {
                work.Failure = command.Reason;
                work.Pop();
                return true;
            }
            if (command.Status != ECommandStatus.Success) return false;
            task.Command = default;
            if (command.Type == ECommandType.Undock) return false;
            if (task.Order.IsRoute)
            {
                // Перелёт между системами не завершает ветку прибытия к станции.
                if (command.Type == ECommandType.Jump) return false;
                task.Step++;
                if (RouteProgram.At(task.Step, task.Order) != ECommandType.None) return false;
            }
            work.Pop();
            work.CompletedOn = turn;
            work.Failure = null;
            return true;
        }

        // Условие завершения можно поменять независимо от команды движения.
        private static bool EscapeCompleted(Ship ship)
        {
            var command = ship.Work.Escape.Command;
            return ship.Threats.Count == 0 || (command.Status == ECommandStatus.Success &&
                (command.Type == ECommandType.Dock || command.Type == ECommandType.Jump));
        }

        private static TaskFrame Escape(Ship ship, int system, TurnIndex index, ECommandType failed)
        {
            var order = new ShipOrder { Type = EOrderType.Escape, TargetSystem = -1,
                Point = ship.Position + Vector3.up * SimulationConsts.SpawnRadius };
            float best = float.PositiveInfinity;
            foreach (var station in index.Source.Systems[system].Stations ?? Array.Empty<Station>())
            {
                float distance = (station.Position - ship.Position).sqrMagnitude;
                if (failed != ECommandType.None || station.Module<DockModuleState>() == null || distance >= best) continue;
                best = distance;
                order.TargetId = station.Uid.Id;
                order.Point = station.Position;
            }
            if (order.TargetId == 0 && failed != ECommandType.Jump)
                foreach (int next in index.Source.Systems[system].links ?? Array.Empty<int>())
                {
                    if (!Simulation.Jump.JumpPoint.TryCreate(index.Source.Systems, system, next, out var gate)) continue;
                    float distance = (gate.Center - ship.Position).sqrMagnitude;
                    if (distance >= best) continue;
                    best = distance;
                    order.TargetSystem = next;
                }
            return new TaskFrame { Order = order };
        }

        private static ShipOrder DefaultOrder(Ship ship, int system, TurnIndex index, ref int count)
        {
            var state = index.Source.Systems[system].State;
            var behavior = ship.Work.Behavior;
            if (behavior == EShipBehavior.Idle || behavior == EShipBehavior.Supply) return default;
            if (behavior == EShipBehavior.Trade) return FreeTradePlanner.Choose(ship, system, index);
            if (behavior == EShipBehavior.Guard)
            {
                foreach (var signal in state.Signals)
                    if (signal.Expires > index.Source.Turn)
                        return new ShipOrder { Type = EOrderType.Investigate, TargetId = signal.VictimId, Point = signal.Point };

                var target = GuardTarget(ship, system, index, defending: false);
                if (target.Type == EOrderType.Attack) return target;
            }
            else if (behavior == EShipBehavior.Pirate)
                foreach (var other in state.Ships)
                {
                    if (other.Uid.Id == ship.Uid.Id || other.Owner == ship.Owner) continue;
                    if (other.Type == EShipType.Transport && Vector3.Distance(ship.Position, other.Position) <= ThinkerConsts.DetectionRadius)
                        return new ShipOrder { Type = EOrderType.Attack, TargetId = other.Uid.Id };
                }

            // Маршрут воспроизводится без расхода общего генератора при пересчёте.
            var random = new System.Random(unchecked(ship.Uid.Id * ThinkerConsts.SeedMultiplier ^ index.Source.Turn));
            if (behavior == EShipBehavior.Patrol)
            {
                // Новая точка обхода должна быть за пределами текущего охвата.
                Vector3 point;
                do
                {
                    RouteProgram.Enter(ref count, ship.Uid.Id, index.Source.Turn + 1);
                    float angle = (float)random.NextDouble() * 2f * Mathf.PI;
                    float radius = Mathf.Sqrt((float)random.NextDouble()) * OrbitMath.PlanetOrbitIndexToUnits(ThinkerConsts.PatrolOrbit);
                    point = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f) * radius;
                } while (Vector3.Distance(ship.Position, point) <= ThinkerConsts.DetectionRadius);
                return ShipOrder.Move(point);
            }

            float axis() => (float)(random.NextDouble() * 2 - 1) * SimulationConsts.SpawnRadius;
            return ShipOrder.Move(new Vector3(axis(), axis(), 0));
        }

        private static ShipCommand Next(Ship ship, int system, TurnIndex index, ref TaskFrame task, ref int count, Ship contact)
        {
            var order = task.Order;
            int dock = index.DockOf(ship);
            while (true)
            {
                RouteProgram.Enter(ref count, ship.Uid.Id, index.Source.Turn + 1);
                int target = order.TargetId;
                if (order.Type == EOrderType.Hold) return Running(ECommandType.Hold);
                if (order.Type == EOrderType.Attack)
                {
                    if (dock != 0) return Running(ECommandType.Undock, dock);
                    if (contact?.Uid.Id == target) return Running(ECommandType.Fire, target, contact.Position);
                    foreach (var other in index.Source.Systems[system].State.Ships)
                        if (other.Uid.Id == target)
                            return Running(ECommandType.Fire, target, other.Position);
                    return Fail("Цель потеряна");
                }
                if (order.Type == EOrderType.Escape && target == 0 && order.TargetSystem >= 0)
                {
                    if (!Simulation.Jump.JumpPoint.TryCreate(index.Source.Systems, system, order.TargetSystem, out var exit))
                        return Fail("Ворота недоступны");
                    return GateCommand(ship, exit);
                }
                if (order.Type == EOrderType.Jump)
                {
                    if (dock != 0) return Running(ECommandType.Undock, dock);
                    if (!index.Gate(system, order.TargetSystem, out var gate)) return Fail("Нет пути");
                    return GateCommand(ship, gate);
                }
                if (!order.IsRoute && (order.Type != EOrderType.Escape || target == 0))
                {
                    if (dock != 0) return Running(ECommandType.Undock, dock);
                    return Running(ECommandType.Move, target, order.Point);
                }

                bool delivery = order.IsRoute;
                if (delivery && RouteProgram.Returning(task.Step)) target = order.DestinationId;
                if (!index.Find(target, out var location)) return Fail("Станция отсутствует");
                if (dock != 0 && dock != target) return Running(ECommandType.Undock, dock);
                if (location.system != system)
                {
                    if (!index.Gate(system, location.system, out var gate)) return Fail("Нет пути к станции");
                    return GateCommand(ship, gate);
                }

                var station = location.station;
                var operation = delivery ? RouteProgram.At(task.Step, order) : ECommandType.Dock;
                if (operation is ECommandType.Buy or ECommandType.Load or ECommandType.Unload or ECommandType.Sell)
                {
                    if (dock == target) return Running(operation, target);
                    // Пока рейс был прерван, корабль мог покинуть док. Возвращаемся к стыковке на той же ветке.
                    task.Step--;
                    continue;
                }
                if (dock == target && delivery)
                {
                    task.Step++; // Спасение уже выполнило часть доставки.
                    continue;
                }
                float range = station.Module<DockModuleData>()?.DockingRange ?? ThinkerConsts.PatrolTolerance;
                if (Vector3.Distance(ship.Position, station.Position) > range)
                {
                    if (delivery && operation == ECommandType.Dock) task.Step--; // После прерывания вновь нужен подлёт.
                    return Running(ECommandType.Move, target, station.Position);
                }
                if (operation == ECommandType.Move)
                {
                    task.Step++;
                    continue;
                }
                return Running(ECommandType.Dock, target);
            }
        }

        private static ShipCommand GateCommand(Ship ship, Simulation.Jump.JumpPoint gate)
        {
            return Vector3.Distance(ship.Position, gate.Center) <= gate.Radius
                ? Running(ECommandType.Jump, gate.TargetSystemIndex)
                : Running(ECommandType.Move, 0, gate.Center);
        }

        private static ShipCommand Running(ECommandType type, int target = 0, Vector3 point = default) =>
            new() { Type = type, Target = target, Point = point, Status = ECommandStatus.Running };

        private static ShipCommand Fail(string reason) =>
            new() { Status = ECommandStatus.Failed, Reason = reason };
    }
}
