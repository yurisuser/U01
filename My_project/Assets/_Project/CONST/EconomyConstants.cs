namespace _Project.CONST
{
    /// <summary>Экономические константы проекта.</summary>
    public static class EconomyConstants
    {
        // виртуальный бюджет для определения лимитов склада по типу товара. VirtualTradeBudget/Base_price
        public const int VirtualTradeBudget = 100_000_000; 

        // фиктивные деньги для NPC (торговля не должна ограничивать их бюджетом)
        public const long NpcInfiniteMoney = long.MaxValue / 4;

        // Наценка к стоимости компонентов при расчёте базовой цены партии в каталоге.
        public const double ProductionMarkup = 0.15;
        public const int CentsPerCredit = 100; // Единица расчёта сделок и баланса.

        // максимальное относительное отклонение цены ордера от базовой (0.2 = +/-20%)
        public const float MaxPriceDelta = 0.2f;
    }
}
