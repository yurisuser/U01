using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using _Project.DataAccess;
using _Project.Scripts.Galaxy.Data;
using static _Project.Scripts.Const.SettlementRules;
using static _Project.Scripts.NPC.Fraction.Create.FractionScenarioHandler;

namespace _Project.Scripts.NPC.Fraction.Create
{
    // Подбор работает только с индексами готовой карты. До согласования всех территорий мир не меняется.
    internal sealed class SettlementPlanner
    {
        private readonly int[] _sectors;
        private readonly int[][] _links;
        private readonly HashSet<int> _reserved;
        private readonly ScenarioSystem[] _core;
        private readonly ScenarioSystem[] _fringe;
        private readonly SettlementIndustry _industry;

        private SettlementPlanner(StarSys[] map, IEnumerable<Fraction> factions)
        {
            _sectors = map.Select(s => s.ConstellationId).ToArray();
            _links = map.Select(s => s.links).ToArray();
            _reserved = factions.Select(o => o.HomeSector).ToHashSet();
            var template = ReadTemplate(CATALOG.FractionsById[TemplateOwner]);
            _core = Roles.Select(role => template.Single(s => s.role == role)).ToArray();
            _fringe = template.Except(_core).ToArray();
            if (!_core[Capital].isHome || _fringe.Length == 0 || _fringe.Any(s => s.isHome ||
                s.stations.Length != 1 || s.stations[0].type != "Default"))
                throw new InvalidDataException("Состав столицы или окраин не соответствует плану заселения");
            _industry = new SettlementIndustry(_core);
        }

        // Отказ возможен только до записи в карту. Ошибки каталогов и сценариев не скрываем.
        public static bool TryPopulate(StarSys[] map, out ISet<int> authored, out string reason)
        {
            authored = null;
            reason = null;
            var all = FractionService.GetAll().Where(o => o.HomeSector > 0).ToArray();
            var planner = new SettlementPlanner(map, all);
            var states = all.Where(o => o.FractionType == EFractionTypes.Regular).OrderBy(o => o.Id).ToArray();
            var options = new Dictionary<Fraction, List<SettlementTerritory>>();
            foreach (var owner in states)
            {
                var choices = planner.Options(owner);
                if (choices.Count == 0)
                {
                    reason = $"Для {owner.Name} поиск не нашёл связной территории со снабжением";
                    return false;
                }
                options.Add(owner, choices);
            }

            // Сначала самые стеснённые государства. В соседнем свободном созвездии допускается один владелец.
            var order = states.OrderBy(o => options[o].Count).ToArray();
            var neighbours = order.Select(o => options[o].Select(t => t.Neighbour).ToArray()).ToArray();
            var assigned = AssignNeighbours(neighbours);
            if (assigned == null)
            {
                reason = "Найденные варианты требуют одних и тех же соседних секторов";
                return false;
            }
            for (int i = 0; i < order.Length; i++)
                planner.Apply(map, order[i], options[order[i]][assigned[i]]);
            authored = states.Select(o => o.HomeSector).ToHashSet();
            return true;
        }

        // Результат — индекс выбранного варианта каждой фракции. Ноль в списке соседей означает «только дома».
        internal static int[] AssignNeighbours(int[][] neighbours)
        {
            var selected = new int[neighbours.Length];
            var taken = new HashSet<int>();
            bool Assign(int index)
            {
                if (index == neighbours.Length) return true;
                for (int option = 0; option < neighbours[index].Length; option++)
                {
                    int sector = neighbours[index][option];
                    if (sector != 0 && !taken.Add(sector)) continue;
                    selected[index] = option;
                    if (Assign(index + 1)) return true;
                    taken.Remove(sector);
                }
                return false;
            }
            return Assign(0) ? selected : null;
        }

        private void Apply(StarSys[] map, Fraction owner, SettlementTerritory picked)
        {
            var systems = new List<ScenarioSystem>(_core);
            var byRole = new Dictionary<string, int>();
            for (int i = 0; i < _core.Length; i++) byRole.Add(_core[i].role, picked.Sites[i]);
            int next = 0;
            foreach (int i in picked.Systems.Except(picked.Sites))
            {
                var layout = _fringe[next % _fringe.Length];
                if (next >= _fringe.Length) layout = layout.AsRole($"{layout.role}_{next}");
                systems.Add(layout);
                byRole.Add(layout.role, i);
                next++;
            }
            Settle(map, owner, systems.ToArray(), byRole);
        }

