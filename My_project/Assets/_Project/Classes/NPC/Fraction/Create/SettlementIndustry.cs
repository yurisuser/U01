using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using _Project.CONST;
using _Project.DataAccess;
using _Project.Industry.Recipes;
using _Project.Items;
using _Project.Scripts.Stations;
using _Project.Scripts.Thinker;
using static _Project.Scripts.Const.SettlementRules;
using static _Project.Scripts.NPC.Fraction.Create.FractionScenarioHandler;

namespace _Project.Scripts.NPC.Fraction.Create
{
    // Один расчёт на шаблон. Меняются адреса районов, а состав линий и полный заказ остаются прежними.
    internal sealed class SettlementIndustry
    {
        private readonly Dictionary<ItemKey, long[]> _balance = new();
        private readonly Dictionary<int, List<int>> _sources = new();
        private readonly SettlementSupply _supply;

        public SettlementIndustry(ScenarioSystem[] core)
        {
            var mineInputs = new Dictionary<ItemKey, long>();
            for (int zone = 0; zone < core.Length; zone++)
            {
                foreach (var planet in core[zone].planets ?? Array.Empty<ScenarioPlanet>())
                {
                    AddMines(zone, planet.deposits, mineInputs);
                    foreach (var moon in planet.moons ?? Array.Empty<ScenarioMoon>())
                        AddMines(zone, moon.deposits, mineInputs);
                }
                foreach (var station in core[zone].stations)
                    foreach (int id in station.recipes ?? Array.Empty<int>())
                        Source(CATALOG.ProductionByRecipeId[id].BaseRecipeId, zone);
            }
            foreach (var entry in _sources)
                if (entry.Value.Distinct().Count() < MinimumSources)
                    throw new InvalidDataException($"У рецепта {entry.Key} нет второго района выпуска");

            var order = ProductionOrder.Calculate(mineInputs);
            // У размеров одного семейства общий парк линий. Каждую целую партию назначаем на свободнейшую.
            var busy = _sources.ToDictionary(p => p.Key, p => new int[p.Value.Count]);
            foreach (var pair in order.batches.OrderBy(p => p.Key.Id))
            {
                var recipe = pair.Key;
                int family = CATALOG.ProductionByRecipeId[recipe.Id].BaseRecipeId;
                var load = busy[family];
                for (long batch = 0; batch < pair.Value; batch++)
                {
                    int slot = Array.IndexOf(load, load.Min());
                    load[slot] += recipe.CycleTurns;
                    if (load[slot] > SupplyTurns)
                        throw new InvalidDataException($"Исчерпано время линий {recipe.Key}");
                    int zone = _sources[family][slot];
                    foreach (var input in recipe.Inputs) Add(input.Key, zone, -2L * input.Quantity);
                    foreach (var output in recipe.Outputs) Add(output.Key, zone, 2L * output.Quantity);
                }
            }

            // По половине заказов каждого размера у столицы и соответствующей вспомогательной верфи.
            // Чтобы не терять нечётные количества, расчётная единица здесь равна половине товара.
            foreach (var ship in CATALOG.ShipLoadouts.Values)
            {
                var hull = CATALOG.HullRecipes[ship.ModelKey];
                int yard = hull.Size == EEquipmentSize.S || hull.Size == EEquipmentSize.M ? SmallYard : LargeYard;
                foreach (var part in hull.Inputs) Deliver(yard, part.Key, part.Quantity);
                foreach (var device in ship.Devices)
                {
                    var recipe = CATALOG.RecipesById[device.RecipeId];
                    if (CATALOG.ProductionByRecipeId[recipe.Id].Site == EProductionSite.EquipmentDock)
                    {
                        if (recipe.Outputs.Single().Quantity != 1)
                            throw new InvalidDataException($"Ожидалась поштучная сборка в доке: {recipe.Key}");
                        foreach (var part in recipe.Inputs) Deliver(yard, part.Key, (long)device.Amount * part.Quantity);
                    }
                    else Deliver(yard, recipe.Outputs.Single().Key, device.Amount);
                }
            }
            foreach (var pair in _balance)
                if (pair.Value.Sum() < 0) throw new InvalidDataException($"Не хватает {pair.Key} на полный заказ");
            _supply = new SettlementSupply(_balance.Values, Roles.Length);
        }

        private void Add(ItemKey key, int zone, long quantity)
        {
            if (!_balance.TryGetValue(key, out var units)) _balance[key] = units = new long[Roles.Length];
            units[zone] += quantity;
        }

        private void Deliver(int yard, ItemKey key, long quantity)
        {
            Add(key, Capital, -quantity);
            Add(key, yard, -quantity);
        }

        private void Source(int recipe, int zone)
        {
            if (!_sources.TryGetValue(recipe, out var zones)) _sources[recipe] = zones = new List<int>();
            zones.Add(zone);
        }

        private void AddMines(int zone, ScenarioDeposit[] deposits, Dictionary<ItemKey, long> mineInputs)
        {
            foreach (var deposit in deposits ?? Array.Empty<ScenarioDeposit>())
            {
                if (deposit.lines == 0) continue;
                int item = CATALOG.Items.Single(x => x.Key == deposit.resource && x.IsMineable).Id;
                var recipe = StationSectorSeeder.FindExtractionRecipe(item) ??
                    throw new InvalidDataException($"Нет рецепта шахты {deposit.resource}");
                Source(recipe.Id, zone);
                var output = recipe.Outputs.Single();
                int cycles = SupplyTurns / recipe.CycleTurns;
                int produced = (int)Math.Floor(cycles * (double)(output.Quantity * deposit.purity));
                Add(output.Key, zone, 2L * produced * deposit.lines);
                for (int i = 0; i < recipe.Inputs.Length; i++)
                {
                    var input = recipe.Inputs[i];
                    long amount = (long)deposit.lines * ProductionStoragePlan.Input(
                        recipe, i, cycles, produced, deposit.availability);
                    mineInputs.TryGetValue(input.Key, out long previous);
                    mineInputs[input.Key] = previous + amount;
                    Add(input.Key, zone, -2L * amount);
                }
            }
        }

        public bool TryCost(int[,] distances, int[] sites, out long total)
        {
            total = 0;
            // Запасной источник может не выпускать партию в обычном заказе, но должен быть доступен.
            foreach (var sources in _sources.Values)
                foreach (int site in sites)
                {
                    bool reachable = false;
                    foreach (int zone in sources)
                        if (distances[site, sites[zone]] <= IndustryTradeConstants.MaxSupplyRadius)
                        {
                            reachable = true;
                            break;
                        }
                    if (!reachable) return false;
                }
            return _supply.TryCost(distances, sites, out total);
        }
    }
}
