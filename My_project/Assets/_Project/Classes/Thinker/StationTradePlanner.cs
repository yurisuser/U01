using System;
using System.Collections.Generic;
using _Project.CONST;
using _Project.DataAccess;
using _Project.Items;
using _Project.Trade;
using _Project.Scripts.Galaxy.Data;
using _Project.Scripts.Stations;
using _Project.Scripts.NPC.Fraction;

namespace _Project.Scripts.Thinker
{
    // Думатель на уровне станции выбирает направление торговли и объём заявки по каждому товару.
    public static class StationTradePlanner
    {
        // Карточка и оба планировщика читают одни и те же опубликованные заявки.
        internal static TradeModuleState PlayerMarket(in Station station, bool observer = false)
        {
            if (station.Owner?.FractionType == EFractionTypes.Player) return MarketFor(station, station.Owner);
            return observer || station.KnownToPlayer ? MarketFor(station) : null;
        }

        // Общий поиск видит только открытые рынки. Своя фракция сохраняет доступ к закрытому рынку.
        public static TradeModuleState MarketFor(in Station station, Fraction visitor = null)
        {
            if (station.Modules == null) return null;
            foreach (var module in station.Modules)
            {
                if (module?.Data is not TradeModuleData trade) continue;
                if (trade.Settings.AllowExternalTrade || (visitor != null && station.Owner?.Id == visitor.Id))
                    return module.State as TradeModuleState;
                break;
            }
            return null;
        }

        // Пока в каталоге торгуем только обычными товарами с ценой.
        public static bool IsTradable(ItemKey key) => TradePrice(key) > 0;

        private static double TradePrice(ItemKey key) =>
            !key.IsEmpty && key.Type == EItemType.Item && CATALOG.ItemsById != null &&
            CATALOG.ItemsById.TryGetValue(key.Id, out var item) && !item.IsLootOnly ? item.Price : 0;

        public static bool TrySetTradeSettings(in Station station, bool allowExternal, params ItemKey[] goods) =>
            TrySetTradeSettings(station, allowExternal, goods, out _);

        // Проверяем всю заявку до изменения склада. Повтор одного товара не даёт ему вторую долю.
        internal static bool TrySetTradeSettings(in Station station, bool allowExternal, ItemKey[] goods, out bool changed)
        {
            changed = false;
            if (station.Owner?.FractionType != EFractionTypes.Player || goods == null ||
                station.Storage == null || station.Module<TradeModuleData>() == null) return false;
            var unique = new List<ItemKey>(goods.Length);
            foreach (var key in goods)
            {
                if (!IsTradable(key)) return false;
                if (!unique.Contains(key)) unique.Add(key);
            }
            changed = ApplySettings(station, new StationTradeSettings(allowExternal, unique.ToArray()));
            return true;
        }

        internal static bool ApplySettings(in Station station, StationTradeSettings settings)
        {
            var trade = station.Module<TradeModuleData>();
            var old = trade.Settings;
            bool sameGoods = old.SameGoods(settings);
            if (sameGoods && old.AllowExternalTrade == settings.AllowExternalTrade) return false;
            trade.Settings = settings;
            if (sameGoods) return true; // Смена доступа не затрагивает склад и заявки снабжения.
            ConfigureGoods(station);
            Refresh(station);
            return true;
        }

        // Пересчёт ассортимента после смены рецепта или комплектации. Сам груз остаётся на складе.
        internal static void ConfigureGoods(in Station station)
        {
            var previous = station.Storage.Configure(station.Modules);
            var market = station.Module<TradeModuleState>();
            if (market == null) return;
            // Назначенный ресурс может уже продаваться как товар для перепродажи.
            foreach (var key in station.Storage.AssignedGoods)
                if (market.OrdersSell.ContainsKey(key) && IsProductionInput(station, key)) market.OrdersSell.Remove(key);
            foreach (var key in previous)
            {
                if (station.Storage.Shares.ContainsKey(key)) continue;
                market.OrdersBuy.Remove(key);
                market.OrdersSell.Remove(key);
            }
        }

