using _Project.Scripts.Const;
using _Project.Scripts.Core;
using _Project.Scripts.Galaxy.Data;
using _Project.Scripts.Ships;
using _Project.Scripts.NPC.Fraction;
using _Project.Scripts.Simulation;
using UnityEngine;

namespace _Project.Scripts.Thinker
{
    public static class FleetSetup
    {
        // Только для новой игры. Обходы, загрузка и смена карты никого не создают.
        public static int Populate(StarSys[] galaxy)
        {
            int start = -1;
            var player = System.Linq.Enumerable.FirstOrDefault(FractionService.GetAll(), f => f.FractionType == EFractionTypes.Player);
            for (int index = 0; index < galaxy.Length; index++)
            {
                ref var system = ref galaxy[index];
                system.State ??= new LocalSysRuntimeContext();
                SeedDemand(system);
                var owner = system.OwnerFrac;
                if (owner == null || owner.Id <= 0 || system.State.Ships.Count != 0)
                    continue;

                // Роль транспорта назначается отдельно от типа корпуса из каталога.
                var port = System.Array.Find(system.Stations ?? System.Array.Empty<Stations.Station>(),
                    station => station.Owner == owner && station.Module<Stations.TradeModuleState>() != null &&
                        station.Module<Stations.DockModuleState>() != null && station.Module<Stations.IndustryModuleState>() == null);
                bool hasPort = port.Uid.Id != 0;
                for (int i = 0; i < SimulationConsts.ShipsPerSystem; i++)
                {
                    bool supply = i == 0 && hasPort;
                    var ship = ShipCreator.CreateShip(owner, UIDService.Create(EntityType.Individ),
                        supply ? EShipType.Transport : (EShipType?)null);
                    ship.Position = Random.insideUnitCircle * SimulationConsts.SpawnRadius;
                    ship.Rotation = Quaternion.Euler(0, 0, Random.value * 360f);
                    if (supply)
                    {
                        ship.Work.SupervisorId = port.Uid.Id;
                        ship.Work.Behavior = ShipBehavior.Supply;
                    }
                    else if (ship.Type == EShipType.Fighter)
                        ship.Work.Behavior = owner.FractionType == EFractionTypes.Pirate
                            ? ShipBehavior.Pirate : ShipBehavior.Guard;
                    system.State.Ships.Add(ship);
                }
                // Пока у игрока нет домашнего сектора, стартуем у первого обычного порта.
                if (start < 0 && hasPort && player != null && owner.FractionType == EFractionTypes.Regular)
                {
                    start = index;
                    var ship = ShipCreator.CreateShip(owner, UIDService.Create(EntityType.Individ));
                    ship.Owner = player;
                    ship.Position = port.Position + Vector3.up * SimulationConsts.DestinationPointTolerance;
                    system.State.Ships.Add(ship);
                }
            }
            return start;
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
