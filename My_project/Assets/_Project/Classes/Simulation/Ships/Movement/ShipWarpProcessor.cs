using UnityEngine;
using _Project.Scripts.Const;
using _Project.Scripts.Ships;

namespace _Project.Scripts.Simulation.Ships.Movement
{
    /// <summary>Исполняет фазы внутрисистемного варпа одинаково для локальной и глобальной симуляции.</summary>
    public static class ShipWarpProcessor
    {
        public static bool TryRequestWarp(ref Ship ship, in Vector3 destination)
        {
            if (ship.Warp.Phase != EShipWarpPhase.Metric || ship.Warp.HasWarpDestination)
                return false; // Новый приказ нельзя поставить во время активного или ожидающего варпа.

            ship.Warp.HasWarpDestination = true;
            ship.Warp.WarpDestination = destination;
            return true;
        }

        // Прогноз проходит заблокированный ход за один шаг, исполнение делит его на равные части.
        public static bool Process(ref Ship ship, float deltaTime, int stepsLeft)
        {
            if (ship.Warp.Phase == EShipWarpPhase.Metric) return false;

            // Вычисляем положение от начала хода, чтобы не накапливать погрешность 100 сложений.
            float progress = 1f - (stepsLeft - 1) * deltaTime / SimulationConsts.GlobalStepSeconds;
            if (ship.Warp.Phase == EShipWarpPhase.Charging)
            {
                float distance = ship.CurrentSpeed * SimulationConsts.GlobalStepSeconds * progress;
                ship.Position = ship.Warp.TurnStart + ship.Warp.LockedDirection * distance;
                ship.Rotation = Quaternion.LookRotation(Vector3.forward, ship.Warp.LockedDirection);
            }
            else
            {
                var exit = GetExitPoint(in ship);
                ship.Position = ship.Warp.RemainingTurns == 1 && stepsLeft == 1
                    ? exit
                    : Vector3.Lerp(ship.Warp.TurnStart, exit, progress / ship.Warp.RemainingTurns);
            }
            return true;
        }

        // Применяем границу до выбора работы. В первом метрическом ходе корабль уже свободен для манёвра.
        public static void AdvancePhase(Ship ship)
        {
            ref var warp = ref ship.Warp;
            if (warp.Phase == EShipWarpPhase.Metric) return;
            warp.TurnStart = ship.Position;
            if (warp.RemainingTurns > 1)
            {
                warp.RemainingTurns--;
                return;
            }

            // В прежних сохранениях у незаконченного перелёта ещё не было счётчика ходов варпа.
            bool resume = warp.Phase == EShipWarpPhase.Warp && warp.RemainingTurns == 0 &&
                Vector3.Distance(ship.Position, GetExitPoint(in ship)) > SimulationConsts.MovementPositionEpsilon;
            if (warp.Phase == EShipWarpPhase.Charging || resume)
            {
                // Длину измеряем после зарядки, когда известна фактическая точка входа.
                float distance = Vector3.Distance(ship.Position, GetExitPoint(in ship));
                float maxStep = ShipSpeed.GetWarpSpeed(in ship) * SimulationConsts.GlobalStepSeconds;
                warp.Phase = EShipWarpPhase.Warp;
                warp.RemainingTurns = Mathf.Max(1, Mathf.CeilToInt(distance / maxStep));
                ship.CurrentSpeed = distance / (warp.RemainingTurns * SimulationConsts.GlobalStepSeconds);
                return;
            }

            warp = default;
            ship.CurrentSpeed = ShipSpeed.GetMetricMaxSpeed(in ship);
        }

        // После выбора цели можно сразу начать зарядку на этой же границе.
        public static void TryStartCharge(ref Ship ship)
        {
            if (ship.Warp.Phase != EShipWarpPhase.Metric || !ship.Warp.HasWarpDestination)
                return; // Нет приказа варпа, остаёмся в свободной метрике.

            var toDestination = ship.Warp.WarpDestination - ship.Position;
            float distance = toDestination.magnitude;
            float metricMaxSpeed = ShipSpeed.GetMetricMaxSpeed(in ship);
            float chargeDistance = metricMaxSpeed * SimulationConsts.GlobalStepSeconds * SimulationConsts.WarpChargeTurns;
            if (distance - chargeDistance - SimulationConsts.WarpExitRadiusMetric <= SimulationConsts.MovementPositionEpsilon)
                return; // За время заряда нельзя достичь или пролететь точку выхода.

            if (ShipSpeed.GetWarpSpeed(in ship) <= 0f)
                return; // Нулевая варповая скорость не позволяет выполнить перелёт.

            if (!IsAlignedAtMaxSpeed(in ship, ship.Warp.WarpDestination))
                return; // Скорость и курс ещё не соответствуют условиям заряда.

            ship.Warp.Phase = EShipWarpPhase.Charging;
            ship.Warp.TurnStart = ship.Position;
            ship.Warp.LockedDirection = toDestination / distance;
            ship.Warp.RemainingTurns = SimulationConsts.WarpChargeTurns;
            ship.CurrentSpeed = metricMaxSpeed;
        }

        /// <summary>Общая проверка готовности скорости и курса для исполнения и прогноза.</summary>
        public static bool IsAlignedAtMaxSpeed(in Ship ship, in Vector3 destination)
        {
            float metricMaxSpeed = ShipSpeed.GetMetricMaxSpeed(in ship);
            var course = ship.Rotation * Vector3.up;
            return metricMaxSpeed > 0f && course.sqrMagnitude > 0f
                && Mathf.Abs(ship.CurrentSpeed - metricMaxSpeed) <= SimulationConsts.MovementSpeedEpsilon
                && Vector3.Angle(course, destination - ship.Position) <= SimulationConsts.WarpCourseToleranceDegrees;
        }

        private static Vector3 GetExitPoint(in Ship ship)
        {
            return ship.Warp.WarpDestination - ship.Warp.LockedDirection * SimulationConsts.WarpExitRadiusMetric;
        }
    }
}