        // Ручное перераспределение мест разрешено только для станции игрока.
        public static bool TrySetShares(in Station station, ECargoType category, IReadOnlyDictionary<ItemKey, double> shares)
        {
            if (station.Owner?.FractionType != EFractionTypes.Player || station.Storage == null ||
                !station.Storage.SetShares(category, shares)) return false;
            Refresh(station);
            return true;
        }

        public static void Refresh(in StarSys system)
        {
            if (system.Stations == null) return;
            foreach (var station in system.Stations) Refresh(station);
        }

        // Настройка игрока сдвигает цель и порог закупки одного товара.
        public static bool TrySetStockTargetPercent(in Station station, ItemKey key, int percent)
        {
            if (station.Owner?.FractionType != EFractionTypes.Player || key.IsEmpty ||
                percent < 0 || percent > IndustryTradeConstants.FullPercent) return false;
            var trade = station.Module<TradeModuleData>();
            if (trade == null || !RecipeUse(station, key).Consumed) return false;

            if (percent == IndustryTradeConstants.StockBasePercent)
            {
                trade.StockTargetPercent?.Remove(key);
                if (trade.StockTargetPercent?.Count == 0) trade.StockTargetPercent = null;
            }
            else
            {
                trade.StockTargetPercent ??= new();
                trade.StockTargetPercent[key] = percent;
            }
            Refresh(station);
            return true;
        }

        // Публичный спрос основан на свободном месте. Прогноз своих доставок составляет SupplyPlanner.
        internal static Dictionary<ItemKey, (int Amount, int UntilLower, int Space)> SupplyNeeds(in Station station, TradeModuleState market)
        {
            if (market == null) return null; // Возврат сырья не требует поручения на закупку.
            Dictionary<ItemKey, (int Amount, int UntilLower, int Space)> need = null;
            var storage = station.Storage;
            bool npc = station.Owner?.FractionType != EFractionTypes.Player;
            var trade = station.Module<TradeModuleData>();
            foreach (var (key, bid) in market.OrdersBuy)
            {
                if (bid.Amount <= 0) continue;
                if (npc)
                {
                    long limit = storage.Limit(key);
                    int stock = storage.GetAmount(key);
                    int target = (int)(limit * IndustryTradeConstants.NpcPurchasePercent / IndustryTradeConstants.FullPercent);
                    int threshold = (int)(limit * (IndustryTradeConstants.NpcPurchasePercent -
                        IndustryTradeConstants.NpcPurchaseGapPercent) / IndustryTradeConstants.FullPercent);
                    if (stock > threshold) continue;

                    // При точном совпадении с порогом рейс разрешён. Одна единица сверх него закроет выдачу.
                    int amount = Math.Min(bid.Amount, Math.Min(target - stock, storage.FreeFor(key)));
                    if (amount > 0) (need ??= new()).Add(key, (amount, threshold - stock + 1, amount));
                    continue;
                }
                bool input = IsProductionInput(station, key);
                int untilLower = input ? Decide(storage, trade, key, true, false).UntilLower : bid.Amount;
                int space = input ? storage.FreeFor(key) : int.MaxValue;
                if (untilLower > 0 && space > 0) (need ??= new()).Add(key, (bid.Amount, untilLower, space));
            }
            return need;
        }

        // Роль товара определяется назначенными линиями, независимо от запаса и наличия заявки.
        internal static bool IsProductionInput(in Station station, ItemKey key) => RecipeUse(station, key).Consumed;

        // Проверка при сделке только читает текущие данные, без публикации новых заявок.
        internal static int AvailableForSale(in Station station, ItemKey key) =>
            IsProductionInput(station, key) ? 0 : station.Storage.GetAmount(key);

