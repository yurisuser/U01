using System.Collections.Generic;
using _Project.Scripts.Ships;

namespace _Project.Scripts.Stations
{
    /// <summary>Состояние док-модуля.</summary>
    public sealed class DockModuleState : IStationModuleState
    {
        public readonly List<Ship> DockedShips = new(); // корабли, находящиеся на станции
    }
}
