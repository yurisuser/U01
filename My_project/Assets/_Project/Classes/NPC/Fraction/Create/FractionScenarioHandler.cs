using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using _Project.DataAccess;
using _Project.Scripts.Const;
using _Project.Scripts.Galaxy.Data;
using _Project.Scripts.Galaxy.Generation;
using UnityEngine;

namespace _Project.Scripts.NPC.Fraction.Create
{
    /// <summary>
    /// Применяет сценарий заселения (home.scenario.json/json5) к системам фракции.
    /// </summary>
    public static class FractionScenarioHandler
    {
        private const float SecurityLevelHome = 1f;

        /// <summary>Точка входа для сценария конкретной фракции.</summary>
        public static void Apply(StarSys[] galaxy, Fraction fraction, CatalogFraction catalog, IReadOnlyDictionary<string, int> fixedSystems = null)
        {
            if (galaxy == null || galaxy.Length == 0) return;
            var systemsInConstellation = CollectConstellationSystems(galaxy, fraction.HomeSector);
            fixedSystems ??= new Dictionary<string, int>();
            var scenarioPath = string.IsNullOrWhiteSpace(catalog.DirectoryPath) ? null : ResolveScenarioPath(catalog.DirectoryPath);
            if (scenarioPath == null && fixedSystems.Count > 0)
                throw new InvalidDataException($"Для ручной сети {catalog.Name} нет сценария систем");
            var scenario = scenarioPath == null ? null : ReadScenario(scenarioPath);

            // Сценарий берёт имена с конца. Начало доступно остальным звёздам в прежнем порядке.
            int reserved = scenario?.systems?.Count(s => s.star?.catalogName == true) ?? 0;
            int available = catalog.StarNames.Count - reserved;
            for (int i = 0; i < systemsInConstellation.Count && i < available; i++)
            {
                ref var system = ref galaxy[systemsInConstellation[i]];
                system.Star.Name = system.DisplayName = catalog.StarNames[i];
                RenameOrbits(ref system);
            }

            if (scenario == null) return;
            ApplyScenario(galaxy, fraction, catalog, scenario, scenarioPath, fixedSystems,
                systemsInConstellation, false);
        }

        // На обычных орбитах обозначения производны от имени звезды. Сценарные имена задаются отдельно.
        private static void RenameOrbits(ref StarSys system)
        {
            if (system.PlanetSysArr == null) return;
            for (int p = 0; p < system.PlanetSysArr.Length; p++)
            {
                ref var body = ref system.PlanetSysArr[p];
                body.Planet.Name = StarNameCatalog.ComposePlanetName(system.Star.Name, p);
                if (body.Moons == null) continue;
                for (int m = 0; m < body.Moons.Length; m++)
                    body.Moons[m].Name = StarNameCatalog.ComposeMoonName(system.Star.Name, p, m);
            }
        }

        // Источник планет и станций общий. Имена, владелец и индексы принадлежат конкретному государству.
        internal static ScenarioSystem[] ReadTemplate(CatalogFraction source)
        {
            var path = ResolveScenarioPath(source.DirectoryPath) ??
                throw new InvalidDataException($"Нет сценария {source.Name}");
            var dto = ReadScenario(path);
            if (dto.systems == null || dto.systems.Count(s => s.isHome) != 1)
                throw new InvalidDataException($"Неверная столица в {path}");
            return dto.systems;
        }

        internal static void Settle(StarSys[] galaxy, Fraction owner, ScenarioSystem[] systems,
            IReadOnlyDictionary<string, int> roles)
        {
            if (roles.Values.Distinct().Count() != systems.Length ||
                roles.Values.Any(i => (uint)i >= galaxy.Length || galaxy[i].OwnerFrac != null))
                throw new InvalidDataException($"Повторное назначение системы для {owner.Name}");
            var catalog = CATALOG.FractionsById[owner.Id];
            ApplyScenario(galaxy, owner, catalog, new ScenarioDto { systems = systems }, owner.Name,
                roles, null, true);
        }

