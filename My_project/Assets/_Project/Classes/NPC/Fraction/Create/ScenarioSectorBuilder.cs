using System;
using System.Collections.Generic;
using System.IO;
using _Project.Scripts.Const;
using _Project.Scripts.Core;
using _Project.Scripts.Galaxy.Data;
using _Project.Scripts.Galaxy.Generation;
using _Project.Scripts.Simulation;
using UnityEngine;

namespace _Project.Scripts.NPC.Fraction.Create
{
    // Созвездие строится отдельно. До установки на галактическую карту все индексы локальны.
    internal static class ScenarioSectorBuilder
    {
        public static StarSys[] Build(SectorLayout plan, Queue<UID> reusable)
        {
            if (!FractionService.TryGetById(plan.fractionId, out var owner))
                throw new InvalidDataException($"Для созвездия {plan.constellationId} нет фракции {plan.fractionId}");

            var systems = new StarSys[plan.network.Length];
            var byRole = new Dictionary<string, int>();
            var links = new List<int>[systems.Length];
            for (int i = 0; i < systems.Length; i++)
            {
                var node = plan.network[i];
                var position = Position(plan.constellationId, node);
                systems[i] = new StarSys
                {
                    Uid = reusable.Count > 0 ? reusable.Dequeue() : UIDService.Create(EEntityType.Star),
                    ConstellationId = plan.constellationId, GalaxyPosition = position,
                    OldX = position.x, OldY = position.y, State = new LocalSysRuntimeContext()
                };
                byRole.Add(node.role, i);
                links[i] = new List<int>();
                foreach (string target in node.connectTo ?? Array.Empty<string>())
                {
                    int neighbour = byRole[target];
                    links[i].Add(neighbour);
                    links[neighbour].Add(i);
                }
            }

            // Заселение и привязка всех предприятий завершаются до присоединения внешних переходов.
            for (int i = 0; i < systems.Length; i++) systems[i].links = links[i].ToArray();
            FractionsSpawner.SpawnForFraction(systems, owner, byRole);
            return systems;
        }

        // Локальные координаты отсчитываются от внутренней дуги и начального луча сектора.
        private static Vector3 Position(int sector, SectorNode node)
        {
            var radii = ConstellationCreator.GetSectorsRows();
            var segments = ConstellationCreator.GetSectorRowsSegments();
            int segment = sector - 1;
            for (int row = 0; row < segments.Length; row++)
            {
                if (segment >= segments[row].Length)
                {
                    segment -= segments[row].Length;
                    continue;
                }
                float inner = row == 0 ? GalaxyConstants.MinStarInterval * GalaxyConstants.CentralBlackHoleIntervalK : radii[row - 1];
                float radius = Mathf.Lerp(inner, radii[row], node.radial);
                float angle = segments[row][segment] + node.angular * 2f * Mathf.PI / segments[row].Length;
                return new Vector3(radius * Mathf.Cos(angle), radius * Mathf.Sin(angle), GalaxyConstants.GalaxyStarLayer);
            }
            throw new InvalidDataException($"Созвездие {sector} вне разметки галактики");
        }
    }
}
