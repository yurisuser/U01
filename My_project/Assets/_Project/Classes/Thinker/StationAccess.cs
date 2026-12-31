using System.Collections.Generic;
using _Project.Scripts.Stations;
using _Project.Scripts.Ships;
using _Project.Scripts.Galaxy.Data;
using _Project.Scripts.Const;
using UnityEngine;

namespace _Project.Scripts.Thinker
{
    internal static class StationAccess
    {
        internal static bool InRadarRange(this in Station station, Vector3 observer) =>
            (station.Position - observer).sqrMagnitude <= ThinkerConsts.DetectionRadius * ThinkerConsts.DetectionRadius;

        // Записываем в массив рабочего снимка. Отдельная переменная Station была бы копией.
        internal static void DiscoverInRange(this Station[] stations, Vector3 observer)
        {
            if (stations == null) return;
            for (int i = 0; i < stations.Length; i++)
                if (!stations[i].KnownToPlayer && stations[i].InRadarRange(observer))
                    stations[i].KnownToPlayer = true;
        }

        public static T Module<T>(this Station station) where T : class
        {
            if (station.Modules != null)
                foreach (var module in station.Modules)
                    if ((module?.State as T ?? module?.Data as T) is T found)
                        return found;
            return null;
        }

        // Единый порядок обхода включает корабли, которые сейчас не видны на карте.
        public static IEnumerable<Ship> Residents(this StarSys system)
        {
            if (system.State != null)
                foreach (var ship in system.State.Ships)
                    yield return ship;
            if (system.Stations == null) yield break;
            foreach (var station in system.Stations)
            {
                var dock = station.Module<DockModuleState>();
                if (dock == null) continue;
                foreach (var ship in dock.DockedShips)
                    yield return ship;
            }
        }
    }
}
