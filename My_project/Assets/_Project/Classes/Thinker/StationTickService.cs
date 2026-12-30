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
                    if (module?.Data is not IndustryModuleData data || data.Recipe is not { } recipe) continue;
                    var state = (IndustryModuleState)module.State;
                    if (turn <= state.LastProductionTurn) continue;
                    state.LastProductionTurn = turn;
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

        // Для обычных рецептов количества заданы сразу на партию.
        private static void Produce(StationStorage storage, Recipe recipe, IndustryModuleState state) =>
            TryProduce(storage, recipe.CycleTurns, state, recipe.Inputs, recipe.Outputs);

        // Добыча уточняет размер партии по месторождению. Остатки меняются только при успешном выпуске.
        private static void Extract(StationStorage storage, Recipe recipe, IndustryModuleState state, float purity)
        {
            var output = recipe.Outputs[0];
            double extracted = (double)(output.Quantity * purity) + state.Remainder;
            int units = checked((int)Math.Floor(extracted));
            Span<ItemStack> inputs = stackalloc ItemStack[recipe.Inputs?.Length ?? 0];
            Span<ItemStack> outputs = stackalloc ItemStack[1];
            outputs[0] = new ItemStack(output.Key, units);
            for (int i = 0; i < inputs.Length; i++)
            {
                var item = recipe.Inputs[i];
                int quantity = item.Quantity;
                if (recipe.InputRates != null)
                {
                    var rate = recipe.InputRates[i];
                    // При низкой чистоте на первую целую единицу уходит несколько циклов.
                    // Материал для подъёма нужен уже на старте, списываем его только при выдаче.
                    if (rate.ByOutput && units == 0 &&
                        storage.GetAmount(item.Key) < rate.Required(quantity, state.ProducedUnits, 1)) return;
                    quantity = rate.ByOutput
                        ? rate.Required(quantity, state.ProducedUnits, units)
                        : rate.Required(quantity, state.ProcessedUnits, output.Quantity);
                }
                inputs[i] = new ItemStack(item.Key, quantity);
            }

            if (!TryProduce(storage, recipe.CycleTurns, state, inputs, outputs)) return;
            state.ProcessedUnits += output.Quantity;
            state.ProducedUnits += units;
            state.Remainder = extracted - units;
        }

        // Разовый начальный запас при генерации. После старта товары поступают только на склад.
        public static void InitializeExtraction(in StarSys system, in Station station, int slot,
            int inputTurns, int productionTurns)
        {
            var module = station.Modules[slot];
            var recipe = ((IndustryModuleData)module.Data).Recipe;
            var state = (IndustryModuleState)module.State;
            var storage = station.Storage;
            if (recipe?.Type != ERecipeType.Extraction || state.LastProductionTurn != 0 ||
                state.ProcessedUnits != 0 || inputTurns < 0 || productionTurns < 0)
                throw new InvalidOperationException("Начальный запас задаётся для новой линии добычи");
            var source = StationIndustry.Deposit(system, station, state.DepositId, state.ResourceId)
                ?? throw new InvalidOperationException($"Нет месторождения для {recipe.Key}");
            float purity = source.ResourcePurity;
            int initialCycles = productionTurns / recipe.CycleTurns;
            int cycles = initialCycles + inputTurns / recipe.CycleTurns;
            int volume = checked(cycles * recipe.Outputs[0].Quantity);
            int product = checked((int)Math.Ceiling((double)(recipe.Outputs[0].Quantity * purity) * cycles));
            for (int i = 0; i < (recipe.Inputs?.Length ?? 0); i++)
            {
                var input = recipe.Inputs[i];
                int amount;
                if (recipe.InputRates == null) amount = checked(input.Quantity * cycles);
                else
                {
                    var rate = recipe.InputRates[i];
                    amount = rate.Required(input.Quantity, 0, rate.ByOutput ? product : volume);
                }
                if (!storage.CanAdd(input.Key, amount))
                    throw new InvalidOperationException($"Нет места для начальных материалов {recipe.Key}");
                storage.Add(input.Key, amount);
            }
            for (int i = 0; i < initialCycles; i++)
            {
                state.ProductionProgressTurns = recipe.CycleTurns;
                Extract(storage, recipe, state, purity);
            }
        }

        // Единый порядок проверки и списания для всех линий. При простое сохраняется прогресс цикла.
        private static bool TryProduce(StationStorage storage, int cycleTurns, IndustryModuleState state,
            ReadOnlySpan<ItemStack> inputs, ReadOnlySpan<ItemStack> outputs)
        {
            foreach (var input in inputs)
                if (storage.GetAmount(input.Key) < Quantity(inputs, input.Key)) return false;

            if (state.ProductionProgressTurns < cycleTurns) state.ProductionProgressTurns++;
            // После сокращения цикла накопленных ходов уже может хватить на одну партию.
            if (state.ProductionProgressTurns < cycleTurns) return false;

            foreach (var output in outputs)
            {
                var key = output.Key;
                if (storage.GetAmount(key) - Quantity(inputs, key) + Quantity(outputs, key) > storage.Limit(key))
                    return false;
                var category = StationStorage.Category(key);
                if (storage.UsedFor(category) - Volume(inputs, category) + Volume(outputs, category)
                    > storage.CapacityFor(category)) return false;
            }

            foreach (var input in inputs) storage.Remove(input.Key, input.Quantity);
            foreach (var output in outputs) storage.Add(output.Key, output.Quantity);
            state.ProductionProgressTurns = 0;
            return true;
        }

        private static long Quantity(ReadOnlySpan<ItemStack> stacks, ItemKey key)
        {
            long sum = 0;
            foreach (var item in stacks) if (item.Key == key) sum += item.Quantity;
            return sum;
        }

        private static long Volume(ReadOnlySpan<ItemStack> stacks, ECargoType category)
        {
            long sum = 0;
            foreach (var item in stacks) if (StationStorage.Category(item.Key) == category) sum += item.Quantity;
            return sum;
        }
    }
}
