using _Project.Scripts.Const;
using _Project.Scripts.Core;
using _Project.Scripts.Galaxy.Data;
using _Project.Scripts.Ships;
using _Project.Scripts.Simulation;
using UnityEngine;

namespace _Project.Scripts.Thinker
{
    public static class FleetSetup
    {
        // Только для новой игры. Обходы, загрузка и смена карты никого не создают.
        public static void Populate(StarSys[] galaxy)
        {
            for (int index = 0; index < galaxy.Length; index++)
            {
                ref var system = ref galaxy[index];
                system.State ??= new LocalSysRuntimeContext();
                var owner = system.OwnerFrac;
                if (owner == null || owner.Id <= 0 || system.State.Ships.Count != 0)
                    continue;

                for (int i = 0; i < SimulationConsts.ShipsPerSystem; i++)
                {
                    var ship = ShipCreator.CreateShip(owner, UIDService.Create(EntityType.Individ));
                    ship.Position = Random.insideUnitCircle * SimulationConsts.SpawnRadius;
                    ship.Rotation = Quaternion.Euler(0, 0, Random.value * 360f);
                    system.State.Ships.Add(ship);
                }
            }
        }
    }
}
