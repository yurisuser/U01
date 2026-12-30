using System;
using System.Collections.Generic;
using System.Linq;
using _Project.CONST;
using _Project.Industry.Recipes;
using _Project.Items;
using _Project.Scripts.Galaxy.Data;
using _Project.Scripts.Stations;

namespace _Project.Scripts.Thinker
{
    // Размеры складов при создании производственной станции. Действующие склады и доли игрока не меняем.
    public sealed class ProductionStoragePlan
    {
        private readonly Dictionary<ECargoType, Dictionary<ItemKey, int>> _limits = new();

        // Для каждой линии учитываем одновременно запас сырья и место для вывоза продукции.
        public void AddLine(Recipe recipe, ResourceDeposit? source = null)
        {
            int cycles = IndustryTradeConstants.StorageCycles;
            if (recipe.Type == ERecipeType.Extraction && !source.HasValue)
                throw new ArgumentException("Для расчёта склада шахты нужно месторождение");
            var deposit = source.GetValueOrDefault();
            if (!(deposit.ResourcePurity >= 0f && deposit.ResourcePurity <= 1f))
                throw new ArgumentOutOfRangeException(nameof(source));

            // У шахты один продукт. При обычном производстве на складе учитываем каждый выход.
            int product = recipe.Type == ERecipeType.Extraction ? Extracted(recipe, deposit.ResourcePurity, cycles) : 0;
            foreach (var output in recipe.Outputs)
                Reserve(output.Key, recipe.Type == ERecipeType.Extraction ? product : checked(output.Quantity * cycles));
            for (int i = 0; i < (recipe.Inputs?.Length ?? 0); i++)
                Reserve(recipe.Inputs[i].Key, Input(recipe, i, cycles, product, deposit.Availability));
        }

        // Верхняя целая граница учитывает дробный остаток. При заполнении склада сам товар не создаётся.
        internal static int Extracted(Recipe recipe, float purity, int cycles) =>
            checked((int)Math.Ceiling((double)(recipe.Outputs[0].Quantity * purity) * cycles));

        // Одна норма для планирования склада и разовой стартовой поставки. Округление отдельно по линии.
        internal static int Input(Recipe recipe, int index, int cycles, int product, float availability)
        {
            int quantity = recipe.Inputs[index].Quantity;
            if (recipe.InputRates == null) return checked(quantity * cycles);
            var rate = recipe.InputRates[index];
            int volume = rate.ByOutput ? product : checked(cycles * recipe.Outputs[0].Quantity);
            return rate.Required(quantity, 0, volume, availability);
        }

        // Расход одного товара на нескольких линиях суммируется внутри его категории.
        private void Reserve(ItemKey key, int amount)
        {
            var category = StationStorage.Category(key);
            if (!_limits.TryGetValue(category, out var goods)) _limits.Add(category, goods = new());
            goods.TryGetValue(key, out int current);
            goods[key] = checked(current + Math.Max(1, amount));
        }

        public IEnumerable<StationModule> Stores()
        {
            foreach (var pair in _limits)
                yield return StationFactory.Store(pair.Key, pair.Value.Values.Sum());
        }

        // Назначаем доли один раз после привязки всех рецептов, до поступления стартового груза.
        public void Apply(StationStorage storage)
        {
            foreach (var (category, goods) in _limits)
            {
                int total = goods.Values.Sum();
                var shares = goods.ToDictionary(p => p.Key, p => (double)p.Value / total);
                if (storage.CapacityFor(category) != total || !storage.SetShares(category, shares))
                    throw new InvalidOperationException($"Склад {category} не соответствует производственным линиям");
            }
        }
    }
}
