namespace _Project.Scripts.Const
{
    // Условия из проверочных сценариев плана. Ожидаемые остатки проверяются независимо.
    internal static class StationVerificationConsts
    {
        // Штатные функции корпуса больше не выпускаются отдельными изделиями.
        public const int ProductionRecipeCount = 180;
        public const int HullRecipeCount = 12;
        public const int FactoryDeviceCount = 40;
        public const int DockDeviceCount = 55;
        public const int InterceptTurretCount = 12;
        public const int EquipmentFamilyCount = 24;
        public const int SampleMissileCount = 16;
        // Расчётный интервал для сравнения мощностей, не частота заказов фракции.
        public const int IndustrySampleTurns = 400;
        public const int OrderFactoryFamilies = 49;
        public const int OrderFactoryModules = 62;
        public const int OrderRawUnits = 11_772;
        public const int ArmedOrderRawUnits = 11_821;
        public const int OrderRawTypes = 14;
        public const int OrderFactoryTurns = 14_126;
        // Полная потребность с учётом производства входных товаров самих шахт.
        public const int SupplyPassLimit = 32;
        public const float SupplyReferencePurity = 0.25f;
        public const int SuppliedRawUnits = 16_131;
        public const int SuppliedMineLines = 76;
        public const int SuppliedFactoryLines = 69;
        public const int SuppliedFactoryTurns = 17_433;
        public const int OrderHullTurns = 270;
        public const int RawMaterialCount = 18;
        public static readonly string[] RetainedHullItemKeys =
        {
            "reactor", "energy_buffer", "main_thruster", "maneuver_thruster",
            "warp_drive", "sensor_suite", "autopilot_unit"
        };
        // Загрузчик переводит цены SQLite REAL в float.
        public const double RelativePriceTolerance = 0.000001;
        public const int FuelIceStock = 1;
        public const int FuelGasDelivery = 1;
        public const int ExpectedFuelOutput = 2;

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

        // Ожидаемые границы и объёмы для лимита 1 000 при базе 50 % и допуске 10 п. п.
        public const int TradeGoodsCount = 3;
        public const int TradeCapacity = 3_000;
        public const int TradeLimit = 1_000;
        public const int TradeStock = 800;
        public const int TradeTarget = 500;
        public const int LowerBoundary = 400;
        public const int UpperBoundary = 600;
        public const int FullSupplyLoad = 200;
        public const int ExpectedSurplus = 300;
        public const float NewPriceMultiplier = 2f;

        // Рынок поставщиков и изменение цены после назначения рейса.
        public const int SupplierLimit = 95;
        public const int CheapOffer = 92;
        public const int ExpensiveOffer = 96;
        public const int DispatchLimit = 65;
        public const int DispatchPrice = 60;
        public const int ReducedPrice = 55;
        public const int RaisedPrice = 70;
        public const int SupplyHold = 10;
        public const int SupplyEdgeJumps = 5; // Проверяем согласованную дальность независимо от игровой настройки.
        public const float SupplyTripWarpSpeed = 200f; // В отличие от транспорта для местных закупок у этого есть варп.
        public const int SupplyTripTurnLimit = 300; // Запас времени для полного рейса через пять переходов.
        public const int SmallSupplyBatch = 2; // Местное предложение при заявке на одну единицу.
        public const int SupplyNearPrice = 93; // У дальнего поставщика дешевле на один кредит.
        public const int DistantSupplyTurns = 10; // Дальность в шагах метрического движения.
        public const int SupplyLowerStock = 8; // При лимите 20 закупку открываем строго ниже восьми единиц.
        public const int SupplyTargetStock = 10;
        public const int SupplyCustomTarget = 75; // При лимите 20 нижняя граница составит 13.
        public const int SupplyCustomLowerStock = 13;
        public const int FreighterHold = 1_000; // Рабочая вместимость грузовика M с учётом оснащения.
        public const int FreighterSampleBatch = 200; // Проверяем доставку на прежней границе и ниже неё.
        public const int MetalOrderOutput = 990; // Выпуск по рецепту 105 для заказа на 12 кораблей.

