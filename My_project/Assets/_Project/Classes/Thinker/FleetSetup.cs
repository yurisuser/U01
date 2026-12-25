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
                SeedDemand(system);
                var owner = system.OwnerFrac;
                if (owner == null || owner.Id <= 0 || system.State.Ships.Count != 0)
                    continue;

                for (int i = 0; i < SimulationConsts.ShipsPerSystem; i++)
                {
                    var ship = ShipCreator.CreateShip(owner, UIDService.Create(EntityType.Individ));
                    ship.Position = Random.insideUnitCircle * SimulationConsts.SpawnRadius;
                    ship.Rotation = Quaternion.Euler(0, 0, Random.value * 360f);
                    if (ship.Type == EShipType.Fighter)
                        ship.Work.Behavior = owner.FractionType == EFractionTypes.Pirate
                            ? ShipBehavior.Pirate : ShipBehavior.Guard;
                    else if (system.Stations != null)
                        foreach (var station in system.Stations)
                            if (station.Owner == owner && station.Module<Stations.TradeModuleState>() != null &&
                                station.Module<Stations.DockModuleState>() != null && station.Module<Stations.IndustryModuleState>() == null)
                            {
                                ship.Work.SupervisorId = station.Uid.Id;
                                ship.Work.Behavior = ShipBehavior.Supply;
                                break;
                            }
                    system.State.Ships.Add(ship);
                }
            }
        }

        // Сохраняем начальные предложения по реальным продуктам добычи без генерации случайного товара.
        private static void SeedDemand(StarSys system)
        {
            if (system.Stations == null) return;
            Stations.IndustryTradeOrderSynchronizer.Refresh(system);
            foreach (var station in system.Stations)
            {
                var market = station.Module<Stations.TradeModuleState>();
                if (market == null || station.Module<Stations.IndustryModuleState>() != null) continue;
                foreach (var producer in system.Stations)
                {
                    if (producer.Module<Stations.IndustryModuleState>() == null) continue;
                    var offers = producer.Module<Stations.TradeModuleState>()?.OrdersSell;
                    if (offers == null) continue;
                    foreach (var pair in offers)
                    {
                        if (market.OrdersBuy.ContainsKey(pair.Key)) continue;
                        int amount = System.Math.Max(pair.Value.Amount, Stations.TradeLimits.GetMaxAmount(pair.Key) / 2);
                        market.OrdersBuy.Add(pair.Key, new Stations.OrderBy
                            { Key = pair.Key, Amount = amount, Price = pair.Value.Price });
                    }
                }
            }
        }
    }
}
