using System;
using System.Collections.Generic;
using _Project.Scripts.Core;
using _Project.Scripts.Ships;
using _Project.Scripts.Galaxy.Data;
using _Project.Scripts.Simulation.Continuum;

namespace _Project.Scripts.Thinker
{
    public sealed class WorldSnapshot
    {
        public int Turn;
        public PlayerLocation Player { get; internal set; } // Пусто в прототипе без личного корабля.
        public StarSys[] Systems;
        public List<ContinuumTransit> Transit = new();
        public List<TurnEvent> Events = new();
        internal Dictionary<(int owner, int station), MarketReport> Markets = new();

        // Первичная посадка или пересадка в рабочем снимке. Проверяем оба места до записи.
        public void SeatPlayer(UID pilot, int systemIndex, int shipId)
        {
            if ((uint)systemIndex >= Systems.Length || shipId <= 0)
                throw new ArgumentException("Неизвестная система или корабль");
            if (Player != null && (Player.PilotUid.Id != pilot.Id || Player.PilotUid.Type != pilot.Type ||
                Player.SystemIndex != systemIndex))
                throw new InvalidOperationException("Пилот вне указанной системы");

            Ship previous = null, next = null;
            foreach (var ship in Systems[systemIndex].Residents()) // Включая доки.
            {
                if (Player?.Aboard(ship) == true) previous = ship;
                if (ship.Uid.Id == shipId) next = ship;
            }
            if (Player != null && previous == null)
                throw new InvalidOperationException("Не найден прежний корабль пилота");
            if (next == null || !next.IsActive || (next.PilotUid.Type != EEntityType.None &&
                (next.PilotUid.Type != pilot.Type || next.PilotUid.Id != pilot.Id)))
                throw new InvalidOperationException("Корабль отсутствует или уже занят");

            var location = new PlayerLocation(pilot, shipId, systemIndex);
            if (previous != null) previous.PilotUid = default;
            next.PilotUid = pilot;
            Player = location;
        }
    }
}
