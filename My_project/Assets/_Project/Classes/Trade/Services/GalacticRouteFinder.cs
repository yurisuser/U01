using System.Collections.Generic;
using _Project.Scripts.Galaxy.Data;

namespace _Project.Trade
{
    /// <summary>Поиск кратчайшего числа прыжков по links, хранящимся у систем, с кэшем.</summary>
    public static class GalacticRouteFinder
    {
        private static readonly Dictionary<(int, int), int> Cache = new();
        private static readonly Dictionary<(int, int), int[]> PathCache = new();

        /// <summary>Возвращает число прыжков между системами, либо -1 если пути нет.</summary>
        public static int GetHops(int fromSystem, int toSystem, StarSys[] galaxy)
        {
            if (fromSystem == toSystem)
                return 0;
            if (galaxy == null || fromSystem < 0 || toSystem < 0 ||
                fromSystem >= galaxy.Length || toSystem >= galaxy.Length || galaxy.Length == 0)
                return -1;

            EnsureCache(galaxy);

            var key = NormalizeKey(fromSystem, toSystem);
            if (Cache.TryGetValue(key, out var cached))
                return cached;

            int hops = Bfs(fromSystem, toSystem, _adjacency);
            Cache[key] = hops;
            return hops;
        }

        /// <summary>Возвращает путь по системам (включая start/target), либо null если пути нет.</summary>
        public static List<int> GetPath(int fromSystem, int toSystem, StarSys[] galaxy)
        {
            if (galaxy == null || fromSystem < 0 || toSystem < 0 || galaxy.Length == 0)
                return null;
            if (fromSystem >= galaxy.Length || toSystem >= galaxy.Length)
                return null;
            if (fromSystem == toSystem)
                return new List<int> { fromSystem };

            EnsureCache(galaxy);

            var key = (fromSystem, toSystem);
            if (PathCache.TryGetValue(key, out var cached))
                return new List<int>(cached);

            var path = BfsPath(fromSystem, toSystem, _adjacency);
            if (path != null)
                PathCache[key] = path.ToArray();

            return path;
        }

        private static (int, int) NormalizeKey(int a, int b)
        {
            return a <= b ? (a, b) : (b, a);
        }

        private static List<int>[] _adjacency;
        private static StarSys[] _cachedGalaxy;
        private static int _cachedGalaxySignature;

        private static void EnsureCache(StarSys[] galaxy)
        {
            int signature = ComputeLinksSignature(galaxy);
            if (ReferenceEquals(_cachedGalaxy, galaxy) && _cachedGalaxySignature == signature && _adjacency != null)
                return;

            Cache.Clear();
            PathCache.Clear();
            _adjacency = BuildAdjacency(galaxy);
            _cachedGalaxy = galaxy;
            _cachedGalaxySignature = signature;
        }

        private static List<int>[] BuildAdjacency(StarSys[] galaxy)
        {
            var list = new List<int>[galaxy.Length];
            for (int i = 0; i < galaxy.Length; i++)
                list[i] = new List<int>(4);

            for (int i = 0; i < galaxy.Length; i++)
            {
                var links = galaxy[i].links;
                if (links == null)
                    continue;

                for (int j = 0; j < links.Length; j++)
                {
                    int target = links[j];
                    if (target < 0 || target >= galaxy.Length || target == i)
                        continue;
                    if (!list[i].Contains(target))
                        list[i].Add(target);
                }
            }

            return list;
        }

        private static int ComputeLinksSignature(StarSys[] galaxy)
        {
            unchecked
            {
                int hash = 17;
                for (int i = 0; i < galaxy.Length; i++)
                {
                    var links = galaxy[i].links;
                    hash = hash * 31 + (links?.Length ?? 0);
                    if (links == null)
                        continue;

                    for (int j = 0; j < links.Length; j++)
                        hash = hash * 31 + links[j];
                }

                return hash;
            }
        }

        private static int Bfs(int start, int target, List<int>[] adj)
        {
            var visited = new bool[adj.Length];
            var queue = new Queue<(int node, int dist)>();
            queue.Enqueue((start, 0));
            visited[start] = true;

            while (queue.Count > 0)
            {
                var (node, dist) = queue.Dequeue();
                var neighbors = adj[node];
                for (int i = 0; i < neighbors.Count; i++)
                {
                    int next = neighbors[i];
                    if (visited[next])
                        continue;
                    if (next == target)
                        return dist + 1;
                    visited[next] = true;
                    queue.Enqueue((next, dist + 1));
                }
            }

            return -1;
        }

        private static List<int> BfsPath(int start, int target, List<int>[] adj)
        {
            var visited = new bool[adj.Length];
            var parent = new int[adj.Length];
            for (int i = 0; i < parent.Length; i++)
                parent[i] = -1;

            var queue = new Queue<int>();
            queue.Enqueue(start);
            visited[start] = true;

            while (queue.Count > 0)
            {
                int node = queue.Dequeue();
                if (node == target)
                    break;

                var neighbors = adj[node];
                for (int i = 0; i < neighbors.Count; i++)
                {
                    int next = neighbors[i];
                    if (visited[next])
                        continue;

                    visited[next] = true;
                    parent[next] = node;
                    queue.Enqueue(next);
                }
            }

            if (!visited[target])
                return null;

            var path = new List<int>(8);
            for (int node = target; node >= 0; node = parent[node])
                path.Add(node);

            path.Reverse();
            return path;
        }
    }
}
