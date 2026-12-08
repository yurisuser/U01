using System.Collections.Generic;
using UnityEngine;
using _Project.Scripts.Const;
using _Project.Scripts.Galaxy.Data;
using _Project.Scripts.Ships;
using _Project.Scripts.Simulation.Continuum;
using _Project.Scripts.Simulation.Jump;
using _Project.Scripts.Simulation.Ships;

namespace _Project.Scripts.Simulation.Ships.Movement
{
    /// <summary>Обработчик задачи JumpToSystem: удаление из системы и постановка транзита.</summary>
    internal sealed class ShipJumpProcessor
    {
        public bool TryProcessJump(ref Ship ship, StarSys[] galaxy, int fromIndex, ContinuumService service, List<Ship> ships, int index)
        {
            if (!ship.TaskState.TryPeek(out var task) || task.Type != EShipTaskType.JumpToSystem)
                return false; // Верхняя задача не jump.

            if (service == null || galaxy == null)
                return false; // Нет сервиса или состояния мира.

            int toIndex = task.Params.JumpToSystemParams.TargetSystemIndex;
            if (fromIndex < 0 || fromIndex >= galaxy.Length || toIndex < 0 || toIndex >= galaxy.Length)
                return false; // Некорректные индексы систем.

            if (!JumpPoint.TryCreate(galaxy, fromIndex, toIndex, out var jumpPoint))
                return false; // Нет jump point между системами.

            float distance = Vector3.Distance(ship.Position, jumpPoint.Center);
            if (distance > jumpPoint.Radius)
                return false; // Корабль еще не вошел в jump point.

            ship.Rotation = Quaternion.LookRotation(jumpPoint.Direction);
            ship.CurrentSpeed = ShipSpeed.GetWarpSpeed(in ship);
            var transit = ContinuumTransit.Create(ship, fromIndex, toIndex, ContinuumConsts.JumpDurationTurns);
            service.Enqueue(in transit); // Передаем владение кораблем континууму.
            ships.RemoveAt(index); // Убираем корабль из списка системы после постановки транзита.
            ship.TaskState.Pop(); // Jump-задача выполнена.
            return true;
        }
    }
}
