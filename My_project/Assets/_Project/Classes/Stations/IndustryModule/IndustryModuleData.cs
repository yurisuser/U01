using _Project.DataAccess;
using _Project.Industry.Recipes;

namespace _Project.Scripts.Stations
{
    /// <summary>Постоянная конфигурация индустриального модуля станции.</summary>
    public sealed class IndustryModuleData : IStationModuleData
    {
        public _Project.Items.ECargoType? MiningCategory { get; internal set; } // null у производственной линии
        public int RecipeId { get; internal set; } // 0 — у линии нет задания.
        // Все линии обращаются к одному описанию. При удалении записи линия простаивает.
        public Recipe Recipe => RecipeId != 0 && CATALOG.RecipesById.TryGetValue(RecipeId, out var recipe) ? recipe : null;
        public EStationModuleType ModuleType => EStationModuleType.Industry;
    }
}
