namespace _Project.CONST
{
    // Независимые распределения для новых залежей. Точки задают накопленную вероятность и значение.
    public static class DepositConstants
    {
        public static readonly (double Probability, double Value)[] Purity =
        {
            (0, 0.10), (0.10, 0.15), (0.50, 0.25), (0.90, 0.40), (0.99, 0.60), (1, 0.80)
        };
        public static readonly (double Probability, double Value)[] Availability =
        {
            (0, 0), (0.02, 0.03), (0.10, 0.065), (0.50, 0.13), (0.925, 0.25), (0.975, 0.50), (1, 1)
        };
        public const int MiningModulesAtFullAbundance = 10; // По одному модулю за полные 10 %.
        public const int MinimumMiningModules = 1; // Даже самую малую залежь можно разрабатывать.
        public const int AbundanceDisplayScale = 10_000; // Две цифры после запятой в процентах.
        public const double AbundanceExponent = 0.4; // Большие месторождения встречаются реже мелких.
        public const float LegacyAbundance = 0.50f; // Старые карты не перегенерируем при чтении.

        // Поправка на извлечение из породы или атмосферы. При доступности 11 % множитель равен единице.
        public const decimal CostFloor = 0.5m;
        public const decimal CostScale = 0.06m;
        public const decimal AvailabilityOffset = 0.01m;
        public const decimal EasyExtraction = 0.25m;
    }
}