        private static void ApplyScenario(StarSys[] galaxy, Fraction fraction, CatalogFraction catalog,
            ScenarioDto scenario, string scenarioPath, IReadOnlyDictionary<string, int> fixedSystems,
            List<int> systemsInConstellation, bool establishControl)
        {
            if (scenario.systems == null || scenario.systems.Length == 0)
                throw new InvalidDataException($"Нет систем в {scenarioPath}");
            if (scenario.systems.Count(s => s.isHome) != 1)
                throw new InvalidDataException($"{scenarioPath}: нужна ровно одна родная система");
            if (fixedSystems.Count > 0)
            {
                // Проверяем взаимное соответствие двух файлов до создания объектов.
                var expected = new HashSet<string>(fixedSystems.Keys);
                foreach (var system in scenario.systems)
                {
                    if (!expected.Remove(system.role))
                        throw new InvalidDataException($"{scenarioPath}: неизвестная или повторная роль '{system.role}'");
                    var star = system.star;
                    if (!Enum.TryParse<EStarType>(star?.type, true, out _) ||
                        !Enum.TryParse<EStarSize>(star?.size, true, out _))
                        throw new InvalidDataException($"{scenarioPath}: не задан класс звезды для {system.role}");
                    foreach (var planet in system.planets ?? Array.Empty<ScenarioPlanet>())
                    {
                        if (planet.radius <= 0 || !Enum.TryParse<EPlanetType>(planet.type, true, out _))
                            throw new InvalidDataException($"{system.role}: неверный тип или радиус планеты на орбите {planet.orbit}");
                        var moonOrbits = new HashSet<int>();
                        foreach (var moon in planet.moons ?? Array.Empty<ScenarioMoon>())
                            if (moon.orbit <= 0 || !moonOrbits.Add(moon.orbit) ||
                                !Enum.TryParse<EMoonType>(moon.type, true, out _) || !Enum.TryParse<EMoonSize>(moon.size, true, out _))
                                throw new InvalidDataException($"{system.role}, планета {planet.orbit}: ошибка в описании луны {moon.orbit}");
                    }
                }
                if (expected.Count > 0)
                    throw new InvalidDataException($"{scenarioPath}: без описания остались {string.Join(", ", expected)}");
            }

            var distancesToExternal = fixedSystems.Count == 0 ? ComputeDistanceToExternalHyper(galaxy, systemsInConstellation) : null;
            var occupied = new HashSet<int>();
            var starNameIndexFromEnd = catalog.StarNames.Count - 1;
            var planetNameIndex = 0;
            var moonNameIndex = 0;
            int capitalIndex = -1;

            // Прогоняем сценарные системы по очереди
            foreach (var sysDto in scenario.systems)
            {
                var configuredSecurityLevel = ResolveSecurityLevel(sysDto, catalog.Name, scenarioPath);
                if (!fixedSystems.TryGetValue(sysDto.role ?? string.Empty, out int targetIndex))
                    targetIndex = PickSystem(galaxy, systemsInConstellation, sysDto.pick, occupied, distancesToExternal, capitalIndex);
                if (targetIndex == -1)
                    throw new InvalidDataException($"{scenarioPath}: нет свободной системы под {sysDto.role}, pick={sysDto.pick}");

                ref var sys = ref galaxy[targetIndex];
                ApplySystem(ref sys, sysDto, fraction, catalog,
                    ref starNameIndexFromEnd, ref planetNameIndex, ref moonNameIndex,
                    configuredSecurityLevel, establishControl);
                occupied.Add(targetIndex);
                if (sysDto.isHome) capitalIndex = targetIndex;
            }

            // Здесь готовы все тела и шахты, в том числе за границей родного созвездия.
            if (fixedSystems.Count > 0 && fraction.FractionType == EFractionTypes.Regular)
                SettlementPopulation.Place(galaxy, scenario.systems.Select(s => fixedSystems[s.role]), capitalIndex);
        }

        private static string ResolveScenarioPath(string dir)
        {
            var json5 = Path.Combine(dir, "home.scenario.json5");
            if (File.Exists(json5)) return json5;
            var json = Path.Combine(dir, "home.scenario.json");
            return File.Exists(json) ? json : null;
        }

        private static ScenarioDto ReadScenario(string path)
        {
            var raw = File.ReadAllText(path);
            // Убираем комментарии вида // ...
            raw = Regex.Replace(raw, @"//.*", string.Empty);
            var dto = JsonUtility.FromJson<ScenarioDto>(raw);
            if (dto == null) throw new InvalidOperationException("Parse returned null");
            // Разрешаем общую звезду один раз для подсчёта имён, проверки ролей и заселения.
            foreach (var system in dto.systems ?? Array.Empty<ScenarioSystem>())
                if (string.IsNullOrEmpty(system.star?.type)) system.star = dto.star;
            return dto;
        }

