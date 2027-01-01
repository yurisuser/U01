using System.Collections.Generic;
using _Project.Scripts.Galaxy.Data;
using _Project.DataAccess;

namespace _Project.Scripts.NPC.Fraction.Create
{
    public static class FractionsSpawner
    {
        private const float DefaultOwnedSecurityLevel = 0.1f;

        public static void SpawnAll(StarSys[] galaxy, ISet<int> authoredSectors = null)
        {
            var fractions = FractionService.GetAll();
            for (int i = 0; i < fractions.Count; i++)
                if (authoredSectors?.Contains(fractions[i].HomeSector) != true)
                    SpawnForFraction(galaxy, fractions[i], null);
        }

        internal static void SpawnForFraction(StarSys[] galaxy, Fraction fraction, IReadOnlyDictionary<string, int> roles)
        {
            if (galaxy == null || galaxy.Length == 0)
                return;

            if (fraction.HomeSector <= 0)
                return;

            CatalogFraction catalog = default;
            var hasCatalog = CATALOG.FractionsById != null
                && CATALOG.FractionsById.TryGetValue(fraction.Id, out catalog);

            // Сначала назначаем владельца. Имена из общего списка распределяет обработчик сценария.
            for (int i = 0; i < galaxy.Length; i++)
            {
                if (galaxy[i].ConstellationId != fraction.HomeSector) continue;
                galaxy[i].OwnerFrac = fraction;
                galaxy[i].SecurityLevel = DefaultOwnedSecurityLevel;
            }

            if (hasCatalog)
                FractionScenarioHandler.Apply(galaxy, fraction, catalog, roles);
        }
    }
}
