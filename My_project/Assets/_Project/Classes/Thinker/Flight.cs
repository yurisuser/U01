using UnityEngine;
using _Project.Scripts.Const;
using _Project.Scripts.Ships;
using _Project.Scripts.Simulation.Ships;
using _Project.Scripts.Simulation.Ships.Movement;

namespace _Project.Scripts.Thinker
{
    internal static class Flight
    {
        public static void Begin(Ship ship)
        {
            var cmd = ship.Work.Current.Command;
            if (ship.Warp.Phase == EShipWarpPhase.Metric && ship.Warp.HasWarpDestination &&
                (cmd.Type != ECommandType.Move || cmd.Point != ship.Warp.WarpDestination))
                ship.Warp = default;
            if (cmd.Type == ECommandType.Move && !ship.Warp.HasWarpDestination &&
                ship.Warp.Phase == EShipWarpPhase.Metric && ShipSpeed.GetWarpSpeed(ship) > 0 &&
                Vector3.Distance(ship.Position, cmd.Point) > ShipSpeed.GetMetricMaxSpeed(ship) *
                    SimulationConsts.GlobalStepSeconds * SimulationConsts.WarpChargeTurns)
            {
                bool patrol = ship.Work.Patrolling;
                var move = new MoveToPointParams
                {
                    Destination = cmd.Point, KeepSpeed = patrol,
                    Tolerance = patrol ? ThinkerConsts.DetectionRadius : ThinkerConsts.PatrolTolerance
                };
                var comparison = ShipTravelPlanner.Estimate(ship, move, SimulationConsts.LocalStepSeconds);
                if (comparison.PreferredMode == EShipTravelMode.Warp) ShipWarpProcessor.TryRequestWarp(ref ship, cmd.Point);
            }
            ShipWarpProcessor.TryStartCharge(ref ship);
        }

        // Размер игрового шага одинаков на обеих картах и не зависит от длительности кадра Unity.
        public static void Step(Ship ship, int tick)
        {
            int left = SimulationConsts.LocalStepsPerTurn - tick;
            if (ShipWarpProcessor.Process(ref ship, SimulationConsts.LocalStepSeconds, left)) return;
            ref var task = ref (ship.Work.Escaping ? ref ship.Work.Escape : ref ship.Work.Mission);
            ref var cmd = ref task.Command;
            if (cmd.Type != ECommandType.Move && cmd.Type != ECommandType.Fire) return;
            var delta = cmd.Point - ship.Position;
            float distance = delta.magnitude;
            bool approach = cmd.Type == ECommandType.Fire;
            if (approach && distance <= ship.Equipment.W0.Weapon.Range) return;
            var move = new MoveToPointParams { Destination = cmd.Point, KeepSpeed = ship.Warp.HasWarpDestination || ship.Work.Patrolling };
            var start = ship.Position;
            ShipMetricMotion.Step(ref ship, move, SimulationConsts.LocalStepSeconds);

            // Ограничиваем последний участок, чтобы корабль дошёл до цели к концу показа.
            float limit = distance / left;
            if ((ship.Position - start).sqrMagnitude > limit * limit)
            {
                ship.Position = Vector3.MoveTowards(start, ship.Position, limit);
                ship.CurrentSpeed = limit / SimulationConsts.LocalStepSeconds;
            }
            if (left != 1 || approach || Vector3.Distance(ship.Position, cmd.Point) > ThinkerConsts.PatrolTolerance) return;
            ship.Position = cmd.Point;
            ship.CurrentSpeed = 0;
            ship.Warp = default;
            if (task.Order.Type != EOrderType.Jump && (task.Order.Type != EOrderType.Deliver || cmd.Target != 0))
                cmd.Status = ECommandStatus.Success;
        }
    }
}
