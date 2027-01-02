using System;
using System.Collections.Generic;
using _Project.Items;
using _Project.Scripts.Ships;
using _Project.Scripts.Stations;

namespace _Project.Scripts.Thinker
{
    // Прогноз одной станции на одну выдачу поручений. Реальные склады и заявки остаются источником факта.
    internal sealed class SupplyForecast
    {
        private readonly Station _home;
        private readonly Dictionary<ItemKey, int> _unfilledLimits = new();
        private readonly Dictionary<ECargoType, int> _freeByCategory = new();
        private Dictionary<(int station, ItemKey goods), int> _purchases;
        private Dictionary<(int station, ItemKey goods), int> _sales;

        internal readonly Dictionary<ItemKey, (int Amount, int UntilLower, int Space)> Needs;
        internal readonly HashSet<ItemKey> BlockedProducts;

        internal SupplyForecast(TurnIndex index, (int system, Station station) home, TradeModuleState market)
        {
            _home = home.station;
            Needs = StationTradePlanner.SupplyNeeds(_home, market);
            if (market == null) return;
            foreach (var module in _home.Modules)
            {
                if (module.State is not IndustryModuleState state) continue;
                var key = StationTickService.BlockedProduct(index.Source.Systems[home.system], _home,
                    (IndustryModuleData)module.Data, state);
                if (!key.IsEmpty && market.OrdersSell.ContainsKey(key))
                    (BlockedProducts ??= new()).Add(key);
            }
        }

        // Учитываем и приостановленные рейсы. Поручения на один фактический груз не удваивают партию.
        internal void AccountShip(Ship ship, TurnIndex index)
        {
            Dictionary<ItemKey, int> counted = null;
            AccountTask(ship.Work.Mission);
            for (var item = ship.Work.Suspended; item != null; item = item.Next) AccountTask(item.Frame);

            void AccountTask(in TaskFrame task)
            {
                var order = task.Order;
                if (!order.IsRoute || task.Command.Status == ECommandStatus.Failed) return;
                bool success = task.Command.Status == ECommandStatus.Success;
                if (success && task.Command.Type is ECommandType.Unload or ECommandType.Sell) return;
                bool loaded = RouteProgram.Returning(task.Step) ||
                    (success && task.Command.Type is ECommandType.Buy or ECommandType.Load);
                if (loaded)
                {
                    int used = 0;
                    counted?.TryGetValue(order.Goods, out used);
                    order.Amount = Math.Min(order.Amount, ship.Cargo.GetAmount(order.Goods) - used);
                    if (order.Amount <= 0) return;
                    if (ship.Work.Suspended != null) (counted ??= new())[order.Goods] = used + order.Amount;
                }
                if (order.Type == EOrderType.Trade && (order.TargetId == 0 || order.LoadFromHome))
                    AccountSale(order);
                if (order.Type == EOrderType.Deliver && order.DestinationId == _home.Uid.Id &&
                    (loaded || index.Find(order.TargetId, out _)))
                    AccountDelivery(order.Goods, order.Amount, loaded ? 0 : order.TargetId);
            }
        }

        // До рассмотрения следующего транспорта учитываем поручение так же, как продолжающийся рейс.
        internal void AccountOrder(ShipOrder order)
        {
            if (order.Type == EOrderType.Trade) AccountSale(order);
            else AccountDelivery(order.Goods, order.Amount, order.TargetId);
        }

        private int FreeInCategory(ECargoType category)
        {
            if (!_freeByCategory.TryGetValue(category, out int free))
                _freeByCategory[category] = free = Math.Max(0, _home.Storage.CapacityFor(category) - _home.Storage.UsedFor(category));
            return free;
        }

        private void AccountDelivery(ItemKey goods, int amount, int seller)
        {
            if (amount <= 0 || Needs == null || Needs.Count == 0) return;
            // Даже товар с закрытой закупкой займёт место, если его везут домой.
            if (!_unfilledLimits.TryGetValue(goods, out int itemFree))
                itemFree = Math.Max(0, _home.Storage.Limit(goods) - _home.Storage.GetAmount(goods));
            var category = StationStorage.Category(goods);
            int categoryFree = FreeInCategory(category);
            int fits = Math.Min(amount, Math.Min(itemFree, categoryFree));
            _unfilledLimits[goods] = itemFree - fits;
            _freeByCategory[category] = categoryFree - fits;

            if (!Needs.TryGetValue(goods, out var left)) return;
            left.Amount -= amount;
            left.UntilLower -= amount;
            left.Space -= amount;
            if (left.Amount <= 0 || left.UntilLower <= 0 || left.Space <= 0) Needs.Remove(goods);
            else Needs[goods] = left;
            if (seller != 0) AddPending(ref _purchases, seller, goods, amount);
        }

        private void AccountSale(ShipOrder order)
        {
            if (order.LoadFromHome) BlockedProducts?.Remove(order.Goods);
            AddPending(ref _sales, order.DestinationId, order.Goods, order.Amount);
        }

        private static void AddPending(ref Dictionary<(int station, ItemKey goods), int> pending,
            int station, ItemKey goods, int amount)
        {
            pending ??= new();
            pending.TryGetValue((station, goods), out int previous);
            // Объём одной заявки выражен int. Совокупность рейсов может быть больше любой заявки.
            pending[(station, goods)] = (int)Math.Min(int.MaxValue, (long)previous + amount);
        }

        internal int BuyerDemand(int buyer, ItemKey goods, int demand) =>
            _sales != null && _sales.TryGetValue((buyer, goods), out int pending) ? demand - pending : demand;

        internal int PurchaseAmount(int seller, ItemKey goods, int offered, int itemSpace, int capacity)
        {
            if (_purchases != null && _purchases.TryGetValue((seller, goods), out int pending)) offered -= pending;
            int space = Math.Min(itemSpace, FreeInCategory(StationStorage.Category(goods)));
            return Math.Min(space, Math.Min(capacity, offered));
        }
    }
}
