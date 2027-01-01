using System;
using System.Collections.Generic;
using _Project.Scripts.Const;
using _Project.Scripts.Core;
using _Project.Scripts.Galaxy.Data;
using _Project.Scripts.NPC.Fraction.Create;
using _Project.Scripts.Simulation;
using _Project.Scripts.Stations;
using UnityEngine;

namespace _Project.Scripts.Galaxy.Generation
{
    public static class GalaxyCreator
    {
        // Служебные значения
        private static float _lastRawX;
        private static float _lastRawY;

        public static StarSys[] Create() => Create(CreateMap);

        internal static StarSys[] Create(Func<StarSys[]> createMap)
        {
            string reason = null;
            for (int attempt = 0; attempt < SettlementRules.MapAttempts; attempt++)
            {
                var map = createMap();
                if (SettlementPlanner.TryPopulate(map, out var authored, out reason))
                    return Complete(map, authored);
            }
            throw new InvalidOperationException(
                $"Не удалось заселить галактику за {SettlementRules.MapAttempts} попыток. {reason}");
        }

        // Проверки экономики и снабжения сравнивают результаты на одной ручной сети Фрихолда.
        internal static StarSys[] CreateWithSectorReplacement()
        {
            var (map, authored) = SectorReplacement.Apply(CreateMap());
            return Complete(map, authored);
        }

        // На этой границе все звёзды и переходы уже существуют, владения ещё не назначены.
        internal static StarSys[] CreateMap()
        {
            var galaxy = CreateSpiralGalaxy(GalaxyConstants.StarCount, GalaxyConstants.GalaxyStarLayer); // Создаем заготовку спиральной галактики
            StarNameCatalog.PrepareStarNames(galaxy);
            StarNameCatalog.ResetDynamicValues();

            for (int i = 0; i < galaxy.Length; i++) // Обрабатываем каждую систему по порядку
            {
                ref var sysData = ref galaxy[i];
                if (i == 0)
                {
                    // В центре оставляем исходную систему
                    //
                    // Ядро: гигантская чёрная дыра без планет.
                    var coreStar = StarCreator.Create(EStarType.Black, EStarSize.Supergiant);
                    StarCreator.RecalculateMetallicity(ref coreStar);
                    coreStar.Name = GalaxyConstants.CentralBlackHoleName;
                    coreStar.OldX = sysData.OldX;
                    coreStar.OldY = sysData.OldY;
                    sysData.DisplayName = GalaxyConstants.CentralBlackHoleName;
                    sysData.CustomName = GalaxyConstants.CentralBlackHoleName;
                    sysData = StarSysCreator.Create(sysData, coreStar, Array.Empty<PlanetSys>(), Array.Empty<int>());
                    continue;
                }

                var star = StarCreator.Create(); // Создаем звезду
                StarCreator.RecalculateMetallicity(ref star);
                star.OldX = sysData.OldX;
                star.OldY = sysData.OldY;

                var planetOrbits = PlanetOrbitCreator.Create(star); // Строим орбиты планет вокруг звезды
                var planetsArr = new Planet[planetOrbits.Length];   // Массив планет для текущей системы
                var planetSysArr = new PlanetSys[planetOrbits.Length]; // Массив систем планеты со спутниками
                var starDisplayName = StarNameCatalog.GetStarName(i, star.OldX, star.OldY);
                star.Name = starDisplayName;
                sysData.DisplayName = starDisplayName;

                for (var j = 0; j < planetOrbits.Length; j++) // Создаем планеты и их спутники
                {
                    var planet = PlanetCreator.Create(planetOrbits[j], star); // Создаем планету для выбранной орбиты
                    var moonOrbits = MoonOrbitCreator.Create(planet);     // Строим орбиты спутников планеты
                    var moonsArr = new Moon[moonOrbits.Length];                  // Заготовка под спутники

                    for (var k = 0; k < moonOrbits.Length; k++) // Генерируем спутники планеты
                    {
                        var moon = MoonCreator.Create(star, planetOrbits[j], planet, moonOrbits[k]); // Создаем спутник
                        if (!string.IsNullOrWhiteSpace(starDisplayName))
                        {
                            var moonName = StarNameCatalog.ComposeMoonName(starDisplayName, j, k);
                            moon.Name = moonName;
                        }
                        moonsArr[k] = moon;
                    }

                    if (!string.IsNullOrWhiteSpace(starDisplayName))
                    {
                        var planetName = StarNameCatalog.ComposePlanetName(starDisplayName, j);
                        planet.Name = planetName;
                    }

                    planetsArr[j] = planet;

                    planetSysArr[j] = PlanetSysCreator.Create(star, planetOrbits[j], planet, moonOrbits, moonsArr); // Собираем систему планеты и ее спутников
                }

                sysData = StarSysCreator.Create(sysData, star, planetSysArr, planetOrbits); // Обновляем звездную систему с учетом планет
            }

            // Генерация созвездий и гиперпереходов после создания всех систем.
            ConstellationCreator.Generate(galaxy);
            return galaxy;
        }

        private static StarSys[] Complete(StarSys[] galaxy, ISet<int> authored)
        {
            FractionsSpawner.SpawnAll(galaxy, authored);
            ResourceDepositsCreator.AssignDeposits(galaxy, authored);
            StationSectorSeeder.SpawnFactionStations(galaxy, authored);
            GameBootstrap.GameState.SetConstellationList(ConstellationCreator.BuildConstellationList(galaxy));

            return galaxy;
        }

