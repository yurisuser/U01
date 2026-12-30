using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using _Project.Scripts.Const;
using _Project.Scripts.Core;
using _Project.Scripts.Galaxy.Data;
using UnityEngine;

namespace _Project.Scripts.NPC.Fraction.Create
{
    // Работаем на готовой карте до заселения. У переходов индексы массива, у звёзд постоянные UID.
    public static class SectorReplacement
    {
        public static (StarSys[] galaxy, ISet<int> authoredSectors) Apply(StarSys[] original)
        {
            var plans = SectorLayout.ReadAll().ToDictionary(layout => layout.constellationId);
            var authored = new HashSet<int>(plans.Keys);
            if (plans.Count == 0) return (original, authored);

            // Оставляем окружающие системы в прежнем порядке. Из заменяемых берём только их UID.
            var kept = new List<StarSys>();
            var remap = new int[original.Length];
            var ids = plans.Keys.ToDictionary(id => id, _ => new Queue<UID>());
            for (int i = 0; i < original.Length; i++)
            {
                if (ids.TryGetValue(original[i].ConstellationId, out var queue))
                {
                    queue.Enqueue(original[i].Uid);
                    remap[i] = -1;
                    continue;
                }
                remap[i] = kept.Count;
                kept.Add(original[i]);
            }

            var links = kept.Select(_ => new List<int>()).ToList();
            var ports = new Dictionary<int, List<int>>();
            foreach (var plan in plans.Values)
            {
                int sector = plan.constellationId;
                ports[sector] = new List<int>();
                var systems = ScenarioSectorBuilder.Build(plan, ids[sector]);
                int offset = kept.Count;
                for (int local = 0; local < systems.Length; local++)
                {
                    var system = systems[local];
                    if (kept.Any(s => Vector3.Distance(s.GalaxyPosition, system.GalaxyPosition) < GalaxyConstants.MinStarInterval))
                        throw new InvalidDataException($"Созвездие {sector}: звёзды слишком близко к {system.Name}");
                    if (plan.network[local].fringe) ports[sector].Add(kept.Count);
                    kept.Add(system);
                    links.Add(system.links.Select(j => j + offset).ToList());
                }
            }

            // Сохраняем каждое внешнее ребро один раз, даже между двумя ручными секторами.
            for (int a = 0; a < original.Length; a++)
            foreach (int b in original[a].links ?? Array.Empty<int>())
            {
                if (b <= a) continue;
                if (remap[a] >= 0 && remap[b] >= 0)
                    Connect(remap[a], remap[b]);
                else if (original[a].ConstellationId != original[b].ConstellationId)
                    Bridge(Endpoints(a), Endpoints(b), original[a].ConstellationId, original[b].ConstellationId);
            }

            // Если исходный сектор был пуст или изолирован, даём ему ближайший свободный вход.
            foreach (var pair in ports)
            {
                if (pair.Value.Any(i => links[i].Any(j => kept[j].ConstellationId != pair.Key))) continue;
                var neighbours = Enumerable.Range(0, kept.Count).Where(i =>
                    kept[i].ConstellationId > 0 && kept[i].ConstellationId != pair.Key &&
                    !plans.ContainsKey(kept[i].ConstellationId) && links[i].Count < GalaxyConstants.MaxConstellationLinks);
                Bridge(pair.Value, neighbours, pair.Key, null);
            }

            var result = kept.ToArray();
            for (int i = 0; i < result.Length; i++) result[i].links = links[i].ToArray();
            return (result, authored);

            void Connect(int i, int j)
            {
                links[i].Add(j);
                links[j].Add(i);
            }

            // У обычной системы оставляем прежний конец перехода. В ручной выбираем ближайший свободный вход.
            IEnumerable<int> Endpoints(int old) => remap[old] >= 0
                ? new[] { remap[old] }
                : ports[original[old].ConstellationId].Where(i => links[i].Count < GalaxyConstants.MaxConstellationLinks);

            void Bridge(IEnumerable<int> from, IEnumerable<int> to, int first, int? second)
            {
                var candidates = from.SelectMany(i => to.Where(j => !links[i].Contains(j))
                    .Select(j => (i, j, distance: (kept[i].GalaxyPosition - kept[j].GalaxyPosition).sqrMagnitude)));
                foreach (var edge in candidates.OrderBy(edge => edge.distance))
                {
                    Connect(edge.i, edge.j);
                    return;
                }
                throw new InvalidDataException($"Нет свободных входов для соединения созвездий {first} и {second}");
            }
        }
    }
}
