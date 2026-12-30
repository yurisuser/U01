using System;
using System.Collections.Generic;
using System.Linq;
using _Project.DataAccess;
using _Project.Industry.Recipes;
using _Project.Items;
using _Project.Scripts.Galaxy.Data;
using _Project.Scripts.Stations;
using _Project.Scripts.Thinker;
using static _Project.Scripts.Const.StationVerificationConsts;
using static _Project.Scripts.Editor.StationVerification;
using static _Project.Scripts.Stations.StationFactory;

namespace _Project.Scripts.Editor
{
    internal static class ProductionCatalogVerification
    {
        // Проходим цепочки от источников, чтобы обнаружить и отсутствующие входы, и циклы.
        internal static void VerifyShipOrders(HashSet<ItemKey> raw, HashSet<ItemKey> products)
        {
            var sources = new HashSet<ItemKey>();
            var cloud = Goods("worm_trail_matter");
            foreach (var recipe in CATALOG.Recipes.Where(r => r.Type == ERecipeType.Extraction))
            {
                Check(recipe.CycleTurns > 0 && recipe.Inputs?.Length is null or 0 && recipe.Outputs.Length == 1 &&
                    recipe.Outputs[0].Quantity > 0 && sources.Add(recipe.Outputs[0].Key), $"Ошибка добычи {recipe.Key}");
                var output = recipe.Outputs[0];
                var site = CATALOG.ProductionByRecipeId[recipe.Id].Site;
                Check((site == EProductionSite.OrbitalMine) == !output.Key.Equals(cloud) &&
                    CATALOG.ItemsById[output.Id].IsMineable == !output.Key.Equals(cloud), $"Источник {recipe.Key}");
            }
            Check(sources.SetEquals(raw), "Перечень источников не совпадает с потребностями производства");

            HashSet<ItemKey> Reachable(IEnumerable<ItemKey> initial)
            {
                var available = new HashSet<ItemKey>(initial);
                int previous;
                do
                {
                    previous = available.Count;
                    foreach (var recipe in CATALOG.Recipes)
                        if (recipe.Type != ERecipeType.Extraction && recipe.Inputs.All(x => available.Contains(x.Key)))
                            available.Add(recipe.Outputs[0].Key);
                } while (available.Count != previous);
                return available;
            }
            Check(Reachable(sources).IsSupersetOf(products), "Промышленная цепочка содержит цикл или недоступный вход");
            var families = CATALOG.ProductionByRecipeId.Values.Where(r => r.Size != EEquipmentSize.None)
                .GroupBy(r => r.BaseRecipeId).ToArray();
            var sizes = Enum.GetValues(typeof(EEquipmentSize)).Cast<EEquipmentSize>().Where(x => x != EEquipmentSize.None);
            Check(families.Length == EquipmentFamilyCount &&
                families.All(group => group.Select(r => r.Size).OrderBy(size => size).SequenceEqual(sizes)),
                "Неполная линейка размеров оснащения");

            // Штатные заказы должны собираться и до появления облаков в галактике.
            sources.Remove(cloud);
            var ordinary = Reachable(sources);
            Check(CATALOG.HullRecipes.Count == HullRecipeCount && CATALOG.ShipLoadouts.Count == HullRecipeCount &&
                CATALOG.ShipLoadouts.Values.Select(x => x.ModelKey).Distinct().Count() == HullRecipeCount,
                "Для каждого базового корпуса нужен штатный комплект");
            int factory = 0, dock = 0, intercept = 0;
            foreach (var order in CATALOG.ShipLoadouts.Values)
            {
                var hull = CATALOG.HullRecipes[order.ModelKey];
                Check(hull.Inputs.All(x => ordinary.Contains(x.Key)), $"Недоступен корпус {order.ModelKey}");
                foreach (var device in order.Devices)
                {
                    var recipe = CATALOG.RecipesById[device.RecipeId];
                    Check(ordinary.Contains(recipe.Outputs[0].Key), $"Недоступно изделие {recipe.Key} для {order.Key}");
                    if (CATALOG.ProductionByRecipeId[device.RecipeId].Site == EProductionSite.Factory)
                        factory += device.Amount;
                    else
                        dock += device.Amount;
                    intercept += device.InterceptCount;
                }
            }
            Check(factory == FactoryDeviceCount && dock == DockDeviceCount && intercept == InterceptTurretCount,
                $"Штатный заказ: завод {factory}, док {dock}, из них с перехватом {intercept}");
            VerifyCatalogBatches();
            VerifyMaterials(0, OrderRawUnits);
            VerifyMaterials(SampleMissileCount, ArmedOrderRawUnits);
        }