        private static StarSys[] CreateSpiralGalaxy(int count, float zLayer)
        {
            if (count <= 0) return Array.Empty<StarSys>();
            var arr = new StarSys[count];
            // Ядро
            arr[0] = new StarSys // Центральная звездная система
            {
                State = new LocalSysRuntimeContext(),
                GalaxyPosition = new Vector3(0f, 0f, zLayer),
                OldX = 0f,
                OldY = 0f,
                isHome = false
            };
            // Размещаем остальные системы
            for (int i = 1; i < count; i++)
            {
                var sys = new StarSys();
                sys.State = new LocalSysRuntimeContext();
                sys.isHome = false;

                Vector3 pos = PlaceWithMinDistance(
                    index: i,
                    placed: arr,
                    sampleFunc: () => GenerateStarsNoGaussianDistr(zLayer),
                    baseMinDist: GalaxyConstants.MinStarInterval,
                    centerExtraK: GalaxyConstants.CentralBlackHoleIntervalK,
                    maxAttempts: GalaxyConstants.MaxAttemptsPerStar
                );
                sys.GalaxyPosition = pos;
                sys.OldX = _lastRawX;
                sys.OldY = _lastRawY;

                arr[i] = sys;
            }

            return arr;
        }

        private static Vector3 GenerateStarsNoGaussianDistr(float zLayer)
        {
            // Берем X из [-1;1], избегаем нулевого значения (иначе Atan(y/x))
            float xSeed = UnityEngine.Random.Range(-1f, 1f);
            if (Mathf.Approximately(xSeed, 0f)) xSeed = 0.0001f;

            float y = UnityEngine.Random.Range(-GalaxyConstants.GalaxyRadius, GalaxyConstants.GalaxyRadius);
            float RelativeArmsWidth = 0f;
            if (Mathf.Abs(y) > GalaxyConstants.LengthArms)
            {
                RelativeArmsWidth = y;
            }
            else
            {
                //ToDo При У=0 RelativeArmsWidth=GalaxyConstants.WidthArms, при у=GalaxyConstants.PeripheryRadius RelativeArmsWidth=0
                float t = Mathf.Clamp01(Mathf.Abs(y) / GalaxyConstants.LengthArms);
                RelativeArmsWidth = Mathf.Lerp(GalaxyConstants.WidthArms, 0f, t);
            }
            // Смещаем координату в зависимости от |xSeed|, чтобы избежать NaN и скученности точек
            float xCore = //Рукава собственно
            Mathf.Pow(Mathf.Abs(xSeed), GalaxyConstants.DensityArms) * GalaxyConstants.GalaxyRadius
                        + UnityEngine.Random.Range(-RelativeArmsWidth, RelativeArmsWidth);

            float sign = UnityEngine.Random.value > 0.5f ? 1f : -1f;
            float x = xCore * sign;

            _lastRawX = x;
            _lastRawY = y;

            return TwistCoordinates(new Vector3(x, y, zLayer));
        }

        // Идея: Atan(y/x) плюс плавное растягивание для формирования рукавов
        private static Vector3 TwistCoordinates(Vector3 vec)
        {
            //return vec;// Удалить после отладки
            // Защищаемся от деления на ноль при проекции на ось X
            float xSafe = Mathf.Abs(vec.x) < 1e-4f ? (vec.x >= 0f ? 1e-4f : -1e-4f) : vec.x;

            float angle  = Mathf.Atan(vec.y / xSafe); // Угол полярных координат
            float radius = Mathf.Sqrt(vec.x * vec.x + vec.y * vec.y);

            // Определяем, в какой рукав попадет точка
            radius *= (vec.x - vec.y) < 0f ? -1f : 1f;

            float normalizedRadius = Mathf.Abs(radius) / GalaxyConstants.GalaxyRadius;
            float newAngle = angle + normalizedRadius * normalizedRadius * 4f;

            float x = Mathf.Cos(newAngle) * radius;
            float y = Mathf.Sin(newAngle) * radius;

            return new Vector3(x, y, GalaxyConstants.GalaxyStarLayer);
        }

        private static Vector3 PlaceWithMinDistance(int index, StarSys[] placed, Func<Vector3> sampleFunc, float baseMinDist, float centerExtraK, int maxAttempts)
        {
            Vector3 lastSample = default;

            for (int attempt = 0; attempt < maxAttempts; attempt++)
            {
                var candidate = sampleFunc();
                lastSample = candidate;

                // Пропускаем кандидатов с нечисловыми координатами
                if (!IsFinite(candidate.x) || !IsFinite(candidate.y)) continue;
                // Пропускаем кандидатов за радиусом галактики
                //if (Vector3.Distance(candidate, Vector3.zero) > GalaxyConstants.GalaxyRadius) continue;

                bool ok = true;
                for (int j = 0; j < index; j++)
                {
                    float k = (j == 0) ? centerExtraK : 1f;
                    float minDist = baseMinDist * k;

                    if (Vector3.Distance(candidate, placed[j].GalaxyPosition) < minDist)
                    {
                        ok = false;
                        break;
                    }
                }

                if (ok) return candidate;
            }

            return lastSample;
        }

        private static bool IsFinite(float v) => !(float.IsNaN(v) || float.IsInfinity(v));
    }
}
