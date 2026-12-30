namespace _Project.CONST
{
    /// <summary>Балансовые параметры автономной торговли индустриальных модулей.</summary>
    public static class IndustryTradeConstants
    {
        public const bool AllowExternalTradeByDefault = true; // собственные транспорты обслуживаются всегда
        public const int InitialStockTurns = 3; // стартовый запас продукции в ходах
        public const int InitialMineInputTurns = 400; // разовый запас материалов на первый расчётный период
        public const int FullPercent = 100;
        public const int StockBasePercent = 50; // целевой запас потребляемого товара в процентах его лимита
        public const int StockTolerancePercent = 10; // отклонение от цели в процентных пунктах в обе стороны
        public const int MinSupplyLoadPercent = 20; // Нижняя граница включительно при выборе поставщика для транспорта станции.
        public const int MaxSupplyRadius = 5; // От станции-покупателя до поставщика, в гиперпереходах включительно.
        // Первая оценка рейса. Реальные перелёты и стыковки выполняются командами корабля.
        public const int MaxTradeRadius = 3; // От центра области свободного торговца.
        public const int PurchaseTurns = 1; // стыковка и покупка в один ход
        public const int SaleTurns = 2; // стыковка, затем продажа
        public const int ThroughSystemTurns = 1;
        public const int TradeSelectionSeed = 71;
        public const int CargoSaleSeed = 73;
    }
}
