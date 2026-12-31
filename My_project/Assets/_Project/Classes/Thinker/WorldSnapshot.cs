using System;
using System.Collections.Generic;
using _Project.Scripts.Core;
using _Project.Scripts.Ships;
using _Project.Scripts.Stations;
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

        // Только до первой публикации. В следующих ходах контакты отмечает расчёт системы.
        public void InitializeStationContacts()
        {
            foreach (var system in Systems)
            {
                var stations = system.Stations;
                if (stations == null || stations.Length == 0) continue;
                if (system.State != null)
                    foreach (var ship in system.State.Ships)
                        if (Observes(ship)) stations.DiscoverInRange(ship.Position);
                for (int i = 0; i < stations.Length; i++)
                {
                    ref var station = ref stations[i];
                    if (station.Owner?.FractionType == EFractionTypes.Player) station.KnownToPlayer = true;
                    var dock = station.Module<DockModuleState>();
                    if (dock == null) continue;
                    foreach (var ship in dock.DockedShips)
                        if (Observes(ship)) stations.DiscoverInRange(station.Position);
                }
            }

            static bool Observes(Ship ship) => ship.IsActive && ship.Owner?.FractionType == EFractionTypes.Player &&
                ship.Warp.Phase == EShipWarpPhase.Metric;
        }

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
            // Станции стартовой системы уже нанесены на карту. Пересадка новых сведений не даёт.
            var stations = Systems[systemIndex].Stations;
            if (Player == null && stations != null)
                for (int i = 0; i < stations.Length; i++) stations[i].KnownToPlayer = true;
            if (previous != null) previous.PilotUid = default;
            next.PilotUid = pilot;
            Player = location;
        }
    }
}
