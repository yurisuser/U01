using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using _Project.DataAccess;
using _Project.Scripts.Galaxy.Data;
using _Project.Scripts.Stations;

namespace _Project.Scripts.NPC.Fraction.Create
{
    // Число установленных модулей относится к сценарию запуска, а не к свойствам залежи.
    [Serializable]
    internal sealed class ScenarioDeposit
    {
        public string resource;
        public float purity;
        public float availability;
        public float abundance;
        public int lines;

        public static void Place(ref StarSys system, int planetIndex, int moonIndex, ScenarioDeposit[] plan)
        {
            if (plan == null || plan.Length == 0) return;
            ref var body = ref system.PlanetSysArr[planetIndex];
            bool moon = moonIndex >= 0;
            bool inhabited = moon ? body.Moons[moonIndex].IsInhabited : body.Planet.IsInhabited;
            var resources = new HashSet<int>();
            var deposits = new ResourceDeposit[plan.Length];
            var lines = new List<ResourceDeposit>();
            for (int i = 0; i < plan.Length; i++)
            {
                var entry = plan[i];
                var item = CATALOG.Items.FirstOrDefault(x => x.Key == entry.resource && x.IsMineable);
                string location = $"{system.Name}, орбита {body.OrbitIndex}, ресурс '{entry.resource}'";
                if (item.Id <= 0 || !resources.Add(item.Id))
                    throw new InvalidDataException($"{location}: неизвестное сырьё или повтор на одном теле");
                if (!Valid(entry.purity) || entry.purity == 0 || !Valid(entry.availability) || !Valid(entry.abundance))
                    throw new InvalidDataException($"{location}: параметры должны быть в пределах 0–1, чистота выше нуля");
                var deposit = new ResourceDeposit
                {
                    ResourceId = item.Id, DepositId = i + 1, ResourcePurity = entry.purity,
                    Availability = entry.availability, Abundance = entry.abundance
                };
                if (entry.lines < 0 || entry.lines > deposit.MiningModuleLimit || inhabited && entry.lines > 0)
                    throw new InvalidDataException($"{location}: нельзя поставить {entry.lines} модулей добычи");
                deposits[i] = deposit;
                for (int line = 0; line < entry.lines; line++) lines.Add(deposit);
            }

            // Сначала регистрируем месторождения, затем обычная проверка привязки видит их по id.
            if (moon) body.Moons[moonIndex].ResourceDeposits = deposits;
            else body.Planet.ResourceDeposits = deposits;
            if (lines.Count > 0) StationSectorSeeder.PlaceMine(ref system, planetIndex, moonIndex, lines);
        }

        private static bool Valid(float value) => value >= 0f && value <= 1f;
    }
}
