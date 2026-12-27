namespace _Project.Scripts.Const
{
    // Начальные значения для первой производственной цепочки.
    public static class StationConsts
    {
        // Каркас и оборудование.
        public const float BaseHull = 100f;
        public const int InitialModuleLevel = 1;
        public const int SmallSlots = 10;
        public const int MediumSlots = 20;
        public const int LargeSlots = 50;
        public const int ReactorPower = 50;
        public const int ModulePower = 5;
        public const int StorageCapacity = 100_000;
        public const float InitialMiningThreshold = 0.15f; // Минимальная доступность для фракции игрока.
        public const double ShareSumTolerance = 1e-8; // допустимое отклонение суммы долей от единицы

        // Расстановка в системе. Радиусы указаны в номерах орбит.
        public const int FallbackOrbit = 4;
        public const int PreferredOrbit = 5;
        public const int MinimumOrbit = 3;
        public const int MiningLinesPerSystem = 3;
        public const int PlacementAttempts = 32;
        public const int PlacementStepsPerHalfOrbit = 3;
        public const float PlacementStepRadians = UnityEngine.Mathf.PI / PlacementStepsPerHalfOrbit;
        public const float MinimumDirectionSquared = 0.0001f;
    }
}
