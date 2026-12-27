using _Project.Industry.Recipes;

namespace _Project.Scripts.Stations
{
    /// <summary>Постоянная конфигурация индустриального модуля станции.</summary>
    public sealed class IndustryModuleData : IStationModuleData
    {
        public _Project.Items.ECargoType? MiningCategory { get; internal set; } // null у производственной линии
        public Recipe Recipe { get; internal set; } // рецепт, установленный в модуль
        public EStationModuleType ModuleType => EStationModuleType.Industry;
    }
}