        // Для общего выбора достаточно лучшего доступного варианта на каждое соседнее созвездие.
        private List<SettlementTerritory> Options(Fraction owner)
        {
            int home = owner.HomeSector;
            var native = Enumerable.Range(0, _sectors.Length).Where(i => _sectors[i] == home).ToArray();
            var neighbours = native.SelectMany(i => _links[i]).Select(i => _sectors[i])
                .Where(s => s > 0 && !_reserved.Contains(s)).Distinct().OrderBy(i => i).ToArray();
            var territories = Candidates(home, native, neighbours)
                .Where(t => t.Depth >= MinimumDepth).GroupBy(t => t.Neighbour);
            var result = new List<SettlementTerritory>();
            foreach (var group in territories)
            {
                // Проверяем сначала защищённые варианты. При неудаче продолжаем поиск до первого успеха.
                var shortlist = group.OrderByDescending(t => Math.Min(t.Depth, PreferredDepth))
                    .ThenByDescending(t => t.CapitalDepth).ThenBy(t => t.Outside).ThenByDescending(t => t.Cycles).ToArray();
                SettlementTerritory Best(bool allowOutside) => Rank(shortlist
                    .Where(t => t.PlaceIndustry(_industry, allowOutside)).Take(LayoutsPerNeighbour)).FirstOrDefault();
                var best = Best(false);
                // Один внешний переход повышает риск, но это не запрет на промышленность за границей.
                if (best == null && group.Key != 0) best = Best(true);
                if (best != null) result.Add(best);
            }
            return Rank(result).ToList();
        }

        private static IOrderedEnumerable<SettlementTerritory> Rank(IEnumerable<SettlementTerritory> options) =>
            options.OrderByDescending(t => Math.Min(t.Depth, PreferredDepth))
                .ThenByDescending(t => Math.Min(t.CapitalDepth, PreferredDepth))
                .ThenBy(t => t.Outside).ThenBy(t => t.Cost).ThenByDescending(t => t.Cycles);

        private IEnumerable<SettlementTerritory> Candidates(int home, int[] native, int[] neighbours)
        {
            var seen = new HashSet<string>();
            foreach (int capital in native)
            {
                var yards = Around(capital, YardDistance).Except(Around(capital, YardDistance - 1)).OrderBy(i => i).ToArray();
                for (int a = 0; a < yards.Length; a++)
                for (int b = a + 1; b < yards.Length; b++)
                {
                    int[] anchors = { capital, yards[a], yards[b] };
                    for (int capitalDepth = PreferredDepth; capitalDepth >= MinimumDepth; capitalDepth--)
                    for (int yardDepth = PreferredDepth; yardDepth >= MinimumDepth; yardDepth--)
                    {
                        // Глубина у пограничной звезды нулевая. Весь радиус защиты должен принадлежать нам.
                        var needed = Around(capital, capitalDepth);
                        needed.UnionWith(Around(yards[a], yardDepth));
                        needed.UnionWith(Around(yards[b], yardDepth));
                        if (native.Length < MinimumSystems) needed.UnionWith(native);
                        if (needed.Count > MaximumSystems) continue;
                        var outside = needed.Where(i => _sectors[i] != home).ToArray();
                        if (native.Length >= MinimumSystems && outside.Length > ExtensionLimit) continue;
                        if (outside.Length > 0 && (!neighbours.Contains(_sectors[outside[0]]) ||
                            outside.Any(i => _sectors[i] != _sectors[outside[0]]))) continue;
                        var choices = outside.Length > 0 ? new[] { _sectors[outside[0]] } :
                            native.Length < MinimumSystems ? neighbours : new[] { 0 };
                        foreach (int neighbour in choices)
                        {
                            var members = Expand(needed, home, neighbour, native.Length);
                            if (members == null) continue;
                            var systems = anchors.Concat(members.Except(anchors).OrderBy(i => i)).ToArray();
                            if (seen.Add(string.Join(",", systems)))
                                yield return new SettlementTerritory(systems, neighbour, _links, _sectors);
                        }
                    }
                }
            }
        }

        private HashSet<int> Around(int center, int radius)
        {
            var reached = new HashSet<int> { center };
            var queue = new Queue<int>();
            queue.Enqueue(center);
            for (int step = 0; step < radius; step++)
                for (int left = queue.Count; left > 0; left--)
                    foreach (int next in _links[queue.Dequeue()])
                        if (reached.Add(next)) queue.Enqueue(next);
            return reached;
        }

        // Дополняем связную территорию по соседству, предпочитая свои системы и дополнительные пути.
        private HashSet<int> Expand(HashSet<int> core, int home, int neighbour, int nativeCount)
        {
            var members = new HashSet<int>(core);
            int target = Math.Max(MinimumSystems, Math.Min(nativeCount, PreferredSystems));
            while (members.Count < target)
            {
                int next = members.SelectMany(i => _links[i]).Distinct()
                    .Where(i => !members.Contains(i) && (_sectors[i] == home || neighbour > 0 && _sectors[i] == neighbour))
                    .OrderByDescending(i => _sectors[i] == home).ThenByDescending(i => _links[i].Count(members.Contains))
                    .ThenBy(i => i).DefaultIfEmpty(-1).First();
                if (next < 0) return null;
                members.Add(next);
            }
            return members;
        }
    }
}
