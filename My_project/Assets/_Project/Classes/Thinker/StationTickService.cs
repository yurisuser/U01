using System;
using _Project.CONST;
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
                    int blocked = state.LastProductionTurn == turn - 1 ? state.BlockedTurns : 0;
                    state.LastProductionTurn = turn;
                    state.BlockedTurns = 0;
                    if (recipe.Type == ERecipeType.Extraction)
                    {
                        var deposit = StationIndustry.Deposit(system, station, state.DepositId, state.ResourceId);
                        if (deposit.HasValue) Extract(station.Storage, recipe, state, deposit.Value, blocked);
                    }
                    // Старая линия в сохранении не должна выпускать оборудование дока без заказа.
                    else if (!CATALOG.ProductionByRecipeId.TryGetValue(recipe.Id, out var route) ||
                             route.Site == EProductionSite.Factory)
                        TryProduce(station.Storage, recipe.CycleTurns, state, recipe.Inputs, recipe.Outputs, blocked);
                }
            }
        }

        // Тот же расчёт партии нужен в момент погрузки. Другой покупатель уже мог освободить место.
        internal static ItemKey BlockedProduct(in StarSys system, in Station station, IndustryModuleData line, IndustryModuleState state)
        {
            if (state.BlockedTurns < IndustryTradeConstants.BlockedOutputTurns || line.Recipe is not { } recipe ||
                state.ProductionProgressTurns < recipe.CycleTurns) return default;
            var storage = station.Storage;
            if (recipe.Type != ERecipeType.Extraction)
                return HasInputs(storage, recipe.Inputs) ? MissingSpace(storage, recipe.Inputs, recipe.Outputs) : default;

            var deposit = StationIndustry.Deposit(system, station, state.DepositId, state.ResourceId);
            if (!deposit.HasValue) return default;
            Span<ItemStack> inputs = stackalloc ItemStack[recipe.Inputs?.Length ?? 0];
            Span<ItemStack> outputs = stackalloc ItemStack[1];
            if (!ExtractionBatch(storage, recipe, state, deposit.Value, inputs, outputs, out _) ||
                !HasInputs(storage, inputs)) return default;
            return MissingSpace(storage, inputs, outputs);
        }

        private static bool ExtractionBatch(StationStorage storage, Recipe recipe, IndustryModuleState state,
            in ResourceDeposit deposit, Span<ItemStack> inputs, Span<ItemStack> outputs, out double extracted)
        {
            var output = recipe.Outputs[0];
            extracted = (double)(output.Quantity * deposit.ResourcePurity) + state.Remainder;
            int units = checked((int)Math.Floor(extracted));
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
                        storage.GetAmount(item.Key) < rate.Required(quantity, state.ProducedUnits, 1, deposit.Availability)) return false;
                    quantity = rate.ByOutput
                        ? rate.Required(quantity, state.ProducedUnits, units, deposit.Availability)
                        : rate.Required(quantity, state.ProcessedUnits, output.Quantity, deposit.Availability);
                }
                inputs[i] = new ItemStack(item.Key, quantity);
            }

            return true;
        }

        // Разовый стартовый запас не засчитывается в простой.
        private static void Extract(StationStorage storage, Recipe recipe, IndustryModuleState state,
            in ResourceDeposit deposit, int blocked = 0)
        {
            Span<ItemStack> inputs = stackalloc ItemStack[recipe.Inputs?.Length ?? 0];
            Span<ItemStack> outputs = stackalloc ItemStack[1];
            if (!ExtractionBatch(storage, recipe, state, deposit, inputs, outputs, out double extracted) ||
                !TryProduce(storage, recipe.CycleTurns, state, inputs, outputs, blocked)) return;
            state.ProcessedUnits += recipe.Outputs[0].Quantity;
            state.Remainder = extracted - outputs[0].Quantity;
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
            // Сначала учитываем завершённые циклы чертежа для стартового выпуска, затем запас на добычу.
            int capacityCycles = ProductionStoragePlan.CoverageCycles(recipe);
            int initialCycles = Math.Min(productionTurns / recipe.CycleTurns, capacityCycles);
            int cycles = initialCycles + Math.Min(inputTurns / recipe.CycleTurns, capacityCycles - initialCycles);
            int product = ProductionStoragePlan.Extracted(recipe, purity, cycles);
            Span<ItemStack> materials = stackalloc ItemStack[recipe.Inputs?.Length ?? 0];
            for (int i = 0; i < materials.Length; i++)
            {
                int amount = ProductionStoragePlan.Input(recipe, i, cycles, product, source.Availability);
                materials[i] = new ItemStack(recipe.Inputs[i].Key, amount);
            }
            if (!MissingSpace(storage, ReadOnlySpan<ItemStack>.Empty, materials).IsEmpty)
                throw new InvalidOperationException($"Нет места для начальных материалов {recipe.Key}");
            foreach (var material in materials) storage.Add(material.Key, material.Quantity);
            for (int i = 0; i < initialCycles; i++)
            {
                state.ProductionProgressTurns = recipe.CycleTurns;
                Extract(storage, recipe, state, source);
            }
        }

        // Единый порядок проверки и списания для всех линий. При простое сохраняется прогресс цикла.
        private static bool TryProduce(StationStorage storage, int cycleTurns, IndustryModuleState state,
            ReadOnlySpan<ItemStack> inputs, ReadOnlySpan<ItemStack> outputs, int blocked)
        {
            if (!HasInputs(storage, inputs)) return false;

            if (state.ProductionProgressTurns < cycleTurns) state.ProductionProgressTurns++;
            // После сокращения цикла накопленных ходов уже может хватить на одну партию.
            if (state.ProductionProgressTurns < cycleTurns) return false;

            if (!MissingSpace(storage, inputs, outputs).IsEmpty)
            {
                if (state.LastProductionTurn > 0) state.BlockedTurns = blocked + 1;
                return false;
            }

            foreach (var input in inputs) storage.Remove(input.Key, input.Quantity);
            // Считаем фактическое зачисление со всех выходов линии, в том числе за одноходовый цикл.
            foreach (var output in outputs)
            {
                storage.Add(output.Key, output.Quantity);
                state.ProducedUnits += output.Quantity;
            }
            state.ProductionProgressTurns = 0;
            return true;
        }

        private static bool HasInputs(StationStorage storage, ReadOnlySpan<ItemStack> inputs)
        {
            foreach (var input in inputs)
                if (storage.GetAmount(input.Key) < Quantity(inputs, input.Key)) return false;
            return true;
        }

        // Учитываем место, которое освободится при фактическом списании сырья.
        private static ItemKey MissingSpace(StationStorage storage, ReadOnlySpan<ItemStack> inputs, ReadOnlySpan<ItemStack> outputs)
        {
            foreach (var output in outputs)
            {
                var key = output.Key;
                if (storage.GetAmount(key) - Quantity(inputs, key) + Quantity(outputs, key) > storage.Limit(key))
                    return key;
                var category = StationStorage.Category(key);
                if (storage.UsedFor(category) - Volume(inputs, category) + Volume(outputs, category)
                    > storage.CapacityFor(category)) return key;
            }
            return default;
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
