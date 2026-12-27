using _Project.Scripts.Const;
using _Project.Scripts.Core;
using _Project.Scripts.Galaxy.Config;
using _Project.Scripts.Galaxy.Data;
using _Project.Scripts.Ships;
using _Project.Scripts.Simulation;
using UnityEngine;

namespace _Project.Scripts.Thinker
{
    public static class FleetSetup
    {
        // Только для новой игры. Смена карты и новый ход не создают кораблей.
        public static void Populate(StarSys[] galaxy)
        {
            for (int index = 0; index < galaxy.Length; index++)
            {
                ref var system = ref galaxy[index];
                system.State ??= new LocalSysRuntimeContext();
                var ships = system.State.Ships;
                if (ships.Count != 0) continue;

                // Для проверки патруля состав флота не зависит от портов, фракции и вооружения.
                for (int i = 0; i < SimulationConsts.ShipsPerSystem; i++)
                {
                    var pilot = UIDService.Create(EEntityType.Individ);
                    var ship = ShipCreator.CreateShip(system.OwnerFrac, pilot);
                    ship.Position = Random.insideUnitCircle * OrbitMath.PlanetOrbitIndexToUnits(ThinkerConsts.PatrolOrbit);
                    ship.Rotation = Quaternion.Euler(0, 0, Random.value * 360f);
                    ship.Work.Behavior = EShipBehavior.Patrol;
                    ships.Add(ship);
                }
            }
        }
    }
}
