using System;
using System.Collections.Generic;
using _Project.DataAccess;
using _Project.Industry.Recipes;
using _Project.Items;
using _Project.Scripts.Stations;

namespace _Project.Scripts.Thinker
{
    // Подготовка комплекта при подтверждении заказа. Резервами и выдачей управляет вызывающая сторона.
    public static class NpcEquipmentDock
    {
        public static bool TryPrepare(in Station station, IReadOnlyList<LoadoutDevice> order,
            IReadOnlyDictionary<ItemKey, int> reserved)
        {
            if (station.Owner == null || station.Owner.FractionType == EFractionTypes.Player ||
                station.Storage == null || station.Modules == null || order == null || order.Count == 0 ||
                reserved == null || !Array.Exists(station.Modules, m => m?.Type == EStationModuleType.Equipment))
                return false;

            var storage = station.Storage;
            long Free(ItemKey key)
            {
                reserved.TryGetValue(key, out int held);
                int stock = storage.GetAmount(key);
                return held < 0 || held > stock ? -1 : stock - held;
            }

            // Сначала суммируем повторные позиции, иначе один готовый прибор может покрыть два запроса.
            var requested = new Dictionary<int, int>();
            foreach (var device in order)
            {
                requested.TryGetValue(device.RecipeId, out int count);
                if (device.Amount <= 0 || device.Amount > int.MaxValue - count) return false;
                requested[device.RecipeId] = count + device.Amount;
            }

            var parts = new Dictionary<ItemKey, int>();
            var assembled = new Dictionary<ItemKey, int>();
            foreach (var entry in requested)
            {
                if (!CATALOG.ProductionByRecipeId.TryGetValue(entry.Key, out var route) ||
                    route.Size == EEquipmentSize.None || !CATALOG.RecipesById.TryGetValue(entry.Key, out var recipe) ||
                    recipe.Outputs.Length != 1 || recipe.Outputs[0].Quantity != 1) return false;
                var key = recipe.Outputs[0].Key;
                long free = Free(key);
                if (free < 0) return false;
                if (free >= entry.Value) continue;

                // Готовые заводские изделия заменить деталями нельзя.
                if (route.Site != EProductionSite.EquipmentDock || recipe.Inputs.Length == 0) return false;
                int missing = entry.Value - (int)free;
                if (!assembled.TryAdd(key, missing)) return false;
                foreach (var part in recipe.Inputs)
                {
                    parts.TryGetValue(part.Key, out int used);
                    long required = used + (long)missing * part.Quantity;
                    if (part.Quantity <= 0 || required > Free(part.Key)) return false;
                    parts[part.Key] = (int)required;
                }
            }

            // Проверяем общий объём после списания деталей, пока склад ещё не изменён.
            var volumes = new Dictionary<ECargoType, long>();
            void ChangeVolume(ItemKey key, int delta)
            {
                var category = StationStorage.Category(key);
                volumes.TryGetValue(category, out long change);
                volumes[category] = change + delta;
            }
            foreach (var part in parts) ChangeVolume(part.Key, -part.Value);
            foreach (var product in assembled)
            {
                if ((long)storage.GetAmount(product.Key) + product.Value > storage.Limit(product.Key)) return false;
                ChangeVolume(product.Key, product.Value);
            }
            foreach (var change in volumes)
                if (storage.UsedFor(change.Key) + change.Value > storage.CapacityFor(change.Key)) return false;

            // Все позиции обеспечены. Выдача или бронирование готового комплекта возможны в этом же ходу.
            foreach (var part in parts) storage.Remove(part.Key, part.Value);
            foreach (var product in assembled) storage.Add(product.Key, product.Value);
            return true;
        }
    }
}
