using System.Collections.Generic;
using _Project.Scripts.Ships;
using _Project.Scripts.Const;
using _Project.Scripts.Simulation.Continuum;
using _Project.Scripts.Simulation.Core;
using _Project.Scripts.Simulation.Ships;
using _Project.Scripts.Simulation.Ships.Movement;
using _Project.Scripts.Simulation.AI;
using UnityEngine;

namespace _Project.Scripts.Simulation.Global.Stages.Movement
{
    /// <summary>Глобальное дискретное перемещение: один шаг задачи движения за ход.</summary>
    public sealed class GlobalMovementStage : ISimulationStage
    {
        private readonly ShipJumpProcessor _jumpProcessor = new(); // Общая обработка прыжка для обеих симуляций.

        public void Run(in SimulationStepContext context)
        {
            var gameState = context.GameState;
            var galaxy = gameState?.Galaxy;
            if (gameState == null || galaxy == null || galaxy.Length == 0)
                return; // Нет данных для глобального движения.

            int activeSystemIndex = context.ActiveSystemIndex;
            for (int systemIndex = 0; systemIndex < galaxy.Length; systemIndex++)
            {
                if (systemIndex == activeSystemIndex)
                    continue; // Активная система двигается локальным пайплайном.

                var system = galaxy[systemIndex];
                var runtime = system.State;
                if (runtime == null)
                    continue; // Нет кораблей для обработки.

                var ships = runtime.Ships;
                for (int i = 0; i < ships.Count; i++)
                {
                    var ship = ships[i];
                    if (ShipWarpTaskProcessor.Process(ref ship, context.DeltaTime, context.IsTurnStart))
                    {
                        ships[i] = ship; // Активная фаза варпа полностью владеет движением корабля.
                        continue;
                    }

                    if (_jumpProcessor.TryProcessJump(ref ship, galaxy, systemIndex, ContinuumService.Instance, ships, i))
                    {
                        i--; // Компенсация RemoveAt при уходе в континуум.
                        continue;
                    }

                    ProcessMoveTo(ref ship, context.DeltaTime);
                    ships[i] = ship;
                }

                galaxy[systemIndex] = system;
            }
        }

        private static bool ProcessMoveTo(ref Ship ship, float deltaTime)
        {
            if (ProcessNewAiMoveTo(ref ship, deltaTime))
                return true;
            if (ship.Ai?.TaskExecution != null)
                return false; // Торговля и варп имеют собственные исполнители; старый стек не перехватывает управление.

            if (!ship.TaskState.TryPeek(out var task) || task.Type != EShipTaskType.MoveToPoint)
                return false; // Текущая задача не относится к перемещению.

            var move = task.Params.MoveToPointParams;
            var toTarget = move.Destination - ship.Position;
            float distance = toTarget.magnitude;
            if (distance <= move.Tolerance)
            {
                CompleteMoveTask(ref ship, in move);
                return true;
            }

            // Глобальный ход использует ту же кинематику, что локальные тики и прогноз.
            float stepSeconds = deltaTime > 0f ? deltaTime : SimulationConsts.GlobalStepSeconds;
            ShipMetricMotion.Step(ref ship, in move, stepSeconds);
            if (ShipMetricMotion.HasArrived(in ship, in move))
                CompleteMoveTask(ref ship, in move);

            return true;
        }

        private static bool ProcessNewAiMoveTo(ref Ship ship, float deltaTime)
        {
            var execution = ship.Ai?.TaskExecution;
            if (execution == null || !(execution.Task is FlyToPointTask task) || execution.IsFinished ||
                execution.Status == EShipAiTaskStatus.Suspended)
                return false;

            execution.Start();
            var toTarget = task.Destination - ship.Position;
            float distance = toTarget.magnitude;
            if (distance <= task.Tolerance)
            {
                CompleteNewAiMoveTask(ref ship, task, execution);
                return true;
            }

            float stepSeconds = deltaTime > 0f ? deltaTime : SimulationConsts.GlobalStepSeconds;
            var move = new MoveToPointParams
            {
                Destination = task.Destination,
                Tolerance = task.Tolerance,
                KeepSpeed = task.KeepSpeed,
            };
            ShipMetricMotion.Step(ref ship, in move, stepSeconds);
            if (ShipMetricMotion.HasArrived(in ship, in move))
                CompleteNewAiMoveTask(ref ship, task, execution);
            return true;
        }

        private static void CompleteNewAiMoveTask(ref Ship ship, FlyToPointTask task, ShipAiTaskExecution execution)
        {
            ship.Position = task.Destination;
            if (!task.KeepSpeed)
                ship.CurrentSpeed = 0f;

            execution.Complete(EShipAiTaskOutcome.Succeeded);
        }

        private static void CompleteMoveTask(ref Ship ship, in MoveToPointParams move)
        {
            ship.Position = move.Destination;
            if (!move.KeepSpeed)
                ship.CurrentSpeed = 0f;
            ship.TaskState.Pop();
        }

    }
}
