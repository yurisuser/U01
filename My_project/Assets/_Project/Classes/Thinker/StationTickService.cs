using System;
using _Project.DataAccess;
using _Project.Industry.Recipes;
using _Project.Items;
using _Project.Scripts.Galaxy.Data;
using _Project.Scripts.Stations;

namespace _Project.Scripts.Thinker
{
    // Линии видят фактический остаток после предыдущей линии. Резервов нет.
    public static class StationTickService
    {
        public static void TickTurn(in StarSys system, int turn)
        {
            if (system.Stations == null) return;
            foreach (var station in system.Stations)
            {
                if (station.Modules == null) continue;
                foreach (var module in station.Modules)
                {
                    if (module?.Data is not IndustryModuleData data || data.Recipe == null) continue;
                    var state = (IndustryModuleState)module.State;
                    if (turn <= state.LastProductionTurn) continue;
                    state.LastProductionTurn = turn;
                    var recipe = data.Recipe;
                    if (recipe.Type == ERecipeType.Extraction)
                    {
                        var deposit = StationIndustry.Deposit(system, station, state.DepositId, state.ResourceId);
                        if (deposit.HasValue) Extract(station.Storage, recipe, state, deposit.Value.ResourcePurity);
                    }
                    // Старая линия в сохранении не должна выпускать оборудование дока без заказа.
                    else if (!CATALOG.ProductionByRecipeId.TryGetValue(recipe.Id, out var route) ||
                             route.Site == EProductionSite.Factory)
                        Produce(station.Storage, recipe, state);
                }
            }
        }

        private static bool Ready(Recipe recipe, IndustryModuleState state)
        {
            if (state.ProductionProgressTurns < recipe.CycleTurns) state.ProductionProgressTurns++;
            return state.ProductionProgressTurns == recipe.CycleTurns;
        }

        private static void Extract(StationStorage storage, Recipe recipe, IndustryModuleState state, float purity)
        {
            var output = recipe.Outputs[0];
            int space = storage.FreeFor(output.Key);
            if (space == 0 || !Ready(recipe, state)) return;
            if (AddExtraction(storage, state, output, purity, 1)) state.ProductionProgressTurns = 0;
        }

        // Для стартового запаса и игрового цикла действуют одинаковые правила округления.
        internal static bool AddExtraction(StationStorage storage, IndustryModuleState state, ItemStack output,
            float purity, int cycles)
        {
            double extracted = cycles * (double)(output.Quantity * purity) + state.Remainder;
            int units = checked((int)Math.Floor(extracted));
            if (!storage.CanAdd(output.Key, units)) return false;
            storage.Add(output.Key, units);
            state.Remainder = extracted - units;
            return true;
        }

        private static void Produce(StationStorage storage, Recipe recipe, IndustryModuleState state)
        {
            var inputs = recipe.Inputs ?? Array.Empty<ItemStack>();
            foreach (var input in inputs)
                if (storage.GetAmount(input.Key) < Quantity(inputs, input.Key)) return;

            if (!Ready(recipe, state)) return;
            // Всё сырьё и вся продукция учитываются до первого изменения склада.
            foreach (var output in recipe.Outputs)
            {
                var key = output.Key;
                if (storage.GetAmount(key) - Quantity(inputs, key) + Quantity(recipe.Outputs, key) > storage.Limit(key))
                    return;
                var category = StationStorage.Category(key);
                if (storage.UsedFor(category) - Volume(inputs, category) + Volume(recipe.Outputs, category)
                    > storage.CapacityFor(category)) return;
            }

            foreach (var input in inputs) storage.Remove(input.Key, input.Quantity);
            foreach (var output in recipe.Outputs) storage.Add(output.Key, output.Quantity);
            state.ProductionProgressTurns = 0;
        }

        private static long Quantity(ItemStack[] stacks, ItemKey key)
        {
            long sum = 0;
            foreach (var item in stacks) if (item.Key == key) sum += item.Quantity;
            return sum;
        }

        private static long Volume(ItemStack[] stacks, ECargoType category)
        {
            long sum = 0;
            foreach (var item in stacks) if (StationStorage.Category(item.Key) == category) sum += item.Quantity;
            return sum;
        }
    }
}