        private static List<int> CollectConstellationSystems(StarSys[] galaxy, int constellationId)
        {
            var list = new List<int>();
            for (int i = 0; i < galaxy.Length; i++)
            {
                if (galaxy[i].ConstellationId == constellationId)
                    list.Add(i);
            }
            return list;
        }

        private static Dictionary<int, int> ComputeDistanceToExternalHyper(StarSys[] galaxy, List<int> indices)
        {
            var result = new Dictionary<int, int>();
            var visited = new HashSet<int>();
            var queue = new Queue<(int idx, int dist)>();

            // стартуем с внешних
            foreach (var i in indices)
            {
                if (HasExternalLink(galaxy, i))
                {
                    queue.Enqueue((i, 0));
                    visited.Add(i);
                }
            }

            while (queue.Count > 0)
            {
                var (idx, dist) = queue.Dequeue();
                result[idx] = dist;
                var links = galaxy[idx].links;
                if (links == null) continue;
                foreach (var l in links)
                {
                    if (l < 0 || l >= galaxy.Length) continue;
                    if (galaxy[l].ConstellationId != galaxy[idx].ConstellationId) continue;
                    if (visited.Add(l))
                        queue.Enqueue((l, dist + 1));
                }
            }

            // для тех, кто не достижим от внешних, ставим большое число
            foreach (var i in indices)
                if (!result.ContainsKey(i)) result[i] = int.MaxValue / 2;

            return result;
        }

        private static bool HasExternalLink(StarSys[] galaxy, int idx)
        {
            var sys = galaxy[idx];
            if (sys.links == null) return false;
            for (int i = 0; i < sys.links.Length; i++)
            {
                var target = sys.links[i];
                if (target < 0 || target >= galaxy.Length) continue;
                if (galaxy[target].ConstellationId != sys.ConstellationId)
                    return true;
            }
            return false;
        }

        private static int PickSystem(StarSys[] galaxy, List<int> indices, string pick, HashSet<int> occupied, Dictionary<int, int> distToExternal, int capitalIndex)
        {
            IEnumerable<int> candidates = indices.Where(i => !occupied.Contains(i));

            switch (pick)
            {
                case "closest_to_capital":
                {
                    var capitalIdx = capitalIndex != -1 ? capitalIndex : indices.FirstOrDefault();
                    var dist = ComputeDistancesFrom(galaxy, indices, capitalIdx);
                    candidates = candidates.OrderBy(i => dist[i]).ThenBy(i => i);
                    break;
                }
                case "far_to_capital":
                {
                    var capitalIdx = capitalIndex != -1 ? capitalIndex : indices.FirstOrDefault();
                    var dist = ComputeDistancesFrom(galaxy, indices, capitalIdx);
                    candidates = candidates.OrderByDescending(i => dist[i]).ThenBy(i => i);
                    break;
                }
                case "closest_to_hyper_distance":
                {
                    candidates = candidates.OrderBy(i => distToExternal.ContainsKey(i) ? distToExternal[i] : int.MaxValue).ThenBy(i => i);
                    break;
                }
                case "far_to_hyper_distance":
                {
                    candidates = candidates.OrderByDescending(i => distToExternal.ContainsKey(i) ? distToExternal[i] : -1).ThenBy(i => i);
                    break;
                }
                case "have_external_hyper":
                {
                    candidates = candidates.Where(i => HasExternalLink(galaxy, i));
                    break;
                }
                default:
                    return -1;
            }

            foreach (var c in candidates)
                return c;

            return -1;
        }

        private static Dictionary<int, int> ComputeDistancesFrom(StarSys[] galaxy, List<int> indices, int startIdx)
        {
            var result = new Dictionary<int, int>();
            var visited = new HashSet<int>();
            var queue = new Queue<(int idx, int dist)>();
            queue.Enqueue((startIdx, 0));
            visited.Add(startIdx);

            while (queue.Count > 0)
            {
                var (idx, dist) = queue.Dequeue();
                result[idx] = dist;
                var links = galaxy[idx].links;
                if (links == null) continue;
                foreach (var l in links)
                {
                    if (l < 0 || l >= galaxy.Length) continue;
                    if (galaxy[l].ConstellationId != galaxy[idx].ConstellationId) continue;
                    if (visited.Add(l))
                        queue.Enqueue((l, dist + 1));
                }
            }
            foreach (var i in indices)
                if (!result.ContainsKey(i)) result[i] = int.MaxValue / 2;
            return result;
        }

