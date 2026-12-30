using System;
using System.Collections.Generic;
using _Project.DataAccess;
using _Project.Scripts.Galaxy.Data;

namespace _Project.Scripts.Galaxy.Generation
{
    /// <summary>Создаёт месторождения ресурсов для планет и лун после заселения галактики.</summary>
    public static class ResourceDepositsCreator
    {
        private static readonly Random Rng = new Random();
        private static IReadOnlyList<CatalogItem> _sourceCatalog;
        private static readonly Dictionary<string, int> IdByKey = new(StringComparer.Ordinal);
        private static readonly float PlanetSourceK = 1.0f;
        private static readonly float MoonSourceK = 0.75f;
        private static float starMetallicity = 0f;
        private static float GetFullness(StarSys starSys, int objAmmount)
        {
            float typeK = starSys.Star.type switch
            {
                EStarType.Black => 0.7f,
                EStarType.Neutron => 0.8f,
                EStarType.Blue => 0.6f,
                EStarType.White => 0.7f,
                EStarType.Orange => 0.4f,
                EStarType.Yellow => 0.5f,
                EStarType.Red => 0.3f,
                _ => 0.5f
            };

            float sizeK = starSys.Star.size switch
            {
                EStarSize.Dwarf => 1.0f,
                EStarSize.Normal => 0.7f,
                EStarSize.Giant => 0.4f,
                EStarSize.Supergiant => 0.2f,
                _ => 0.5f
            };
            float density = objAmmount <= 0 ? 0f : MathF.Min(1f, objAmmount / 12f);
            float objectsK = 0.4f + 0.6f * density; // 0.4 .. 1.0
            return typeK * sizeK * objectsK;
        }
        public static void AssignDeposits(StarSys[] galaxy)
        {
 
            for (int i = 0; i < galaxy.Length; i++)
            {
                var starSys = galaxy[i];
                starMetallicity = starSys.Star.metallicity;
                MakeStarSys(ref starSys);
                galaxy[i] = starSys;
            }           
        }

        public static void MakeStarSys(ref StarSys starSys) // обработка звездной системы
        {
            int objectAmount = GetObjectsAmount(starSys);
            float sysFullness = GetFullness(starSys, objectAmount);
            if (starSys.PlanetSysArr == null || starSys.PlanetSysArr.Length == 0)
                return;

            for (int i = 0; i < starSys.PlanetSysArr.Length; i++)
            {
                var planetSys = starSys.PlanetSysArr[i];
                MakePlanetSys(ref planetSys, sysFullness); // обработка планетарной системы
                starSys.PlanetSysArr[i] = planetSys;
            }
        }

        public static void MakePlanetSys(ref PlanetSys planetSys, float fullness)
        {
            var planet = planetSys.Planet;
            planet.ResourceDeposits = GetPlanetDeposit(planet, fullness); // обработка планеты
            planetSys.Planet = planet;

            if (planetSys.Moons == null || planetSys.Moons.Length == 0)
                return;

            for (int i = 0; i < planetSys.Moons.Length; i++)
            {
                var moon = planetSys.Moons[i];
                moon.ResourceDeposits = GetMoonDeposit(moon, planet, fullness); // обработка луны
                planetSys.Moons[i] = moon;
            }
        }

        private static ResourceDeposit[] GetPlanetDeposit(Planet planet, float fullness)
        {
            EnsureCatalog();
            var candidates = new List<int>();
            void Add(string key)
            {
                if (IdByKey.TryGetValue(key, out var id))
                    candidates.Add(id);
            }

            switch (planet.Type)
            {
                case EPlanetType.GasGiant:
                    Add("noble_gases");
                    Add("atmospheric_gases");
                    Add("reactive_gases");
                    break;
                case EPlanetType.IceGiant:
                    Add("ice");
                    Add("noble_gases");
                    Add("atmospheric_gases");
                    Add("hydrocarbon_ice");
                    Add("inorganic_carbon");
                    Add("minerals");
                    break;
                case EPlanetType.Frozen:
                    Add("hydrocarbon_ice");
                    Add("ice");
                    Add("noble_gases");
                    Add("atmospheric_gases");
                    Add("inorganic_carbon");
                    Add("minerals");
                    Add("salts");
                    break;
                case EPlanetType.Ocean:
                    Add("fibers");
                    Add("microorganisms");
                    Add("salts");
                    Add("minerals");
                    Add("inorganic_carbon");
                    Add("ice");
                    break;
                case EPlanetType.Desert:
                case EPlanetType.Stone:
                    Add("alloys_ore");
                    Add("structural_metals");
                    Add("reactive_metals");
                    Add("minerals");
                    Add("salts");
                    Add("heavy_metals");
                    Add("precious_metals");
                    break;
                case EPlanetType.Lava:
                    Add("alloys_ore");
                    Add("high_tech_metals");
                    Add("reactive_metals");
                    Add("heavy_metals");
                    Add("precious_metals");
                    Add("radioactive_elements");
                    break;
                case EPlanetType.Toxic:
                    Add("reactive_gases");
                    Add("reactive_metals");
                    Add("radioactive_elements");
                    Add("heavy_metals");
                    break;
                case EPlanetType.Blasted:
                    Add("radioactive_elements");
                    Add("heavy_metals");
                    Add("precious_metals");
                    break;
                default:
                    Add("structural_metals");
                    Add("reactive_metals");
                    Add("minerals");
                    Add("salts");
                    break;
            }
            return GenerateDeposits(candidates, fullness, PlanetSourceK);
        }

