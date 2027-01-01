using System;
using System.Collections.Generic;
using _Project.DataAccess;
using _Project.Industry.Recipes;
using _Project.Items;
using _Project.Scripts.Galaxy.Data;
using _Project.Scripts.Stations;

namespace _Project.Scripts.Thinker
{
    public static class StationIndustry
    {
        // Проверяем будущий состав целиком до изменения модулей, прогресса и склада.
        // Повторы одной линии допустимы. Ни один выход не должен стать входом на той же станции.
        internal static bool HasSeparateProducts(StationModule[] modules, int slot = -1, Recipe replacement = null)
        {
            HashSet<ItemKey> inputs = null, outputs = null;
            for (int i = 0; i < modules.Length; i++)
            {
                if (modules[i].Data is not IndustryModuleData line) continue;
                var recipe = i == slot ? replacement : line.Recipe;
                if (recipe == null) continue;
                inputs ??= new();
                outputs ??= new();
                foreach (var input in recipe.Inputs ?? Array.Empty<ItemStack>()) inputs.Add(input.Key);
                foreach (var output in recipe.Outputs) outputs.Add(output.Key);
            }
            return inputs == null || !inputs.Overlaps(outputs);
        }

        public static bool TryBind(in StarSys system, int stationIndex, int planetIndex, int? moonIndex = null)
        {
            if (system.PlanetSysArr == null || (uint)planetIndex >= system.PlanetSysArr.Length) return false;
            var moons = system.PlanetSysArr[planetIndex].Moons;
            if (moonIndex.HasValue && (moons == null || (uint)moonIndex.Value >= moons.Length)) return false;
            ref var station = ref system.Stations[stationIndex];
            if (station.PlanetIndex.HasValue)
                return station.PlanetIndex == planetIndex && station.MoonIndex == moonIndex;
            foreach (var other in system.Stations)
                if (other.PlanetIndex == planetIndex && other.MoonIndex == moonIndex) return false;
            station.PlanetIndex = planetIndex;
            station.MoonIndex = moonIndex;
            return true;
        }

        internal static ResourceDeposit? Deposit(in StarSys system, in Station station, int depositId, int resourceId)
        {
            if (!station.PlanetIndex.HasValue) return null;
            var planet = system.PlanetSysArr[station.PlanetIndex.Value];
            var deposits = station.MoonIndex.HasValue
                ? planet.Moons[station.MoonIndex.Value].ResourceDeposits : planet.Planet.ResourceDeposits;
            if (deposits != null)
                foreach (var d in deposits)
                    if (d.DepositId == depositId && d.ResourceId == resourceId) return d;
            return null;
        }

        // Старые сохранения могут содержать рецепты без таблицы мест выпуска.
        internal static bool IsOrbitalRecipe(Recipe recipe) =>
            !CATALOG.ProductionByRecipeId.TryGetValue(recipe.Id, out var route) || route.Site == EProductionSite.OrbitalMine;