        private static void ApplySystem(ref StarSys sys, ScenarioSystem sysDto, Fraction fraction, CatalogFraction catalog,
            ref int starNameIndexFromEnd, ref int planetNameIndex, ref int moonNameIndex,
            float configuredSecurityLevel, bool establishControl)
        {
            var starDto = sysDto.star;
            if (starDto != null)
            {
                // Пересоздаём физические параметры звезды вместе с классом, сохраняя её место на карте.
                var type = Enum.TryParse<EStarType>(starDto.type, true, out var st) ? st : sys.Star.type;
                var size = Enum.TryParse<EStarSize>(starDto.size, true, out var sz) ? sz : sys.Star.size;
                var star = StarCreator.Create(type, size, sys.Uid);
                star.OldX = sys.OldX;
                star.OldY = sys.OldY;
                star.Name = sys.Star.Name;
                if (starDto.catalogName && starNameIndexFromEnd >= 0)
                {
                    star.Name = catalog.StarNames[starNameIndexFromEnd];
                    starNameIndexFromEnd--;
                }
                // У ручной заготовки может не быть исходного обозначения по координатам.
                if (string.IsNullOrWhiteSpace(star.Name))
                    throw new InvalidDataException($"{catalog.Name}: нет имени звезды для роли {sysDto.role}");
                sys.Star = star;
                sys.DisplayName = star.Name;
                sys.CustomName = star.Name;
            }

            // планеты/луны
            if (sysDto.planets == null || sysDto.planets.Length == 0)
            {
                if (establishControl)
                {
                    sys.PlanetSysArr = Array.Empty<PlanetSys>();
                    sys.PlanetOrbits = Array.Empty<int>();
                }
                else RenameOrbits(ref sys);
            }
            else
            {
                var planetSysArr = new PlanetSys[sysDto.planets.Length];
                var planetOrbits = new int[sysDto.planets.Length];
                var occupied = new HashSet<int>();
                for (int i = 0; i < sysDto.planets.Length; i++)
                {
                    var pDto = sysDto.planets[i];
                    if (!occupied.Add(pDto.orbit))
                        throw new InvalidDataException($"{sys.Name}: две планеты на орбите {pDto.orbit}");
                    // Сценарий заменяет сгенерированные орбиты, но не может выйти за пределы системы.
                    if (pDto.orbit < 1 || pDto.orbit > StarSysemConstants.OrbitSlots)
                        throw new InvalidOperationException(
                            $"Сценарий фракции {catalog.Name}, система {sys.Name}, планета {i + 1}: орбита {pDto.orbit} вне диапазона 1–{StarSysemConstants.OrbitSlots}.");
                    var planet = new Planet
                    {
                        Uid = Core.UIDService.Create(Core.EEntityType.Planet),
                        Type = Enum.TryParse<EPlanetType>(pDto.type, true, out var pt) ? pt : EPlanetType.Stone,
                        isHome = pDto.isHome
                    };
                    planet.OrbitalDistance = 0;
                    planet.OrbitalPeriod = 0;
                    planet.Radius = pDto.radius;
                    planet.Name = (catalog.PlanetNames != null && planetNameIndex < catalog.PlanetNames.Count && pDto.catalogName)
                        ? catalog.PlanetNames[planetNameIndex++]
                        : planet.Name;

                    var moons = CreateMoons(pDto, catalog, ref moonNameIndex);

                    planetSysArr[i] = new PlanetSys
                    {
                        MotherStarUid = sys.Star.Uid,
                        OrbitIndex = pDto.orbit,
                        OrbitPosition = pDto.angleDegrees * Mathf.Deg2Rad,
                        Planet = planet,
                        Moons = moons
                    };
                    planetOrbits[i] = pDto.orbit;
                }
                sys.PlanetSysArr = planetSysArr;
                sys.PlanetOrbits = planetOrbits;
            }

            if (sysDto.isHome) sys.isHome = true;
            sys.OwnerFrac = fraction;
            sys.Stations = ScenarioStation.CreateAll(sysDto.stations, fraction, sys, establishControl);
            PlaceDeposits(ref sys, sysDto.planets);
            sys.SecurityLevel = configuredSecurityLevel;
        }

