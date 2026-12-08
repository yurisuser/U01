using _Project.Scripts.Const;
using _Project.Scripts.Galaxy.Data;
using UnityEngine;

namespace _Project.Scripts.Simulation.Jump
{
    /// <summary>Локальная точка входа в гиперпереход из одной звёздной системы в другую.</summary>
    public readonly struct JumpPoint
    {
        public JumpPoint(int systemIndex, int targetSystemIndex, Vector3 center, float radius, Vector3 direction)
        {
            SystemIndex = systemIndex;
            TargetSystemIndex = targetSystemIndex;
            Center = center;
            Radius = radius;
            Direction = direction;
        }

        public int SystemIndex { get; }
        public int TargetSystemIndex { get; }
        public Vector3 Center { get; }
        public float Radius { get; }
        public Vector3 Direction { get; }

        public static bool TryCreate(StarSys[] galaxy, int systemIndex, int targetSystemIndex, out JumpPoint point)
        {
            point = default;
            if (galaxy == null || !IsValidIndex(systemIndex, galaxy) || !IsValidIndex(targetSystemIndex, galaxy))
                return false;
            if (systemIndex == targetSystemIndex || !HasLink(galaxy[systemIndex].links, targetSystemIndex))
                return false;

            var system = galaxy[systemIndex];
            var target = galaxy[targetSystemIndex];
            Vector3 direction = (target.GalaxyPosition - system.GalaxyPosition).normalized;
            if (direction.sqrMagnitude <= 0.0001f)
                return false;

            float outerOrbitUnits = StarSysemConstants.OrbitSlots * StarSysemConstants.PlanetOrbitUnit;
            float offset = Mathf.Max(outerOrbitUnits, system.Star.radius) + ContinuumConsts.JumpPointOffset;

            point = new JumpPoint(
                systemIndex,
                targetSystemIndex,
                direction * offset,
                ContinuumConsts.JumpPointRadius,
                direction);
            return true;
        }

        private static bool HasLink(int[] links, int targetSystemIndex)
        {
            if (links == null)
                return false;

            for (int i = 0; i < links.Length; i++)
            {
                if (links[i] == targetSystemIndex)
                    return true;
            }

            return false;
        }

        private static bool IsValidIndex(int index, StarSys[] galaxy)
        {
            return index >= 0 && index < galaxy.Length;
        }
    }
}
