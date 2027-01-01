using System.Collections.Generic;
using System.IO;
using System.Linq;
using _Project.Scripts.Galaxy.Data;
using _Project.Scripts.Stations;
using static _Project.Scripts.Const.SettlementRules;
using Random = UnityEngine.Random;

namespace _Project.Scripts.NPC.Fraction.Create
{
    // Заселяем готовую территорию одного государства. Общий шаблон систем остаётся неизменным.
    internal static class SettlementPopulation
    {
        internal static void Place(StarSys[] galaxy, IEnumerable<int> territory, int capital)
        {
            var home = (planet: -1, moon: (int?)null);
            var candidates = new List<(int system, int planet, int? moon)>();
            foreach (int index in territory)
            {
                var system = galaxy[index];
                var available = new List<(int planet, int? moon)>();
                for (int p = 0; p < system.PlanetSysArr.Length; p++)
                {
                    var body = system.PlanetSysArr[p];
                    var planet = body.Planet;
                    Consider(p, null, planet.isHome, planet.Population,
                        planet.Type is EPlanetType.Stone or EPlanetType.Ocean or EPlanetType.Desert);
                    for (int m = 0; m < body.Moons.Length; m++)
                    {
                        var moon = body.Moons[m];
                        Consider(p, m, moon.isHome, moon.Population,
                            moon.Type is EMoonType.Stone or EMoonType.Ocean or EMoonType.Desert);
                    }
                }

                // Системы с большим числом лун не получают дополнительных шансов.
                if (available.Count == 0) continue;
                var site = available[Random.Range(0, available.Count)];
                candidates.Add((index, site.planet, site.moon));

                void Consider(int planet, int? moon, bool isHome, long population, bool suitable)
                {
                    if (population != 0)
                        throw new InvalidDataException($"{system.Name}: повторное назначение населения");
                    if (!isHome && (index == capital || !suitable)) return;
                    // Станция на спутнике не занимает орбиту самой планеты.
                    bool taken = system.Stations.Any(s => s.PlanetIndex == planet && s.MoonIndex == moon);
                    if (isHome)
                    {
                        if (index != capital || home.planet >= 0 || taken)
                            throw new InvalidDataException($"{system.Name}: неверный родной мир или занята его орбита");
                        home = (planet, moon);
                    }
                    else if (!taken) available.Add((planet, moon));
                }
            }

            // Ошибку состава сценария выявляем до записи, независимо от выпавшего числа колоний.
            if (home.planet < 0 || candidates.Count < MaximumWorlds - 1)
                throw new InvalidDataException($"{galaxy[capital].Name}: нет родного мира или недостаточно мест для колоний");
            int count = Random.Range(MinimumWorlds, MaximumWorlds + 1) - 1;
            long total = Random.Range(MinimumPopulationMillions, MaximumPopulationMillions + 1) * Million;
            long capitalPopulation = total * CapitalPercent / 100;
            var colonies = Divide(total - capitalPopulation, count);
            Settle(ref galaxy[capital], home.planet, home.moon, capitalPopulation);
            for (int i = 0; i < count; i++)
            {
                int next = Random.Range(i, candidates.Count);
                (candidates[i], candidates[next]) = (candidates[next], candidates[i]);
                var site = candidates[i];
                Settle(ref galaxy[site.system], site.planet, site.moon, colonies[i]);
            }
        }

        // Разные веса без повторов дают близкие доли. Остаток округления остаётся последней колонии.
        internal static long[] Divide(long population, int count)
        {
            long remainder = population - count * MinimumColonyPopulation;
            int variants = MaximumColonyWeight - MinimumColonyWeight + 1;
            if (count < 1 || count > variants || remainder < 0)
                throw new InvalidDataException("Недостаточно жителей или вариантов распределения между колониями");
            var weights = Enumerable.Range(MinimumColonyWeight, variants)
                .OrderBy(_ => Random.value).Take(count).ToArray();
            int sum = weights.Sum();
            var result = new long[count];
            for (int i = 0; i < count; i++)
            {
                long share = remainder * weights[i] / sum;
                result[i] = MinimumColonyPopulation + share;
                remainder -= share;
                sum -= weights[i];
            }
            return result;
        }

        // Вторую копию численности на станции или у фракции не храним.
        private static void Settle(ref StarSys system, int planet, int? moon, long population)
        {
            // Сначала проверяем орбиту. Если станция не создана, население тела не меняем.
            if (population > TradeStationThreshold)
                StationSectorSeeder.PlaceTradeStation(ref system, planet, moon);
            ref var body = ref system.PlanetSysArr[planet];
            if (moon.HasValue) body.Moons[moon.Value].Population = population;
            else body.Planet.Population = population;
        }
    }
}