        // Координаты шахт можно вычислить только после сборки всех планет и их лун.
        private static void PlaceDeposits(ref StarSys sys, ScenarioPlanet[] planets)
        {
            if (planets == null) return;
            for (int p = 0; p < planets.Length; p++)
            {
                ScenarioDeposit.Place(ref sys, p, -1, planets[p].deposits);
                var moons = planets[p].moons;
                if (moons == null) continue;
                for (int m = 0; m < moons.Length; m++)
                    ScenarioDeposit.Place(ref sys, p, m, moons[m].deposits);
            }
        }

        private static float ResolveSecurityLevel(ScenarioSystem sysDto, string fractionName, string scenarioPath)
        {
            // Берем уровень только из конфига. Если поле не задано, JsonUtility даст 0.
            float securityLevel = sysDto.securityLevel;

            if (securityLevel < 0f || securityLevel > 1f)
            {
                throw new InvalidOperationException(
                    $"securityLevel вне диапазона [0..1] у фракции {fractionName} ({scenarioPath}): {securityLevel}.");
            }

            if (securityLevel <= 0f)
            {
                throw new InvalidOperationException(
                    $"Для всех систем в сценарии securityLevel должен быть > 0 у фракции {fractionName} ({scenarioPath}).");
            }

            if (sysDto.isHome && !Mathf.Approximately(securityLevel, SecurityLevelHome))
            {
                throw new InvalidOperationException(
                    $"Для isHome системы securityLevel обязан быть {SecurityLevelHome} у фракции {fractionName} ({scenarioPath}).");
            }

            return securityLevel;
        }

        private static Moon[] CreateMoons(ScenarioPlanet pDto, CatalogFraction catalog, ref int moonNameIndex)
        {
            if (pDto.moons == null || pDto.moons.Length == 0) return Array.Empty<Moon>();
            var arr = new Moon[pDto.moons.Length];
            for (int i = 0; i < pDto.moons.Length; i++)
            {
                var mDto = pDto.moons[i];
                var moon = new Moon
                {
                    Uid = Core.UIDService.Create(Core.EEntityType.Moon),
                    Type = Enum.TryParse<EMoonType>(mDto.type, true, out var mt) ? mt : EMoonType.Stone,
                    Size = Enum.TryParse<EMoonSize>(mDto.size, true, out var ms) ? ms : EMoonSize.Small,
                    OrbitIndex = mDto.orbit,
                    isHome = mDto.isHome
                };
                moon.Name = (catalog.MoonNames != null && moonNameIndex < catalog.MoonNames.Count && mDto.catalogName)
                    ? catalog.MoonNames[moonNameIndex++]
                    : moon.Name;
                arr[i] = moon;
            }
            return arr;
        }

        [Serializable]
        private class ScenarioDto
        {
            public ScenarioStar star;
            public ScenarioSystem[] systems;
        }

        [Serializable]
        internal class ScenarioStar
        {
            public string type;
            public string size;
            public bool catalogName;
        }

        [Serializable]
        internal class ScenarioSystem
        {
            public string role;
            public ScenarioStar star;
            public string pick;
            public bool isHome;
            public float securityLevel;
            public ScenarioPlanet[] planets;
            public ScenarioStation[] stations;

            // Повторяем только описание окраины. Все игровые объекты создаются заново в ApplySystem.
            public ScenarioSystem AsRole(string name)
            {
                var copy = (ScenarioSystem)MemberwiseClone();
                copy.role = name;
                return copy;
            }
        }

        [Serializable]
        internal class ScenarioPlanet
        {
            public string type;
            public string size;
            public int orbit;
            public float radius;
            public float angleDegrees;
            public bool catalogName;
            public bool isHome;
            public ScenarioMoon[] moons;
            public ScenarioDeposit[] deposits;
        }

        [Serializable]
        internal class ScenarioMoon
        {
            public ScenarioDeposit[] deposits;
            public string type;
            public string size;
            public int orbit;
            public bool catalogName;
            public bool isHome;
        }

    }
}
