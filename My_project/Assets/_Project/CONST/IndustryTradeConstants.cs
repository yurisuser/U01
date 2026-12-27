namespace _Project.CONST
{
    /// <summary>Балансовые параметры автономной торговли индустриальных модулей.</summary>
    public static class IndustryTradeConstants
    {
        public const bool AllowExternalTradeByDefault = true; // собственные транспорты обслуживаются всегда
        public const int InitialStockTurns = 3; // стартовый запас продукции в ходах
        public const int FullPercent = 100;
        public const int StockBasePercent = 50; // целевой запас потребляемого товара в процентах его лимита
        public const int StockTolerancePercent = 10; // отклонение от цели в процентных пунктах в обе стороны
        public const int MinSupplyLoadPercent = 100; // минимальная загрузка трюма при закупке для станции
    }
}
