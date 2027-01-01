using System;
using System.Collections.Generic;
using System.Linq;
using static _Project.Scripts.Const.SettlementRules;

namespace _Project.Scripts.NPC.Fraction.Create
{
    // Индексы в исходном массиве. Столица и две верфи закреплены, четыре промышленных района подбираются.
    internal sealed class SettlementTerritory
    {
        public readonly int[] Systems;
        public readonly int Neighbour;
        public readonly int Outside;
        public readonly int Depth;
        public readonly int CapitalDepth;
        public readonly int Cycles;
        public long Cost { get; private set; } = long.MaxValue;
        public int[] Sites { get; private set; }
        private readonly int[,] _distance;
        private readonly int[] _native;

        public SettlementTerritory(int[] systems, int neighbour, int[][] links, int[] sectors)
        {
            Systems = systems;
            Neighbour = neighbour;
            int home = sectors[systems[Capital]];
            int count = systems.Length;
            Outside = systems.Count(i => sectors[i] != home);
            // Участок за единственным внешним переходом оставляем окраиной, если ядро помещается дома.
            _native = Enumerable.Range(0, count).Where(i => sectors[systems[i]] == home).ToArray();

            var border = new List<int>();
            _distance = new int[count, count];
            int arcs = 0;
            for (int i = 0; i < count; i++)
            {
                var adjacent = links[systems[i]];
                int local = 0;
                for (int j = 0; j < count; j++)
                {
                    bool direct = Array.IndexOf(adjacent, systems[j]) >= 0;
                    if (direct) local++;
                    _distance[i, j] = i == j ? 0 : direct ? 1 : count;
                }
                if (local < adjacent.Length) border.Add(i);
                arcs += local;
            }
            // Кратчайшие пути по фактической территории, включая добавленные окраины.
            for (int k = 0; k < count; k++)
            for (int i = 0; i < count; i++)
            for (int j = 0; j < count; j++)
                _distance[i, j] = Math.Min(_distance[i, j], _distance[i, k] + _distance[k, j]);

            if (border.Count == 0 || Enumerable.Range(0, count).Any(i => _distance[Capital, i] >= count))
                return;
            Cycles = arcs / 2 - count + 1;
            CapitalDepth = border.Min(i => _distance[Capital, i]);
            Depth = Math.Min(CapitalDepth, border.Min(i => Math.Min(_distance[SmallYard, i], _distance[LargeYard, i])));
        }

        // Для каждого варианта владений меняем местами промышленность, сохраняя состав каждого района.
        public bool PlaceIndustry(SettlementIndustry industry, bool allowOutside)
        {
            int[] eligible = allowOutside ? Enumerable.Range(0, Systems.Length).ToArray() : _native;
            int[] yards = { Capital, SmallYard, LargeYard };
            if (Depth < MinimumDepth || !yards.All(y => eligible.Contains(y)) ||
                _distance[Capital, SmallYard] != YardDistance || _distance[Capital, LargeYard] != YardDistance)
                return false;
            var free = eligible.Except(yards).ToArray();
            var distant = free.Where(i => yards.All(y => _distance[y, i] > 1)).ToArray();
            int[] sites = new int[Roles.Length];
            int[] yardChoices = { SmallYard, LargeYard };
            foreach (int mid in free)
            foreach (int foundry in free)
            {
                if (mid == foundry || yards.Any(y => _distance[y, mid] != 1 && _distance[y, foundry] != 1)) continue;
                foreach (int west in distant)
                foreach (int east in distant)
                {
                    if (west == east || west == mid || east == mid || west == foundry || east == foundry) continue;
                    // Две вспомогательные верфи взаимозаменяемы по положению, но их заказы различаются.
                    foreach (int small in yardChoices)
                    {
                        sites[Capital] = Capital;
                        sites[SmallYard] = small;
                        sites[LargeYard] = small == SmallYard ? LargeYard : SmallYard;
                        sites[Mid] = mid;
                        sites[Foundry] = foundry;
                        sites[WestBelt] = west;
                        sites[EastBelt] = east;
                        if (!industry.TryCost(_distance, sites, out long cost) || cost >= Cost) continue;
                        Cost = cost;
                        Sites = sites.Select(i => Systems[i]).ToArray();
                    }
                }
            }
            return Sites != null;
        }
    }
}
