using System;
using System.Collections.Generic;
using System.Linq;
using _Project.DataAccess;
using _Project.Scripts.Const;
using _Project.Scripts.Core;
using _Project.Scripts.Galaxy.Data;
using _Project.Scripts.NPC.Fraction;
using _Project.Scripts.NPC.Fraction.Create;
using UnityEngine;
using static _Project.Scripts.Editor.StationVerification;

namespace _Project.Scripts.Editor
{
    // Каталоги и карту проверяем отдельно. На карте одноимённая запись каталога становится объектом.
    internal static class GalaxyNameVerification
    {
        private static void Add(Dictionary<string, string> names, string name, string source)
        {
            if (string.IsNullOrWhiteSpace(name)) throw new InvalidOperationException($"Нет имени у {source}");
            var key = StarNameCatalog.NameKey(name);
            if (names.TryGetValue(key, out var first))
                throw new InvalidOperationException($"Повтор имени «{name}» у {source} и {first}");
            names.Add(key, source);
        }

        private static Dictionary<string, string> Start()
        {
            var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var owner in CATALOG.FractionsById.Values) Add(names, owner.Name, $"фракции {owner.Id}");
            foreach (var sector in CATALOG.ConstellationNames) Add(names, sector.Text, $"созвездия {sector.Id}");
            return names;
        }

        internal static void VerifyCatalogs()
        {
            var names = Start();
            foreach (var owner in CATALOG.FractionsById.Values)
            {
                foreach (var star in owner.StarNames) Add(names, star, $"звезды {owner.Name}");
                foreach (var planet in owner.PlanetNames) Add(names, planet, $"планеты {owner.Name}");
                foreach (var moon in owner.MoonNames) Add(names, moon, $"луны {owner.Name}");
            }
            int count = names.Count;
            // Составное имя вроде «Nemorina e» может совпасть с собственным именем «Nemorinae».
            foreach (var owner in CATALOG.FractionsById.Values)
            foreach (var star in owner.StarNames)
            for (int p = 0; p < StarSysemConstants.OrbitSlots; p++)
                Add(names, StarNameCatalog.ComposePlanetName(star, p), $"орбиты звезды {star}");
            Debug.Log($"NAME_CATALOG entries={count} derived={names.Count - count}");
        }

        internal static void VerifyMap(StarSys[] map)
        {
            var names = Start();
            int count = names.Count;
            foreach (var system in map)
            {
                var star = system.Star;
                Check(star.Uid.Type == EEntityType.Star && star.Uid.Id > 0 &&
                    star.Uid.Equals(system.Uid) && system.Name == star.Name,
                    $"Неверное имя или UID звезды {system.Name}");
                Add(names, star.Name, $"звезды {star.Uid.Id}");
                foreach (var body in system.PlanetSysArr)
                {
                    Check(body.MotherStarUid.Equals(star.Uid), $"Чужая звезда у {body.Planet.Name}");
                    Add(names, body.Planet.Name, $"планеты {body.Planet.Uid.Id} у {star.Name}");
                    foreach (var moon in body.Moons)
                        Add(names, moon.Name, $"луны {moon.Uid.Id} у {body.Planet.Name}");
                }
            }
            Debug.Log($"NAME_MAP systems={map.Length} bodies={names.Count - count}");
        }

        // Первая и последняя звёзды получают один префикс и совпадающий код после округления.
        internal static void VerifyLimits()
        {
            var map = new StarSys[CATALOG.StarPrefixes.Count + 2];
            map[1].OldX = -142;
            map[1].OldY = 119;
            map[^1].OldX = 42;
            map[^1].OldY = 19;
            StarNameCatalog.PrepareStarNames(map);
            Check(StarNameCatalog.GetStarName(1, map[1].OldX, map[1].OldY) == StarNameCatalog.Get(1) + "-4219" &&
                StarNameCatalog.GetStarName(map.Length - 1, map[^1].OldX, map[^1].OldY) == StarNameCatalog.Get(2) + "-4219",
                "При совпадении координат не выбран следующий свободный префикс");

            // Теперь все префиксы заняты для одного кода. Выбор сохраняется и при расширении каталога.
            Array.Clear(map, 0, map.Length);
            StarNameCatalog.PrepareStarNames(map);
            var first = StarNameCatalog.GetStarName(1, 0, 0);
            var last = StarNameCatalog.GetStarName(map.Length - 1, 0, 0);
            Check(last != first && last.EndsWith("-0000", StringComparison.Ordinal), "Исчерпание префиксов");
            StarNameCatalog.Get(map.Length);
            Check(StarNameCatalog.TryGetStarName(map.Length - 1, 0, 0, out var repeat) && repeat == last,
                "При расширении каталога изменилось выданное имя");

            // Сценарий занимает первые системы. Последние обязаны сохранить координатные обозначения.
            Check(FractionService.TryGetById(VerificationConsts.FreeholdsId, out var owner), "Нет Фрихолда");
            var catalog = CATALOG.FractionsById[owner.Id];
            var roles = FractionScenarioHandler.ReadTemplate(catalog).Select((s, i) => (s.role, i))
                .ToDictionary(x => x.role, x => x.i);
            var sector = new StarSys[catalog.StarNames.Count + 1];
            for (int i = 0; i < sector.Length; i++)
            {
                var uid = UIDService.Create(EEntityType.Star);
                var name = $"TEST-{i}";
                sector[i] = new StarSys { Uid = uid, DisplayName = name, ConstellationId = owner.HomeSector,
                    Star = new Star { Uid = uid, Name = name }, PlanetSysArr = Array.Empty<PlanetSys>() };
            }
            var boundary = catalog.StarNames.Count - roles.Count;
            string original = sector[boundary].Name;
            FractionsSpawner.SpawnForFraction(sector, owner, roles);
            Check(sector[boundary].Name == original && sector[0].Name == catalog.StarNames.Last(),
                "Имена из конца списка повторно выданы обычным звёздам");
            VerifyMap(sector);
        }
    }
}
