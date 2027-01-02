namespace _Project.Scripts.Const
{
    // Условия из проверочных сценариев плана. Ожидаемые остатки проверяются независимо.
    internal static class StationVerificationConsts
    {
        // Штатные функции корпуса больше не выпускаются отдельными изделиями.
        public const int MaximumInputRatio = 3;
        public static readonly int[] RetiredItemIds = { 504, 505, 507, 517, 610, 611 };
        public static readonly int[] RetiredRecipeIds = { 104, 112, 208, 209, 211, 212 };
        // Ожидаемые пары проверяем независимо от содержимого базы. Порядок задаёт основание нормы.
        public static readonly (string Extraction, string Lift, int[] Recipes)[] MineMaterials =
        {
            ("ceramics", "carbons", new[] { 1, 14 }),
            ("refined_metals", "textiles", new[] { 2 }),
            ("ceramics", "silicates", new[] { 3, 12, 13 }),
            ("refined_metals", "silicates", new[] { 4, 15 }),
            ("ceramics", "textiles", new[] { 5 }),
            ("carbons", "textiles", new[] { 6, 7, 8 }),
            ("refined_metals", "carbons", new[] { 9, 10, 11 }),
            ("ceramics", "refined_metals", new[] { 16, 17 })
        };
        public const int ProductionRecipeCount = 174;
        public const int HullRecipeCount = 12;
        public const int InputMaterialCount = 74;
        public const int MinimumMaterialUses = 2;
        public const int FactoryDeviceCount = 40;
        public const int DockDeviceCount = 55;
        public const int InterceptTurretCount = 12;
        public const int EquipmentFamilyCount = 24;
        public const int SampleMissileCount = 16;
        public const int ProbeBatchSize = 4;
        public const int SupplyLinesPerTransport = 3; // Только для изолированной проверки Фрихолда.
        public const int SupplyPeriods = 3;
        // Расчётный интервал для сравнения мощностей, не частота заказов фракции.
        public const int IndustrySampleTurns = 400;
        public const int OrderFactoryFamilies = 59;
        public const int OrderFactoryModules = 79;
        public const int OrderRawUnits = 75_312;
        public const int ArmedOrderRawUnits = 75_560;
        public const int OrderRawTypes = 17;
        public const int OrderFactoryTurns = 20_629;
        // Полная потребность с учётом производства входных товаров самих шахт.
        public const int SupplyPassLimit = 32;
        public const float SupplyReferencePurity = 0.25f;
        public const float SupplyReferenceAvailability = 0.11f;
        // Контроль стоимости до округления до целых единиц. Допуск учитывает точность норм в базе.
        public const double ExpectedMiningCostShare = 0.30;
        public const double MiningCostShareTolerance = 0.00001;
        public const float PlanetAbundance = 0.27f;
        public const float MoonAbundance = 0.83f;
        public const float ExpectedOldAbundance = 0.50f;
        public const int FullMineBatchOutput = 1_163;
        public const int FullMineBatchTextiles = 424;
        public static readonly (float Availability, int Metals)[] MineralInputCases =
        {
            (0f, 2_753), (0.05f, 636), (0.11f, 424), (0.25f, 310), (0.50f, 66), (0.75f, 28), (1f, 15)
        };
        public const int SuppliedRawUnits = 104_645;
        public const int SuppliedMineLines = 98;
        public const int SuppliedFactoryLines = 86;
        public const int SuppliedFactoryTurns = 23_603;
        // Пробная карта для контрольного заказа. Система → завод → базовые рецепты линий.
        public const int MinimumSourceCount = 2;
        public const int ExpectedFactoryLinesWithBackup = 135;
        public const int ExpectedMineLinesWithBackup = 104;
        public static readonly int[][][] FactoryLayout =
        {
            new[]
            {
                new[] { 103, 107, 109, 116, 117, 117, 122, 125, 131, 134, 213 },
                new[] { 101, 102, 105, 110, 111, 118, 135, 138, 139, 145, 147 }
            },
            new[]
            {
                new[] { 101, 103, 117, 121, 123, 124, 130, 152, 153, 154, 210 },
                new[] { 105, 129, 133, 142, 144, 146, 150, 151, 156, 162, 182, 183, 184 },
                new[] { 101, 102, 108, 120, 132, 137, 140, 141, 143, 148, 149, 155 }
            },
            new[]
            {
                new[] { 101, 105, 105, 108, 115, 120, 124, 133, 137, 138, 155, 182 },
                new[] { 126, 129, 130, 134, 144, 150, 151, 152, 156, 162, 183, 184 },
                new[] { 102, 113, 114, 117, 117, 122, 131, 136, 141, 142, 153 },
                new[] { 101, 102, 108, 111, 132, 140, 143, 148, 149, 154 }
            },
            new[]
            {
                new[] { 101, 102, 106, 107, 109, 110, 115, 119, 128, 136, 213 }
            },
            new[]
            {
                new[] { 102, 114, 118, 121, 123, 126, 128, 146, 210 },
                new[] { 102, 105, 105, 106, 113, 116, 119, 125, 135, 139, 145, 147 }
            }
        };
        public const int OrderHullTurns = 270;
        public const int RawMaterialCount = 18;
        public static readonly string[] RetainedHullItemKeys =
        {
            "reactor", "energy_buffer", "main_thruster", "maneuver_thruster",
            "warp_drive", "sensor_suite", "autopilot_unit"
        };
        // Базовые цены SQLite REAL проходят по цепочке без округления до копеек.
        public const double RelativePriceTolerance = 0.000001;
        public const int FuelIceStock = 5;
        public const int FuelGasDelivery = 5;
        public const int ExpectedFuelOutput = 2;

        // Два модуля керамики и одна шахта минералов. Ожидания заданы независимо от игрового плана.
        public const int WarehouseTestCycles = 200;
        public const int DualOreLimit = 6_000;
        public const int DualIceLimit = 4_000;
        public const int DualCeramicLimit = 4_000;
        public const int MineMetalLimit = 4_139;
        public const int MineTextileLimit = 1_274;
        public const int MineMineralLimit = 3_500;

        // Сравнение денежных форматов при неизменной структуре файла.
        public const int OldCreditFormat = 11;
        public const int OldCreditBalance = 127;
        public const int OldCreditPrice = 4;
        public const int ConvertedBalance = 12_700;
        public const int ConvertedPrice = 400;
        public const int GrapheneCents = 123;
        public const int GrapheneSale = 3;
        public const int GrapheneTotal = 369;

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
        public const int FullSupplyLoad = 200;
        public const float NewPriceMultiplier = 2f;

        // Цены предложений и бюджет в копейках.
        public const int SupplierLimit = 9_500;
        public const int CheapOffer = 9_200;
        public const int ExpensiveOffer = 9_600;
        public const int DispatchLimit = 6_500;
        public const int DispatchPrice = 6_000;
        public const int ReducedPrice = 5_500;
        public const int RaisedPrice = 7_000;
        public const int SupplyHold = 10;
        public const int SupplyEdgeJumps = 5; // Проверяем согласованную дальность независимо от игровой настройки.
        public const float SupplyTripWarpSpeed = 200f; // В отличие от транспорта для местных закупок у этого есть варп.
        public const int SupplyTripTurnLimit = 300; // Запас времени для полного рейса через пять переходов.
        public const int SmallSupplyBatch = 2; // Местное предложение при заявке на одну единицу.
        public const int SupplyNearPrice = 9_300; // У дальнего поставщика дешевле на один кредит.
        public const int DistantSupplyTurns = 10; // Дальность в шагах метрического движения.
        public const int SupplyLowerStock = 8; // При лимите 20 закупку открываем строго ниже восьми единиц.
        public const int SupplyTargetStock = 10;
        public const int SupplyCustomTarget = 75; // При лимите 20 нижняя граница составит 13.
        public const int SupplyCustomLowerStock = 13;
        public const int FreighterHold = 1_000; // Рабочая вместимость грузовика M с учётом оснащения.
        public const int FreighterSampleBatch = 200; // Проверяем доставку на прежней границе и ниже неё.
        public const int MetalOrderOutput = 990; // Крупная контрольная партия в пределах трюма M.

        // Пустая фабрика с двумя поставщиками. Склад делится поровну между тремя товарами.
        public const int SupplyStorage = 60;
        public const int ProductionTestHold = 50;
        public const int ProductionTestStorage = 300;
        public const int NpcTestLimit = 100;
        public const int NpcTestThreshold = 70;
        public const int NpcTestTarget = 80;
        public const int NpcTestStock = 41;
        public const int NpcDispatchDelay = 100;
        public const int CeramicBatchOutput = 10;
        public const int ArmorBatchOutput = 25;
        public const int MiningMetalsPerCycle = 21;
        public const int MiningFirstTextiles = 7;
        public const int MiningNextTextiles = 6;
        public const int SupplyPreparationTurns = 12;
        public const int SupplyObservationTurns = 80;
        public const int FreeTraderId = VerificationConsts.PlayerShipId + 2;
        public const int TradePatrolId = FreeTraderId + 1;
        public const float CeramicBuyerMultiplier = 1.1f;
        public const int PartialDemand = 3;
        public const float DistantBuyerRange = 80f;
        public const int MinimumDeliveriesPerResource = 2;
        public const int CeramicOrePerBatch = 15;
        public const int CeramicIcePerBatch = 10;

        // Рецепты 102 и 150. Малый склад позволяет пройти порог спроса за две партии.
        public const int ChainTraderId = 3;
        public const long ChainPlayerBudget = 1_000_000;
        public const int CeramicOreSupply = 150;
        public const int CeramicIceSupply = 100;
        public const int ChainCompositeSupply = 262;
        public const int CompositePerModule = 35;
        public const int CeramicPerModule = 13;
        public const int IndependentCarbonSupply = 14;
        public const int ChainAlloySupply = 160;
        public const int AssemblyStorage = 728;
        public const int IndependentOreSupply = 28;
        public const int FirstDeliveryTurn = 18;
        public const int FirstAssemblyOrderTurn = 21;
        public const int AssemblyCycleTurns = 2;
        public const int RepeatOrderBatch = 2;
        public const int BatchesBeforeShortage = 6;

        // Ожидаемые заявки и результаты по складу на семь товаров.
        public const int AssemblyItemLimit = 104;
        public const int AssemblyTarget = 52;
        public const int AssemblyMinimum = 42;
        public const int AlloyPerModule = 18;
        public const int RepeatCeramicDemand = 26;
        public const int LastCeramicDelivery = 22;
        public const int ExpectedSilicatesPerBatch = 22;
        public const int ExpectedArmorCount = 175;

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
        public const int CustomStockTarget = 650;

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
        public const float ParallelAbundance = 0.50f;
        public const float LimitedOreAbundance = 0.22f;
        public const float LimitedIceAbundance = 0.65f;
        public const int ExpectedOreLines = 2;
        public const int ExpectedIceLines = 6;
        public static readonly (float Abundance, int Limit)[] MiningLimitCases =
        {
            (0f, 1), (0.0999f, 1), (0.10f, 1), (0.19999f, 1), (0.20f, 2),
            (0.30f, 3), (0.40f, 4), (0.50f, 5), (0.60f, 6), (0.70f, 7),
            (0.80f, 8), (0.90f, 9), (0.99999f, 9), (1f, 10)
        };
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
        public const int LegacyOreStock = 3; // Первая партия по старому рецепту сохранена на четвёртом ходу.
        public const int LegacyIceStock = 5;
        public const int LegacyOreAfterCycle = 21; // Следующая партия по новому рецепту с прежним дробным остатком.
        public const int LegacyIceAfterCycle = 33;
        public const int InitialOreYield = 35;
        public const int ThirdOreYield = 52; // Три партии по 35 при чистоте 50 %.
        public const int InitialIceYield = 56;
        public const int RemainingOre = 42;
        public const int RemainingIce = 110;
        public const int PlanetStation = 0;
        public const int MoonStation = 1;
        public const int Factory = 2;
        public const int Buyer = 3;
        public const int ExpectedMineYield = 150;
    }
}
