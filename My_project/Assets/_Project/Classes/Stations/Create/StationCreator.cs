using UnityEngine;
using _Project.Scripts.Core;
using _Project.Scripts.NPC.Fraction;

namespace _Project.Scripts.Stations
{
    /// <summary>Создание станции из дефиниции.</summary>
    public static class StationCreator
    {
        public static Station Create(StationTypeDef def, Fraction owner, Vector3 position, StationModule[] modules = null)
        {
            var uid = UIDService.Create(EEntityType.Station); // генерим UID для станции
            var station = modules == null ? StationFactory.Create(def, uid, owner) : StationFactory.Create(def, uid, owner, modules);
            station.Position = position; // позиция задаётся снаружи (по месту генерации)
            return station;
        }
    }
}