        // Проверяем наличие ресурса и совместимость линии при любой доступности месторождения.
        public static bool TryAssignMine(in StarSys system, int stationIndex, int slot, Recipe recipe, int depositId)
        {
            ref var station = ref system.Stations[stationIndex];
            var module = station.Modules[slot];
            if (module.Data is not IndustryModuleData data || !Valid(recipe) ||
                recipe.Type != ERecipeType.Extraction || recipe.Outputs.Length != 1) return false;
            if (!IsOrbitalRecipe(recipe) || !station.PlanetIndex.HasValue) return false;
            var source = system.PlanetSysArr[station.PlanetIndex.Value];
            if (station.MoonIndex.HasValue ? source.Moons[station.MoonIndex.Value].IsInhabited : source.Planet.IsInhabited)
                return false;
            var key = recipe.Outputs[0].Key;
            if (key.Type != EItemType.Item || data.MiningCategory != StationStorage.Category(key)) return false;
            foreach (var input in recipe.Inputs ?? Array.Empty<ItemStack>())
                if (station.Storage.CapacityFor(StationStorage.Category(input.Key)) == 0) return false;
            var deposit = Deposit(system, station, depositId, key.Id);
            if (!deposit.HasValue) return false;
            var state = (IndustryModuleState)module.State;
            if (data.RecipeId == recipe.Id && state.DepositId == depositId) return true;
            // Только игрок может сменить уже назначенный ресурс линии.
            if (data.Recipe != null && station.Owner?.FractionType != EFractionTypes.Player) return false;
            // Орбита закреплена за одной станцией. Занятые места считаем и при простое без сырья.
            int remaining = deposit.Value.MiningModuleLimit;
            for (int i = 0; i < station.Modules.Length; i++)
            {
                if (i == slot) continue; // Проверяем замену до снятия прежнего назначения.
                var other = station.Modules[i];
                if (other.Data is not IndustryModuleData line || !line.MiningCategory.HasValue || line.RecipeId == 0)
                    continue;
                var assigned = (IndustryModuleState)other.State;
                if (assigned.DepositId == depositId && assigned.ResourceId == key.Id && --remaining == 0)
                    return false;
            }
            if (!HasSeparateProducts(station.Modules, slot, recipe)) return false;
            Assign(station, module, recipe, key.Id, depositId);
            return true;
        }

        public static bool TryAssignRecipe(in Station station, int slot, Recipe recipe)
        {
            var module = station.Modules[slot];
            if (module.Data is not IndustryModuleData data || !Valid(recipe) ||
                recipe.Type == ERecipeType.Extraction || data.MiningCategory.HasValue) return false;
            if (!Compatible(data.Recipe, recipe)) return false;
            if (data.RecipeId == recipe.Id) return true;
            if (!HasSeparateProducts(station.Modules, slot, recipe)) return false;
            Assign(station, module, recipe, 0, 0);
            return true;
        }

        // Линия фабрики может переключать размер своего изделия. Док работает только по запросу.
        private static bool Compatible(Recipe current, Recipe next)
        {
            var routes = CATALOG.ProductionByRecipeId;
            bool known = routes.TryGetValue(next.Id, out var target);
            if (known && target.Site != EProductionSite.Factory) return false;
            if (current == null) return true;
            if (routes.TryGetValue(current.Id, out var source) && known)
                return source.Site == target.Site && source.BaseRecipeId == target.BaseRecipeId;

            // У чертежа без семейства совпасть должен основной продукт. Побочный выход может отличаться.
            return current.Outputs?.Length > 0 &&
                current.Outputs[0].Key.Equals(next.Outputs[0].Key);
        }

        private static bool Valid(Recipe recipe)
        {
            // Допускаем только описание из действующего каталога.
            if (recipe == null || !CATALOG.RecipesById.TryGetValue(recipe.Id, out var current) ||
                !ReferenceEquals(current, recipe) || recipe.Type == ERecipeType.None || recipe.CycleTurns <= 0 ||
                recipe.Outputs == null || recipe.Outputs.Length == 0) return false;
            foreach (var item in recipe.Inputs ?? Array.Empty<ItemStack>())
                if (item.Key.IsEmpty || item.Quantity <= 0) return false;
            foreach (var item in recipe.Outputs)
                if (item.Key.IsEmpty || item.Quantity <= 0) return false;
            if (recipe.InputRates != null)
            {
                if (recipe.Type != ERecipeType.Extraction || recipe.InputRates.Length != recipe.Inputs?.Length) return false;
                foreach (var rate in recipe.InputRates)
                    if (rate.PerUnits <= 0) return false;
            }
            return true;
        }

        private static void Assign(in Station station, StationModule module, Recipe recipe, int resource, int deposit)
        {
            ((IndustryModuleData)module.Data).RecipeId = recipe.Id;
            var state = (IndustryModuleState)module.State;
            state.ResourceId = resource;
            state.DepositId = deposit;
            state.ProductionProgressTurns = 0;
            state.BlockedTurns = 0;
            state.Remainder = 0;
            state.ProcessedUnits = 0;
            state.ProducedUnits = 0;
            StationTradePlanner.ConfigureGoods(station);
        }
    }
}
