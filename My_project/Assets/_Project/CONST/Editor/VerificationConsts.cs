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
        public const int EconomyProductionTurns = 30; // Замер выпуска без вывоза и пополнения запасов извне.
        public const int LogIntervalTurns = 20;
        public const float OrbitRadiusTolerance = 0.001f; // Погрешность координат float у края системы.

        // Мир для проверки перевозок и ручного управления.
        public const int PlayerOwnerId = 1;
        public const int SellerOwnerId = 2;
        public const int DeliveryQuantity = 100;
        public const int PartialDeliveryCapacity = 40;
        public const int DeliveryTurn = 22;
        public const int SalePrice = 2;
        public const float DockingRange = 0.1f;
        public const int PlayerShipId = 42;
        public const int PilotId = 7;

        // Состояние из файлов старых версий фиксировано и независимо от новой игры.
        public const string SaveFixtures = "_Project/Classes/Editor/Fixtures";
        public const int LegacyStationStock = 42;
        public const int LegacyDockedStock = 7;
        public const int LegacyTurn = 19;
    }
}
