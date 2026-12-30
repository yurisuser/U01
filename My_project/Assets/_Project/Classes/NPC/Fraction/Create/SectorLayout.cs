using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using _Project.Scripts.Const;
using _Project.DataAccess;
using UnityEngine;

namespace _Project.Scripts.NPC.Fraction.Create
{
    // Сценарий задаёт соседство по ролям. Соседние созвездия определяет общая карта.
    [Serializable]
    internal sealed class SectorLayout
    {
        public int fractionId;
        public int constellationId;
        public SectorNode[] network;

        // Сектора без описания сети по-прежнему заселяются выбором систем через pick.
        public static IEnumerable<SectorLayout> ReadAll()
        {
            foreach (var owner in FractionService.GetAll())
            {
                if (owner.HomeSector <= 0 || !CATALOG.FractionsById.TryGetValue(owner.Id, out var catalog) ||
                    string.IsNullOrWhiteSpace(catalog.DirectoryPath)) continue;
                string path = Path.Combine(catalog.DirectoryPath, "sector.json");
                if (!File.Exists(path)) continue;
                var layout = JsonUtility.FromJson<SectorLayout>(File.ReadAllText(path));
                if (layout?.network == null || layout.network.Length == 0) continue;
                if (layout.fractionId != owner.Id || layout.constellationId != owner.HomeSector)
                    throw new InvalidDataException($"Владелец или домашнее созвездие в {path} расходится с fraction.json");
                layout.Validate();
                yield return layout;
            }
        }

        // Связь с ранее объявленным узлом гарантирует связность всей схемы.
        internal void Validate()
        {
            string label = $"Созвездие {constellationId}";
            var degree = new Dictionary<string, int>();
            foreach (var node in network)
            {
                if (node == null || string.IsNullOrWhiteSpace(node.role) || degree.ContainsKey(node.role))
                    throw new InvalidDataException($"{label}: пропущена или повторена роль '{node?.role}'");
                if (!(node.radial > 0 && node.radial < 1 && node.angular > 0 && node.angular < 1))
                    throw new InvalidDataException($"{label}: координаты {node.role} вне сектора");
                var links = node.connectTo ?? Array.Empty<string>();
                if ((degree.Count > 0 && links.Length == 0) || links.Distinct().Count() != links.Length)
                    throw new InvalidDataException($"{label}: нет связи или повтор перехода у {node.role}");
                foreach (string target in links)
                {
                    if (string.IsNullOrWhiteSpace(target) || !degree.ContainsKey(target))
                        throw new InvalidDataException($"{label}: для {node.role} сначала нужно объявить '{target}'");
                    degree[target]++;
                }
                degree.Add(node.role, links.Length);
            }
            if (degree.Values.Any(n => n > GalaxyConstants.MaxConstellationLinks) ||
                !network.Any(node => node.fringe && degree[node.role] < GalaxyConstants.MaxConstellationLinks))
                throw new InvalidDataException($"{label}: превышен лимит переходов или нет выхода к окраине");
        }
    }
}
