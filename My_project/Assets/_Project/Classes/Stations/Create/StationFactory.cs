using System;
using System.Collections.Generic;
using _Project.DataAccess;
using _Project.Industry.Recipes;
using _Project.Items;
using _Project.Scripts.Const;
using _Project.Scripts.Core;
using _Project.Scripts.Galaxy.Data;
using _Project.Scripts.NPC.Fraction;
using _Project.Scripts.Thinker;

namespace _Project.Scripts.Stations
{
    public static class StationFactory
    {
        public static Station Create(StationTypeDef def, UID uid, Fraction owner)
        {
            var modules = Array.ConvertAll(def.DefaultModules, type => Module(type));
            return Create(def, uid, owner, modules);
        }

        public static Station Create(StationTypeDef def, UID uid, Fraction owner, StationModule[] modules)
        {
            var station = new Station
            {
                Uid = uid, Owner = owner, TypeKey = def.Key, PrefabKey = def.PrefabKey,
                Frame = def.Frame, Hull = def.BaseHull, Storage = new StationStorage()
            };
            if (!TryConfigure(ref station, modules))
                throw new ArgumentException("Станцию нельзя ввести в строй", nameof(modules));
            return station;
        }

        // Для каждого места создаётся собственное состояние.
        public static StationModule Module(EStationModuleType type, int? power = null)
        {
            var module = new StationModule
            {
                Type = type, Level = StationConsts.InitialModuleLevel,
                Power = power ?? (type == EStationModuleType.Reactor ? StationConsts.ReactorPower : StationConsts.ModulePower)
            };
            switch (type)
            {
                case EStationModuleType.Storage:
                    module.Data = new StorageModuleData { Capacity = StationConsts.StorageCapacity };
                    break;
                case EStationModuleType.Dock:
                    module.Data = new DockModuleData();
                    module.State = new DockModuleState();
                    break;
                case EStationModuleType.Industry:
                    module.Data = new IndustryModuleData();
                    module.State = new IndustryModuleState();
                    break;
                case EStationModuleType.Trade:
                    module.Data = new TradeModuleData();
                    module.State = new TradeModuleState();
                    break;
                case EStationModuleType.Reactor:
                case EStationModuleType.Equipment:
                case EStationModuleType.Administration:
                    break;
                default: throw new ArgumentOutOfRangeException(nameof(type));
            }
            return module;
        }

        // Подбираем питание после установки всех потребителей, включая склады.
        internal static void AddReactors(List<StationModule> modules)
        {
            long demand = 0;
            foreach (var module in modules)
                demand += module.Type == EStationModuleType.Reactor ? -module.Power : module.Power;
            for (; demand > 0; demand -= StationConsts.ReactorPower)
                modules.Add(Module(EStationModuleType.Reactor));
        }

        // Установленный рецепт хранит специализацию линии и в снимке, и в сохранении.
        public static StationModule ProductionLine(int recipeId)
        {
            if (!CATALOG.ProductionByRecipeId.TryGetValue(recipeId, out var route) ||
                route.Site != EProductionSite.Factory)
                throw new ArgumentException("Для линии нужен заводской рецепт.", nameof(recipeId));
            var module = Module(EStationModuleType.Industry);
            ((IndustryModuleData)module.Data).RecipeId = recipeId;
            return module;
        }

        public static StationModule Mine(ECargoType category)
        {
            var module = Module(EStationModuleType.Industry);
            ((IndustryModuleData)module.Data).MiningCategory = category;
            return module;
        }

        public static StationModule Store(ECargoType category, int capacity)
        {
            var module = Module(EStationModuleType.Storage);
            module.Data = new StorageModuleData { Category = category, Capacity = capacity };
            return module;
        }

        // Проверяем итоговую конфигурацию целиком до изменения мощности и запасов.
        internal static bool TryConfigure(ref Station station, StationModule[] modules)
        {
            if (modules == null || modules.Length > station.SlotCount) return false;
            long supply = 0, demand = 0, capacity = 0;
            // Одна служба приёма и один рынок на станцию. Проверяем до изменения склада.
            bool dock = false, trade = false;
            for (int i = 0; i < modules.Length; i++)
            {
                var module = modules[i];
                if (module == null || module.Power < 0 || module.Data != null && module.Data.ModuleType != module.Type)
                    return false;
                for (int j = 0; j < i; j++)
                    if (ReferenceEquals(modules[j], module)) return false;
                if (module.Type == EStationModuleType.Reactor)
                {
                    supply += module.Power;
                    continue;
                }
                demand += module.Power;
                switch (module.Type)
                {
                    case EStationModuleType.Dock:
                        if (dock || module.State is not DockModuleState || module.Data is not DockModuleData) return false;
                        dock = true;
                        break;
                    case EStationModuleType.Storage:
                        if (module.Data is not StorageModuleData data || data.Capacity <= 0 ||
                            !Enum.IsDefined(typeof(ECargoType), data.Category)) return false;
                        capacity += data.Capacity;
                        break;
                    case EStationModuleType.Industry:
                        if (module.State is not IndustryModuleState || module.Data is not IndustryModuleData line) return false;
                        if (line.MiningCategory.HasValue && !Enum.IsDefined(typeof(ECargoType), line.MiningCategory.Value)) return false;
                        // Сохраняем свои назначения. Новые шахты привязываются к залежи только через TryAssignMine.
                        if (line.MiningCategory.HasValue && line.RecipeId != 0 &&
                            (station.Modules == null || Array.IndexOf(station.Modules, module) < 0)) return false;
                        break;
                    case EStationModuleType.Trade:
                        if (trade || module.State is not TradeModuleState || module.Data is not TradeModuleData) return false;
                        trade = true;
                        break;
                    case EStationModuleType.Equipment:
                        // Собственный док оборудования игрока пока не предусмотрен.
                        if (station.Owner == null || station.Owner.FractionType == EFractionTypes.Player) return false;
                        break;
                    case EStationModuleType.Administration: break;
                    default: return false;
                }
            }
            if (!dock || supply == 0 || demand > supply || supply > int.MaxValue || capacity > int.MaxValue) return false;
            if (!StationIndustry.HasSeparateProducts(modules)) return false;
            station.PowerCapacity = (int)supply;
            station.PowerDemand = (int)demand;
            station.Modules = (StationModule[])modules.Clone();
            StationTradePlanner.ConfigureGoods(station);
            return true;
        }

        // Применяется в рабочем снимке. Содержимое дока переживает замену его оборудования.
        public static bool TryRefit(ref StarSys system, int index, StationModule[] modules)
        {
            ref var station = ref system.Stations[index];
            var dock = Array.Find(station.Modules, m => m.Type == EStationModuleType.Dock);
            if (!TryConfigure(ref station, modules)) return false;
            Array.Find(station.Modules, m => m.Type == EStationModuleType.Dock).State = dock.State;
            var overflow = station.Storage.RemoveOverflow();
            if (overflow == null) return true;
            int n = system.Containers?.Length ?? 0;
            Array.Resize(ref system.Containers, n + 1);
            system.Containers[n] = new CargoContainer { Position = station.Position, Cargo = overflow };
            return true;
        }
    }
}
