using System;
using System.Collections.Generic;
using System.Data;
using _Project.Industry.Recipes;
using _Project.Items;

namespace _Project.DataAccess
{
    // Таблицы заказа читаем при загрузке каталога. Состав уже запущенной линии в сохранении не меняем.
    internal static class ProductionCatalogReader
    {
        internal static void Load(out IReadOnlyDictionary<int, RecipeProduction> production,
            out IReadOnlyDictionary<string, HullRecipe> hulls, out IReadOnlyDictionary<string, ShipLoadout> loadouts)
        {
            var routes = new Dictionary<int, RecipeProduction>();
            var frames = new Dictionary<string, HullRecipe>(StringComparer.Ordinal);
            var orders = new Dictionary<string, ShipLoadout>(StringComparer.Ordinal);
            production = routes;
            hulls = frames;
            loadouts = orders;

            using var connection = GameDatabaseLite.OpenConnection();
            using var cmd = connection.CreateCommand();
            // До появления размерных вариантов у старого каталога нет отдельных таблиц верфи.
            cmd.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name='recipe_production'";
            if (cmd.ExecuteScalar() == null) return;

            cmd.CommandText = "SELECT recipe_id, base_recipe_id, site, size FROM recipe_production";
            using (var row = cmd.ExecuteReader())
            {
                while (row.Read())
                {
                    int id = row.GetInt32(0);
                    var site = Parse<EProductionSite>(row.GetString(2));
                    var size = row.GetString(3);
                    routes.Add(id, new RecipeProduction(row.GetInt32(1), site,
                        size.Length == 0 ? EEquipmentSize.None : Parse<EEquipmentSize>(size)));
                }
            }

            // Не допускаем безымянных вариантов или подмены источника добычи обычным производством.
            if (routes.Count != CATALOG.Recipes.Count)
                throw new InvalidOperationException("Не совпадают перечни рецептов и мест выпуска.");
            foreach (var recipe in CATALOG.Recipes)
            {
                if (!routes.TryGetValue(recipe.Id, out var route) ||
                    !routes.TryGetValue(route.BaseRecipeId, out var family) || family.Site != route.Site ||
                    family.BaseRecipeId != route.BaseRecipeId ||
                    (route.Size != EEquipmentSize.None && family.Size != EEquipmentSize.S) ||
                    (recipe.Type == ERecipeType.Extraction) !=
                    (route.Site == EProductionSite.OrbitalMine || route.Site == EProductionSite.CloudCollector))
                    throw new InvalidOperationException($"Некорректное место выпуска или семейство рецепта {recipe.Key}.");
            }

            ReadHulls(cmd, frames);
            ReadLoadouts(cmd, routes, frames, orders);
        }

        private static T Parse<T>(string text) where T : struct, Enum
        {
            if (Enum.TryParse(text, out T value) && Enum.IsDefined(typeof(T), value) && !value.Equals(default(T)))
                return value;
            throw new InvalidOperationException($"Неизвестное значение {typeof(T).Name}: {text}");
        }

        private static void ReadHulls(IDbCommand cmd, Dictionary<string, HullRecipe> frames)
        {
            var parts = new Dictionary<string, List<ItemStack>>(StringComparer.Ordinal);
            cmd.CommandText = @"SELECT h.model_key, i.id, h.amount FROM hull_recipe_inputs h
LEFT JOIN items i ON i.key=h.item_key ORDER BY h.model_key, h.item_key";
            using (var row = cmd.ExecuteReader())
            {
                while (row.Read())
                {
                    string key = row.GetString(0);
                    if (row.IsDBNull(1) || row.GetInt32(2) <= 0)
                        throw new InvalidOperationException($"Некорректный компонент корпуса {key}.");
                    if (!parts.TryGetValue(key, out var list)) parts.Add(key, list = new List<ItemStack>());
                    list.Add(new ItemStack(new ItemKey(EItemType.Item, row.GetInt32(1)), row.GetInt32(2)));
                }
            }
            cmd.CommandText = "SELECT model_key, display_name, size, cycle_turns FROM hull_recipes ORDER BY model_key";
            using var hull = cmd.ExecuteReader();
            while (hull.Read())
            {
                string key = hull.GetString(0);
                if (!parts.TryGetValue(key, out var list) || hull.GetInt32(3) <= 0)
                    throw new InvalidOperationException($"Не задан состав или срок сборки корпуса {key}.");
                frames.Add(key, new HullRecipe(key, hull.GetString(1), Parse<EEquipmentSize>(hull.GetString(2)),
                    hull.GetInt32(3), list.ToArray()));
            }
        }

        private static void ReadLoadouts(IDbCommand cmd, Dictionary<int, RecipeProduction> routes,
            Dictionary<string, HullRecipe> frames, Dictionary<string, ShipLoadout> orders)
        {
            var devices = new Dictionary<string, List<LoadoutDevice>>(StringComparer.Ordinal);
            cmd.CommandText = @"SELECT loadout_key, recipe_id, amount, intercept_count
FROM ship_loadout_devices ORDER BY loadout_key, recipe_id";
            using (var row = cmd.ExecuteReader())
            {
                while (row.Read())
                {
                    string key = row.GetString(0);
                    int id = row.GetInt32(1), amount = row.GetInt32(2), intercept = row.GetInt32(3);
                    if (!routes.TryGetValue(id, out var route) || route.Size == EEquipmentSize.None ||
                        amount <= 0 || intercept < 0 || intercept > amount)
                        throw new InvalidOperationException($"Некорректное устройство {id} в комплекте {key}.");
                    if (!devices.TryGetValue(key, out var list)) devices.Add(key, list = new List<LoadoutDevice>());
                    list.Add(new LoadoutDevice(id, amount, intercept));
                }
            }
            cmd.CommandText = "SELECT key, model_key, role FROM ship_loadouts ORDER BY key";
            using var order = cmd.ExecuteReader();
            while (order.Read())
            {
                string key = order.GetString(0), model = order.GetString(1);
                if (!frames.ContainsKey(model) || !devices.TryGetValue(key, out var list))
                    throw new InvalidOperationException($"Не задан корпус или оборудование для комплекта {key}.");
                orders.Add(key, new ShipLoadout(key, model, order.GetString(2), list.ToArray()));
            }
        }
    }
}
