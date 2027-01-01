using System;
using System.Collections.Generic;
using System.Linq;
using _Project.DataAccess;
using _Project.Items;

namespace _Project.Industry.Recipes
{
    // Единый расчёт полного заказа из каталога для расстановки промышленности и её проверки.
    internal static class ProductionOrder
    {
        // Складываем все заявки на один продукт до округления до полной партии.
        // Время по месту выпуска — сумма занятости независимых линий, без ожидания грузов.
        internal static (Dictionary<ItemKey, long> raw, Dictionary<Recipe, long> batches, long factory, long hull)
            Calculate(IReadOnlyDictionary<ItemKey, long> mineInputs, Dictionary<ItemKey, long> demand = null,
                IReadOnlyDictionary<ItemKey, long> minimumOutput = null)
        {
            var need = new Dictionary<ItemKey, long>();
            void Require(ItemKey key, long count)
            {
                need.TryGetValue(key, out var previous);
                need[key] = checked(previous + count);
            }

            long hullTurns = 0;
            foreach (var order in CATALOG.ShipLoadouts.Values)
            {
                var hull = CATALOG.HullRecipes[order.ModelKey];
                hullTurns += hull.CycleTurns;
                foreach (var part in hull.Inputs) Require(part.Key, part.Quantity);
                foreach (var device in order.Devices)
                    Require(CATALOG.RecipesById[device.RecipeId].Outputs.Single().Key, device.Amount);
            }

            if (mineInputs != null)
                foreach (var part in mineInputs) Require(part.Key, part.Value);

            var producers = CATALOG.Recipes.ToDictionary(r => r.Outputs.Single().Key);
            var ordered = new List<Recipe>();
            var visited = new HashSet<ItemKey>();
            var visiting = new HashSet<ItemKey>();
            void Visit(ItemKey key)
            {
                if (visited.Contains(key)) return;
                if (!visiting.Add(key)) throw new InvalidOperationException($"Цикл производства {key}");
                var recipe = producers[key];
                if (recipe.Type == ERecipeType.Extraction)
                {
                    visiting.Remove(key);
                    visited.Add(key);
                    return;
                }
                foreach (var part in recipe.Inputs) Visit(part.Key);
                visiting.Remove(key);
                visited.Add(key);
                ordered.Add(recipe);
            }
            // Собираем потребность от конечных изделий до добычи без повторного обхода общих деталей.
            foreach (var product in need.Keys) Visit(product);
            long factory = 0;
            var batches = new Dictionary<Recipe, long>();
            ordered.Reverse();
            foreach (var recipe in ordered)
            {
                var output = recipe.Outputs.Single();
                // Сохраняем точный спрос до округления вверх до целой партии.
                demand?.Add(output.Key, need[output.Key]);
                // Расширенный выпуск следующих ступеней уже потребовал часть резерва. Не считаем её дважды.
                long amount = need[output.Key];
                if (minimumOutput != null && minimumOutput.TryGetValue(output.Key, out long minimum))
                    amount = Math.Max(amount, minimum);
                long cycles = (amount + output.Quantity - 1) / output.Quantity;
                need.Remove(output.Key);
                foreach (var part in recipe.Inputs) Require(part.Key, cycles * part.Quantity);
                // Местные изделия требуют деталей, но не занимают линию и не добавляют ходов.
                if (CATALOG.ProductionByRecipeId[recipe.Id].Site == EProductionSite.Factory)
                {
                    factory += cycles * recipe.CycleTurns;
                    batches.Add(recipe, cycles);
                }
            }
            return (need, batches, factory, hullTurns);
        }
    }
}