        // Проверяем фактический расход и выход каждого изделия на складе за одну полную партию.
        private static void VerifyCatalogBatches()
        {
            foreach (var recipe in CATALOG.Recipes.Where(r => r.Type != ERecipeType.Extraction))
            {
                var station = Port(1, false, ProductionLine(recipe.Id), Store(ECargoType.Solid, MainStorage),
                    Store(ECargoType.Gas, MainStorage), Store(ECargoType.Liquid, MainStorage));
                var system = new StarSys { Stations = new[] { station } };
                int turn = 0;
                foreach (var part in recipe.Inputs) station.Cargo.Add(part.Key, part.Quantity);
                var output = recipe.Outputs.Single();
                while (turn < recipe.CycleTurns - 1) StationTickService.TickTurn(system, ++turn);
                Check(station.Cargo.GetAmount(output.Key) == 0 &&
                    recipe.Inputs.All(x => station.Cargo.GetAmount(x.Key) == x.Quantity), $"Ранний выпуск {recipe.Key}");
                StationTickService.TickTurn(system, ++turn);
                Check(station.Cargo.GetAmount(output.Key) == output.Quantity &&
                    recipe.Inputs.All(x => station.Cargo.GetAmount(x.Key) == 0), $"Ошибка партии {recipe.Key}");
            }

            Recipe For(string key)
            {
                var product = Goods(key);
                return CATALOG.Recipes.Single(r => r.Outputs[0].Key.Equals(product));
            }
            var laser = For("combat_laser");
            var booster = For("shield_booster");
            var port = Port(1, false, ProductionLine(laser.Id), ProductionLine(booster.Id), Store(ECargoType.Solid, MainStorage));
            int factory = LineSlot(port);
            int dock = Array.FindLastIndex(port.Modules, m => m.Data is IndustryModuleData);
            Check(!StationIndustry.TryAssignRecipe(port, factory, For("shield_generator")) &&
                !StationIndustry.TryAssignRecipe(port, factory, booster) &&
                StationIndustry.TryAssignRecipe(port, factory, For("combat_laser_xl")) &&
                !StationIndustry.TryAssignRecipe(port, dock, laser) &&
                StationIndustry.TryAssignRecipe(port, dock, For("mining_laser")), "Нарушена специализация линий");
        }

        // Складываем все заявки на один продукт до округления до полной партии.
        // Время по месту выпуска — сумма занятости независимых линий, без ожидания грузов.
        private static void VerifyMaterials(int missiles, int expectedRaw)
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
            if (missiles > 0) Require(Goods("guided_missiles"), missiles);

            var producers = CATALOG.Recipes.ToDictionary(r => r.Outputs.Single().Key);
            var ordered = new List<Recipe>();
            var visited = new HashSet<ItemKey>();
            void Visit(ItemKey key)
            {
                if (!visited.Add(key)) return;
                var recipe = producers[key];
                if (recipe.Type == ERecipeType.Extraction) return;
                foreach (var part in recipe.Inputs) Visit(part.Key);
                ordered.Add(recipe);
            }
            // Циклы и отсутствующие источники уже проверены при обходе от сырья к изделиям.
            foreach (var product in need.Keys) Visit(product);
            long factory = 0, dock = 0;
            ordered.Reverse();
            foreach (var recipe in ordered)
            {
                var output = recipe.Outputs.Single();
                long cycles = (need[output.Key] + output.Quantity - 1) / output.Quantity;
                need.Remove(output.Key);
                foreach (var part in recipe.Inputs) Require(part.Key, cycles * part.Quantity);
                if (CATALOG.ProductionByRecipeId[recipe.Id].Site == EProductionSite.EquipmentDock)
                    dock += cycles * recipe.CycleTurns;
                else
                    factory += cycles * recipe.CycleTurns;
            }
            Check(need.Count == OrderRawTypes && need.Values.Sum() == expectedRaw,
                $"Заказ с {missiles} ракетами потребовал {need.Values.Sum()} ед. сырья из {need.Count} источников");
            if (missiles == 0)
                Check(hullTurns == OrderHullTurns && factory == OrderFactoryTurns && dock == OrderDockTurns,
                    $"Загрузка линий в ходах. Корпуса {hullTurns}, фабрики {factory}, доки {dock}");
        }
    }
}
