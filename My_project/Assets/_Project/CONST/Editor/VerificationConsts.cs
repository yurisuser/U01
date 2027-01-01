namespace _Project.Scripts.Const
{
    // Данные общих проверочных сценариев. В сборку игрока этот файл не попадает.
    internal static class VerificationConsts
    {
        public const int TimeoutSeconds = 10;
        public const int GalaxyStepTimeoutSeconds = 120;
        public const int ShortRunTurns = 20;
        public const int ExtendedRunTurns = 100;
        public const int EconomySamples = 3; // Независимые генерации при проверке географии сырья.
        public const int SettlementOwners = 10;
        public const int SettlementSeed = 27010101; // Первая карта исходной серии, только для проверки.
        // Первая ручная территория. Условия её проверки не участвуют в создании карты.
        public const int FreeholdsId = 8;
        public const int FreeholdsSystems = 15;
        public const int FreeholdsFactories = 12;
        public const int FreeholdsFactoryLines = 146;
        public const int FreeholdsMineLines = 106;
        // Шахты с запасом текстиля на первый период принимают дополнительные поставки до лимита.
        public static readonly (string Item, int Demand, int Consumers, int Buyers)[] FreeholdsFactoryInputs =
        {
            ("textiles", 26_426, 16, 16),
            ("hydrocarbons", 9_867, 4, 4),
            ("polymers", 9_992, 5, 5),
            ("insulating_films", 16_961, 8, 8),
            ("industrial_chemicals", 615, 3, 3),
            ("amino_acids", 2_618, 4, 4),
            ("bioagents", 2_430, 4, 4),
            ("item_506", 264, 2, 2)
        };
        public const decimal MinimumProcessingReserve = 0.30m; // Добыча и первая переработка.
        public const decimal MinimumFactoryReserve = 0.25m;
        public const int FreeholdsYardsPerSize = 2;
        public const int FreeholdsStandaloneDocks = 2;
        public const int AuxiliaryYardDistance = 2;
        public const int EconomyProductionTurns = 30; // Замер выпуска без вывоза и пополнения запасов извне.
        // Границы выборки для сравнения карт. Они не влияют на саму генерацию.
        public const float PoorPurity = 0.15f;
        public const float RichPurity = 0.40f;
        public const float HardAccess = 0.05f;
        public const float EasyAccess = 0.50f;
        public const float HighAbundance = 0.75f;
        public const double MaxDepositCorrelation = 0.10;
        public const int DepositCorrelationSample = 10_000;
        public const int LogIntervalTurns = 20;
        public const float OrbitRadiusTolerance = 0.001f; // Погрешность координат float у края системы.

        // Мир для проверки перевозок и ручного управления.
        public const int HomeSystemId = 125;
        public const int NeighborSystemId = 847;
        public const int PlayerOwnerId = 1;
        public const int SellerOwnerId = 2;
        public const int DeliveryQuantity = 100;
        public const int PartialDeliveryCapacity = 40;
        public const int DeliveryTurn = 22;
        public const int SalePrice = 2;
        public const float DockingRange = 0.1f;
        public const int PlayerShipId = 42;
        public const int PilotId = 7;

        // Очередь в доке. При двух участниках перекос старого жребия почти незаметен.
        public const int QueueStationId = 5000;
        public const int FirstBuyerId = 100;
        public const int QueueDraws = 10_000;
        public const double MaxFirstPlaceDeviation = 0.03; // Допуск в долях всей выборки.
        public const int ContestedStock = 160;
        public const int QueueDemand = 40;
        public const int SmallDelivery = 15;
        public const int QueuePriceCents = 600;

        // Свободный патруль и два нарушителя в пределах обнаружения.
        public const int GuardId = 91;
        public const int LocalOutlawId = 92;
        public const int ForeignOutlawId = 93;
        public const int SecondGuardId = 94;
        public const float PeacefulContact = 10f;
        public const float NearContact = 20f;
        public const float FarContact = 40f;

        // Состояние из файлов старых версий фиксировано и независимо от новой игры.
        public const string SaveFixtures = "_Project/Classes/Editor/Fixtures";
        public const int LegacyStationStock = 42;
        public const int LegacyDockedStock = 7;
        public const int LegacyTurn = 19;
    }
}
