using System.Collections.Generic;
using _Project.Items;

namespace _Project.Scripts.Stations
{
    /// <summary>Конфиг торгового модуля.</summary>
    public sealed class TradeModuleData : IStationModuleData
    {
        // У большинства станций действуют стандартные настройки, словарь нужен только при изменениях игрока.
        internal Dictionary<ItemKey, int> StockTargetPercent;
        public StationTradeSettings Settings { get; internal set; } = StationTradeSettings.Default;
        public float PriceBuyMultiplier = 1.0f; // множитель цен покупки
        public float PriceSellMultiplier = 1.0f; // множитель цен продажи
        public EStationModuleType ModuleType => EStationModuleType.Trade; // идентификатор типа
    }
}
