namespace _Project.Scripts.Const
{
    // Условия заселения государств на исходной сети гиперпереходов.
    internal static class SettlementRules
    {
        public const int MapAttempts = 5; // На новой карте повторяем только отказ подбора территории.
        public const int TemplateOwner = 8; // Промышленность Freeholds, имена из каталога владельца.
        public const int MinimumSystems = 13;
        public const int PreferredSystems = 15;
        public const int MaximumSystems = 16;
        public const int ExtensionLimit = 3; // Если дома уже хватает места.
        public const int YardDistance = 2;
        public const int PreferredDepth = 2;
        public const int MinimumDepth = 1;
        public const int MinimumSources = 2;
        public const int SupplyTurns = 400;
        public const int LayoutsPerNeighbour = 3; // Число географических вариантов для сравнения зон.
        public const int Capital = 0, SmallYard = 1, LargeYard = 2, Mid = 3, Foundry = 4, WestBelt = 5, EastBelt = 6;
        public static readonly string[] Roles =
            { "capital", "smallYard", "largeYard", "mid", "foundry", "westBelt", "eastBelt" };
    }
}
