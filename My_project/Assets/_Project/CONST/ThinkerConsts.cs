namespace _Project.Scripts.Const
{
    public static class ThinkerConsts
    {
        public const int BlockLimit = 200;
        public const int RetryTurns = 10;
        public const int SignalTurns = 15;
        public const float DetectionRadius = 200f;
        public const float DistressVisitRadius = DetectionRadius * 0.5f;
        public const int SeedMultiplier = 397; // Номер хода в ключе воспроизводимого выбора.
        public const int GuardTargetSeed = 79; // Выбор нарушителя при начале преследования.
        public const int GuardDefenseSeed = 83; // Выбор нападавшего для самообороны патруля.
        public const int TradeQueueSeed = 89; // Жеребьёвка команд в доке одной станции.
        public const int PatrolOrbit = 7; // Граница стартовых позиций и точек обхода тестового патруля.
        public const int ThreatTurns = 15;
        public const int OutlawTurns = 15;
        public const float PatrolTolerance = 0.1f;
        public const int LegacySaveFormat = 1; // Прототип до появления личного пилота.
        public const int ModularStationFormat = 3;
        public const int LegacyMiningThresholdFormat = 4; // В версиях 4–9 записывали порог добычи игрока.
        public const int TradeStockFormat = 5;
        public const int StationStateFormat = 6; // Единый состав дока и только активные заявки.
        public const int StationTradeSettingsFormat = 7; // Доступ к торговле и изменения игрока на следующий ход.
        public const int FreeTradeFormat = 8; // Центр и радиус торговли, последние известные заявки.
        public const int RecipeRateFormat = 9; // Нормы входных товаров и объёмы завершённых циклов.
        public const int UnrestrictedMiningFormat = 10; // Фракция больше не хранит порог добычи.
        public const int RecipeIdFormat = 11; // Линия хранит только ID рецепта из каталога.
        public const int MoneyInCentsFormat = 12; // Баланс игрока, цены станций и отчёты рынка в копейках.
        public const int DepositAbundanceFormat = 13; // Распространённость на планетах и лунах.
        public const int TradeResultFormat = 14; // Количество и сумма исполненной сделки в команде.
        public const int AttackRuleFormat = 15; // Основание автоматической погони в задаче атаки.
        public const int LocalOutlawFormat = 16; // Розыск хранится отдельно для каждой системы.
        public const int KnownStationsFormat = 17; // Станции на карте игрока сохраняются по ID, без цен.
        public const int TaskStackFormat = 18; // Правки находятся в N, приостановленные задачи принадлежат кораблю.
        public const int MotherStarUidFormat = 19; // На каждой орбите храним только UID звезды.
        public const int PopulationFormat = 20; // Численность жителей планет и лун.
        public const int OutputDispatchFormat = 21; // Простой по месту и погрузка собственной продукции.
        public const int SaveFormat = OutputDispatchFormat;
        public const int SaveCollectionLimit = 10000000;
    }
}