        // Вход производства разрешено только закупать, в том числе при ручной настройке перепродажи.
        private static (int Buy, int Sell, int UntilLower) Decide(StationStorage storage, TradeModuleData trade, ItemKey key, bool consumed, bool npc)
        {
            int stock = storage.GetAmount(key);
            if (!consumed)
            {
                // На перепродаже можно принять свободный объём и продать только реальный остаток.
                int buy = trade?.Settings.Includes(key) == true ? storage.FreeFor(key) : 0;
                return (buy, stock, buy);
            }

            if (npc)
            {
                int free = storage.FreeFor(key);
                return (free, 0, free);
            }

            int percent = IndustryTradeConstants.StockBasePercent;
            if (trade?.StockTargetPercent != null && trade.StockTargetPercent.TryGetValue(key, out int configured))
                percent = configured;
            int limit = storage.Limit(key);
            long scaled = (long)stock * IndustryTradeConstants.FullPercent;
            int lower = Math.Max(0, percent - IndustryTradeConstants.StockTolerancePercent);
            // Границы сравниваем до округления. Целую единицу на границе оставляем производству.
            int target = (int)Math.Ceiling((double)limit * percent / IndustryTradeConstants.FullPercent);
            if (scaled < (long)limit * lower)
            {
                // Первый целый запас, при котором закупка уже закрыта, в том числе при дробной границе.
                int threshold = (int)Math.Ceiling((double)limit * lower / IndustryTradeConstants.FullPercent);
                return (Math.Min(target - stock, storage.FreeFor(key)), 0, threshold - stock);
            }
            return (0, 0, 0);
        }

        // Назначенный рецепт продолжает определять потребность даже во время простоя линии.
        private static (bool Consumed, bool Produced) RecipeUse(in Station station, ItemKey key)
        {
            bool consumed = false, produced = false;
            foreach (var module in station.Modules)
            {
                if (module?.Data is not IndustryModuleData line || line.Recipe is not { } recipe) continue;
                consumed |= Contains(recipe.Inputs, key);
                produced |= Contains(recipe.Outputs, key);
                if (consumed && produced) break;
            }
            return (consumed, produced);
        }

        private static bool Contains(ItemStack[] items, ItemKey key)
        {
            if (items == null) return false;
            foreach (var item in items)
                if (item.Key == key && item.Quantity > 0) return true;
            return false;
        }

        private static void Refresh(in Station station)
        {
            if (station.Storage == null) return;
            var market = station.Module<TradeModuleState>();
            if (market == null) return;
            var trade = station.Module<TradeModuleData>();

            // Склад уже учитывает каждый товар один раз, даже если его используют несколько линий.
            foreach (var key in station.Storage.AssignedGoods)
            {
                var use = RecipeUse(station, key);
                if (!use.Consumed && !use.Produced && !trade.Settings.Includes(key)) continue;
                var amounts = Decide(station.Storage, trade, key, use.Consumed, station.Owner?.FractionType != EFractionTypes.Player);
                // Предыдущая заявка не задаёт цену следующей. При нулевом объёме снимаем её.
                int sellPrice = amounts.Sell > 0 ? SalePrice(trade, key) : 0;
                if (sellPrice > 0)
                    market.OrdersSell[key] = new OrderSell { Key = key, Price = sellPrice, Amount = amounts.Sell };
                else market.OrdersSell.Remove(key);

                int buyPrice = amounts.Buy > 0 ? ResolvePrice(key, trade.PriceBuyMultiplier) : 0;
                if (buyPrice > 0)
                    market.OrdersBuy[key] = new OrderBy { Key = key, Price = buyPrice, Amount = amounts.Buy };
                else market.OrdersBuy.Remove(key);
            }
        }

        // Отпускная цена действует и для излишка на борту, даже если на складе нет предложения.
        internal static int SalePrice(TradeModuleData trade, ItemKey key) => ResolvePrice(key, trade.PriceSellMultiplier);

        private static int ResolvePrice(ItemKey key, float multiplier) => Credits.UnitPrice(TradePrice(key), multiplier);
    }
}
