namespace _Project.Scripts.Const
{
    // Условия из проверочных сценариев плана. Ожидаемые остатки проверяются независимо.
    internal static class StationVerificationConsts
    {
        // Установка дополнительной линии на загруженную станцию.
        public const int DockDemand = 90;
        public const int ReactorSupply = 100;
        public const int ExtraDemand = 20;
        public const int ExtraSupply = 10;

        // Настройка долей и демонтаж второго склада.
        public const int MainStorage = 1_000;
        public const int ExtraStorage = 2_000;
        public const int SmallStorage = 500;
        public const int LiquidStorage = 100;
        public const int OreStock = 1_400;
        public const int IceStock = 300;
        public const int CarbonStock = 200;
        public const int CeramicStock = 100;
        public const double OreShare = 0.5;
        public const double IceShare = 0.3;
        public const double CarbonShare = 0.2;

        // Две линии конкурируют за одну партию сырья.
        public const int ShortageTurns = 1_000;
        public const int BatchTurns = 10;
        public const int BatchOre = 100;
        public const int BatchIce = 20;

        // Ожидание свободного места для выпуска партии.
        public const int BlockedTurns = 60;
        public const int FactoryCapacity = 1_000;
        public const int FactoryOre = 200;
        public const int FactoryOther = 780;
        public const int FactoryCycle = 3;
        public const int FactoryInput = 40;
        public const int FactoryOutput = 100;
        public const int MixedOutput = 10;

        // Добыча на одном месторождении и цепочка с планетой и луной.
        public const int MineCount = 5;
        public const int MineCapacity = 450;
        public const int MineOutput = 100;
        public const float MinePurity = 0.3f;
        public const int MineTestTurns = 6;
        public const int OreDeposit = 1;
        public const int IceDeposit = 2;
        public const float OrePurity = 0.5f;
        public const float IcePurity = 0.8f;
        public const float OreAvailability = 0.6f;
        public const float LowerTechnology = 0.5f;
        public const float HigherTechnology = 0.7f;
        public const int ExtractionCycles = 2;
        public const int PlanetStation = 0;
        public const int MoonStation = 1;
        public const int Factory = 2;
        public const int Buyer = 3;
        public const int ExpectedMineYield = 150;
    }
}