        // Пустая фабрика с двумя поставщиками. Склад делится поровну между тремя товарами.
        public const int SupplyStorage = 60;
        public const int SupplyPreparationTurns = 12;
        public const int SupplyObservationTurns = 80;
        public const int FreeTraderId = VerificationConsts.PlayerShipId + 2;
        public const int TradePatrolId = FreeTraderId + 1;
        public const float CeramicBuyerMultiplier = 1.1f;
        public const int PartialDemand = 3;
        public const float DistantBuyerRange = 80f;
        public const int MinimumDeliveriesPerResource = 2;
        public const int CeramicOrePerBatch = 3;
        public const int CeramicIcePerBatch = 2;

        // Рецепты 102 и 150. Малый склад позволяет пройти порог спроса за две партии.
        public const int ChainTraderId = 3;
        public const long ChainPlayerBudget = 10_000;
        public const int CeramicOreSupply = 30;
        public const int CeramicIceSupply = 20;
        public const int ChainAlloySupply = 19;
        public const int AssemblyStorage = 50;
        public const int IndependentOreSupply = 8;
        public const int FirstDeliveryTurn = 15;
        public const int FirstAssemblyOrderTurn = 18;
        public const int AssemblyCycleTurns = 2;
        public const int RepeatOrderBatch = 2;
        public const int BatchesBeforeShortage = 7;

        // Ожидаемые заявки и результаты по складу на пять товаров.
        public const int AssemblyItemLimit = 10;
        public const int AssemblyTarget = 5;
        public const int AssemblyMinimum = 4;
        public const int AlloyPerModule = 2;
        public const int RepeatCeramicDemand = 2;
        public const int LastCeramicDelivery = 3;
        public const int ExpectedSilicatesPerBatch = 3;
        public const int ExpectedArmorCount = 8;

        // Купленная и проданная партии керамики на станции без производства.
        public const int ResalePurchase = 100;
        public const int ResaleSale = 40;
        public const int ResaleRemainder = 60;
        public const string StationCard = "Assets/_Project/UI/Prefabs/ObjectData/SysObjectData_Station.uxml";

        // Повторная разгрузка своего сырья после заполнения склада.
        public const int ReturnCapacity = 80;
        public const int ReturnLoad = 100;
        public const int ReturnInput = 10;
        public const int ReturnRemainder = 60;
        public const int ExpectedReturnOutput = 10;
        public const int ReturnObservationTurns = 105;
        public const int CustomStockPercent = 65;
        public const int ExpectedCustomSurplus = 150;

        // Две линии конкурируют за одну партию сырья.
        public const int ShortageTurns = 1_000;
        public const int BatchTurns = 10;
        public const int BatchOre = 100;
        public const int BatchIce = 20;
        public const int SupplyBatches = 3;
        public const int InitialDelay = 20;
        public const int TurnsBeforeInterruption = 4;
        public const int InterruptionTurns = 10;
        public const int ShortCycle = 1;

        // Ожидание свободного места для выпуска партии.
        public const int BlockedTurns = 60;
        public const int FactoryCapacity = 1_000;
        public const int FactoryOre = 200;
        public const int FactoryOther = 780;
        public const int FactoryCycle = 3;
        public const int FactoryInput = 40;
        public const int FactoryOutput = 100;
        public const int RestrictedOutput = 80;
        public const int MixedOutput = 10;

        // Добыча на одном месторождении и цепочка с планетой и луной.
        public const int MineCount = 5;
        public const int MineCapacity = 450;
        public const int MineOutput = 100;
        public const float MinePurity = 0.3f;
        public const int MineTestTurns = 6;
        public const int SharedMineCapacity = 2_000;
        public const int CollectionTurns = 100;
        public const int ExpectedCollected = 9_900;
        public const float DifficultDepositAvailability = 0.10f;
        public const int OreDeposit = 1;
        public const int IceDeposit = 2;
        public const float OrePurity = 0.5f;
        public const float IcePurity = 0.8f;
        // Ожидаемые остатки проверочной цепочки по рецептам базы.
        public const int ExtractionCycles = 2;
        public const int InitialOreYield = 7;
        public const int ThirdOreYield = 10; // Три партии по 7 при чистоте 50 %.
        public const int InitialIceYield = 11;
        public const int RemainingOre = 8;
        public const int RemainingIce = 22;
        public const int PlanetStation = 0;
        public const int MoonStation = 1;
        public const int Factory = 2;
        public const int Buyer = 3;
        public const int ExpectedMineYield = 150;
    }
}
