namespace _Project.CONST
{
    /// <summary>Балансовые параметры автономной торговли индустриальных модулей.</summary>
    public static class IndustryTradeConstants
    {
        public const bool AllowExternalTradeByDefault = true; // собственные транспорты обслуживаются всегда
        public const int WareStorageCoverageTurns = 2_000; // Запас сырья и место для продукции в ходах игры.
        public const int InitialStockTurns = 3; // стартовый запас продукции в ходах игры
        public const int InitialMineInputTurns = 400; // разовый запас материалов на первый расчётный период
        public const int FullPercent = 100;
        public const int NpcPurchasePercent = 80; // Предел новых поручений, включая свои грузы в пути.
        public const int NpcPurchaseGapPercent = 10; // Минимальная нехватка до цели в процентах лимита товара.
        public const int NpcDispatchPercent = NpcPurchasePercent - NpcPurchaseGapPercent;
        public const int BlockedOutputTurns = 100; // Ходов подряд без места для готовой партии.
        public const int StockBasePercent = 50; // целевой запас потребляемого товара в процентах его лимита
        public const int StockTolerancePercent = 10; // отступ порога закупки от цели в процентных пунктах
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