        private static ResourceDeposit[] GetMoonDeposit(Moon moon, Planet planet, float fullness)
        {
            EnsureCatalog();
            var candidates = new List<int>();
            void Add(string key)
            {
                if (IdByKey.TryGetValue(key, out var id))
                    candidates.Add(id);
            }

            switch (moon.Type)
            {
                case EMoonType.Ice:
                    Add("hydrocarbon_ice");
                    Add("ice");
                    Add("noble_gases");
                    Add("atmospheric_gases");
                    Add("inorganic_carbon");
                    Add("salts");
                    break;
                case EMoonType.Ocean:
                    Add("fibers");
                    Add("microorganisms");
                    Add("salts");
                    Add("minerals");
                    Add("inorganic_carbon");
                    Add("ice");
                    break;
                case EMoonType.Desert:
                case EMoonType.Stone:
                    Add("alloys_ore");
                    Add("structural_metals");
                    Add("reactive_metals");
                    Add("minerals");
                    Add("salts");
                    break;
                case EMoonType.Lava:
                    Add("alloys_ore");
                    Add("high_tech_metals");
                    Add("reactive_metals");
                    Add("heavy_metals");
                    Add("precious_metals");
                    break;
                case EMoonType.Toxic:
                    Add("reactive_gases");
                    Add("reactive_metals");
                    Add("radioactive_elements");
                    break;
                case EMoonType.Blasted:
                    Add("radioactive_elements");
                    Add("heavy_metals");
                    break;
                default:
                    Add("minerals");
                    Add("structural_metals");
                    Add("reactive_metals");
                    break;
            }


            return GenerateDeposits(candidates, fullness, MoonSourceK);
        }

        private static int GetObjectsAmount(StarSys starSys)
        {
            var planets = starSys.PlanetSysArr;
            if (planets == null || planets.Length == 0) return 0;
            int count = planets.Length;
            for (int i = 0; i < planets.Length; i++)
            {
                var moons = planets[i].Moons;
                if (moons != null)
                    count += moons.Length;
            }
            return count;
        }

        private static void EnsureCatalog()
        {
            if (ReferenceEquals(_sourceCatalog, CATALOG.Items)) return;

            // При перезагрузке каталога ID могут измениться. Локализация на выбор залежей не влияет.
            CATALOG.LoadAll();
            IdByKey.Clear();
            foreach (var item in CATALOG.Items)
                if (item.IsMineable && !item.IsLootOnly)
                    IdByKey.Add(item.Key, item.Id);
            _sourceCatalog = CATALOG.Items;
        }

        private static ResourceDeposit[] GenerateDeposits(IReadOnlyList<int> candidates, float fullness, float k)
        {
            if (candidates == null || candidates.Count == 0)
                return Array.Empty<ResourceDeposit>();

            var uniqueCandidates = new List<int>(candidates.Count);
            var selectedIds = new HashSet<int>();
            for (int i = 0; i < candidates.Count; i++)
            {
                if (selectedIds.Add(candidates[i]))
                    uniqueCandidates.Add(candidates[i]);
            }

            if (uniqueCandidates.Count == 0)
                return Array.Empty<ResourceDeposit>();

            int count = Math.Clamp(1 + (int)(fullness * 2f) + Rng.Next(0, 2), 1, Math.Min(5, uniqueCandidates.Count));
            var deposits = new ResourceDeposit[count];
            for (int i = 0; i < count; i++)
            {
                int candidateIndex = Rng.Next(uniqueCandidates.Count);
                int resId = uniqueCandidates[candidateIndex];
                uniqueCandidates.RemoveAt(candidateIndex);
                float level = fullness * (0.6f + 0.4f * (float)Rng.NextDouble());
                level = Math.Clamp(level, 0.1f, 1f);
                float availability = fullness * k * starMetallicity * (0.8f + 0.2f * (float)Rng.NextDouble());
                availability = Math.Clamp(availability, 0.0f, 1.0f);
                deposits[i] = new ResourceDeposit
                {
                    DepositId = i + 1,
                    ResourceId = resId,
                    ResourcePurity = level,
                    Availability = availability
                };
            }

            return deposits;
        }

    }
}
