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
        public static void Plan(Ship ship, int system, TurnIndex index, Dictionary<int, ShipOrder> assigned,
            IReadOnlyDictionary<int, ShipOrder> manual)
        {
            int turn = index.Source.Turn + 1;
            ref var work = ref ship.Work;
            int id = ship.Uid.Id;
            bool automatic = !index.IsPlayerShip(ship);
            int count = 0;
            RouteProgram.Enter(ref count, id, turn);
            // Сначала завершаем варп. Радар и обычный выбор работы действуют с первого хода в метрике.
            ShipWarpProcessor.AdvancePhase(ship);
            if (automatic && work.Patrolling &&
                work.Mission.Command.Type == CommandType.Move && work.Mission.Command.Status == CommandStatus.Running &&
                ship.Warp.Phase == EShipWarpPhase.Metric &&
                Vector3.Distance(ship.Position, work.Mission.Order.Point) <= ThinkerConsts.DetectionRadius)
                work.Mission.Command.Status = CommandStatus.Success;

            // Учитываем результат до выбора следующего поручения.
            if (work.Escaping)
            {
                if (EscapeCompleted(ship))
                {
                    work.EscapedOn = turn;
                    work.Escape = default;
                }
                else if (work.Escape.Command.Status == CommandStatus.Failed)
                    work.Escape = Escape(ship, system, index,
                        work.Escape.Order.TargetId > 0 ? CommandType.Dock : CommandType.Jump);
            }
            else Consume(ref work, turn);

            if (assigned.TryGetValue(id, out var job)) work.Mission = new TaskFrame { Order = job };
            ShipOrder requested = default;
            bool hasManualOrder = manual != null && manual.TryGetValue(id, out requested);
            if (hasManualOrder)
            {
                work.Mission = new TaskFrame { Order = requested };
                work.Escape = default;
                work.Failure = null;
                if (ship.Warp.Phase == EShipWarpPhase.Metric) ship.Warp = default;
            }

            // Личную цель выбирает игрок. У наёмного пилота и автопилота действует самосохранение.
            if (automatic && !work.Escaping && work.AttackedOn > 0 && work.AttackedOn == turn - 1 &&
                index.DockOf(ship) == 0)
            {
                if (ship.Type == EShipType.Transport)
                    work.Escape = Escape(ship, system, index, CommandType.None);
                else if (!hasManualOrder)
                    work.Mission = new TaskFrame { Order = new ShipOrder { Type = OrderType.Attack, TargetId = work.AttackerId } };
            }

            if (automatic && !hasManualOrder && !work.Escaping && work.Behavior == ShipBehavior.Guard &&
                work.Mission.Order.Type == OrderType.Move && index.Source.Systems[system].State.Signals.Count > 0)
                work.Mission = default; // Обычный патруль уступает место вызову.

            if (automatic && !hasManualOrder && !work.Escaping && work.Mission.Order.Type == OrderType.None && turn >= work.RetryAt)
            {
                work.Mission.Order = DefaultOrder(ship, system, index, ref count);
                if (work.Mission.Order.Type == OrderType.None) work.RetryAt = turn + ThinkerConsts.RetryTurns;
            }
            ref var frame = ref (work.Escaping ? ref work.Escape : ref work.Mission);
            if (frame.Order.Type == OrderType.None) return;
            frame.Command = Next(ship, system, index, ref frame, ref count);
        }

        private static void Consume(ref ShipWork work, int turn)
        {
            ref var task = ref work.Mission;
            var command = task.Command;
            if (command.Status == CommandStatus.Failed)
            {
                work.Failure = command.Reason;
                task = default;
                return;
            }
            if (command.Status != CommandStatus.Success) return;
            task.Command = default;
            if (command.Type == CommandType.Undock) return;
            if (task.Order.Type == OrderType.Deliver)
            {
                // Перелёт между системами не завершает ветку прибытия к станции.
                if (command.Type == CommandType.Jump) return;
                task.Step++;
                if (RouteProgram.At(task.Step) != CommandType.None) return;
            }
            task = default;
            work.CompletedOn = turn;
            work.Failure = null;
        }

        // Условие завершения можно поменять независимо от команды движения.
        private static bool EscapeCompleted(Ship ship)
        {
            var command = ship.Work.Escape.Command;
            return ship.Threats.Count == 0 || (command.Status == CommandStatus.Success &&
                (command.Type == CommandType.Dock || command.Type == CommandType.Jump));
        }

        private static TaskFrame Escape(Ship ship, int system, TurnIndex index, CommandType failed)
        {
            var order = new ShipOrder { Type = OrderType.Escape, TargetSystem = -1,
                Point = ship.Position + Vector3.up * SimulationConsts.SpawnRadius };
            float best = float.PositiveInfinity;
            foreach (var station in index.Source.Systems[system].Stations ?? Array.Empty<Station>())
            {
                float distance = (station.Position - ship.Position).sqrMagnitude;
                if (failed != CommandType.None || station.Module<DockModuleState>() == null || distance >= best) continue;
                best = distance;
                order.TargetId = station.Uid.Id;
                order.Point = station.Position;
            }
            if (order.TargetId == 0 && failed != CommandType.Jump)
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
            if (behavior == ShipBehavior.Idle || behavior == ShipBehavior.Supply) return default;
            if (behavior == ShipBehavior.Guard)
                foreach (var signal in state.Signals)
                    if (signal.Expires > index.Source.Turn)
                        return new ShipOrder { Type = OrderType.Investigate, TargetId = signal.VictimId, Point = signal.Point };

            if (behavior == ShipBehavior.Pirate || behavior == ShipBehavior.Guard)
                foreach (var other in state.Ships)
                {
                    if (other.Uid.Id == ship.Uid.Id || other.Owner == ship.Owner) continue;
                    bool target = behavior == ShipBehavior.Pirate ? other.Type == EShipType.Transport :
                        other.Work.OutlawUntil > index.Source.Turn;
                    if (target && Vector3.Distance(ship.Position, other.Position) <= ThinkerConsts.DetectionRadius)
                        return new ShipOrder { Type = OrderType.Attack, TargetId = other.Uid.Id };
                }

            // Маршрут воспроизводится без расхода общего генератора при пересчёте.
            var random = new System.Random(unchecked(ship.Uid.Id * 397 ^ index.Source.Turn));
            if (behavior == ShipBehavior.Patrol)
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

        private static ShipCommand Next(Ship ship, int system, TurnIndex index, ref TaskFrame task, ref int count)
        {
            var order = task.Order;
            int dock = index.DockOf(ship);
            while (true)
            {
                RouteProgram.Enter(ref count, ship.Uid.Id, index.Source.Turn + 1);
                int target = order.TargetId;
                if (order.Type == OrderType.Hold) return Running(CommandType.Hold);
                if (order.Type == OrderType.Attack)
                {
                    if (dock != 0) return Running(CommandType.Undock, dock);
                    foreach (var other in index.Source.Systems[system].State.Ships)
                        if (other.Uid.Id == target)
                            return Running(CommandType.Fire, target, other.Position);
                    return Fail("Цель потеряна");
                }
                if (order.Type == OrderType.Escape && target == 0 && order.TargetSystem >= 0)
                {
                    if (!Simulation.Jump.JumpPoint.TryCreate(index.Source.Systems, system, order.TargetSystem, out var exit))
                        return Fail("Ворота недоступны");
                    return GateCommand(ship, exit);
                }
                if (order.Type == OrderType.Jump)
                {
                    if (dock != 0) return Running(CommandType.Undock, dock);
                    if (!index.Gate(system, order.TargetSystem, out var gate)) return Fail("Нет пути");
                    return GateCommand(ship, gate);
                }
                if (order.Type != OrderType.Deliver && (order.Type != OrderType.Escape || target == 0))
                {
                    if (dock != 0) return Running(CommandType.Undock, dock);
                    return Running(CommandType.Move, target, order.Point);
                }

                bool delivery = order.Type == OrderType.Deliver;
                if (delivery && RouteProgram.Returning(task.Step)) target = order.DestinationId;
                if (!index.Find(target, out var location)) return Fail("Станция отсутствует");
                if (dock != 0 && dock != target) return Running(CommandType.Undock, dock);
                if (location.system != system)
                {
                    if (!index.Gate(system, location.system, out var gate)) return Fail("Нет пути к станции");
                    return GateCommand(ship, gate);
                }

                var station = location.station;
                var operation = delivery ? RouteProgram.At(task.Step) : CommandType.Dock;
                if (operation == CommandType.Buy || operation == CommandType.Unload)
                    return dock == target ? Running(operation, target) : Fail("Корабль вне дока назначения");
                if (dock == target && delivery)
                {
                    task.Step++; // Спасение уже выполнило часть доставки.
                    continue;
                }
                float range = station.Module<DockModuleData>()?.DockingRange ?? ThinkerConsts.PatrolTolerance;
                if (Vector3.Distance(ship.Position, station.Position) > range)
                {
                    if (delivery && operation == CommandType.Dock) task.Step--; // После прерывания вновь нужен подлёт.
                    return Running(CommandType.Move, target, station.Position);
                }
                if (operation == CommandType.Move)
                {
                    task.Step++;
                    continue;
                }
                var cmd = Running(CommandType.Dock, target);
                cmd.BuyAfterDock = delivery && RouteProgram.At(task.Step + 1) == CommandType.Buy;
                return cmd;
            }
        }

        private static ShipCommand GateCommand(Ship ship, Simulation.Jump.JumpPoint gate)
        {
            return Vector3.Distance(ship.Position, gate.Center) <= gate.Radius
                ? Running(CommandType.Jump, gate.TargetSystemIndex)
                : Running(CommandType.Move, 0, gate.Center);
        }

        private static ShipCommand Running(CommandType type, int target = 0, Vector3 point = default) =>
            new() { Type = type, Target = target, Point = point, Status = CommandStatus.Running };

        private static ShipCommand Fail(string reason) =>
            new() { Status = CommandStatus.Failed, Reason = reason };
    }
}
