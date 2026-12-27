using System;
using _Project.Scripts.Core;
using _Project.Scripts.Ships;

namespace _Project.Scripts.Thinker
{
    // Неизменяемая запись. Снимки могут разделять её до смены корабля или системы.
    public sealed class PlayerLocation
    {
        public UID PilotUid { get; }
        public int ShipId { get; }      // Ноль после потери корабля.
        public int SystemIndex { get; } // В пути или без корабля локальной системы нет.
        public bool InTransit => ShipId > 0 && SystemIndex < 0;

        internal PlayerLocation(UID pilot, int shipId, int systemIndex)
        {
            if (pilot.Type != EEntityType.Individ || pilot.Id <= 0 || shipId < 0 ||
                systemIndex < -1 || (shipId == 0 && systemIndex != -1))
                throw new ArgumentException("Недопустимое положение пилота игрока");
            PilotUid = pilot;
            ShipId = shipId;
            SystemIndex = systemIndex;
        }

        // Для известного корабля сверяем назначение пилота с записью в снимке.
        internal bool Aboard(Ship ship)
        {
            if (ShipId != ship.Uid.Id) return false;
            if (ship.PilotUid.Type != PilotUid.Type || ship.PilotUid.Id != PilotUid.Id)
                throw new InvalidOperationException("Пилот игрока сменился без пересадки");
            return true;
        }

        internal PlayerLocation MoveTo(int system) => new(PilotUid, ShipId, system);
        internal PlayerLocation WithoutShip() => new(PilotUid, 0, -1);
    }
}
