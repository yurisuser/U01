using System.Collections.Generic;
using UnityEngine;
using _Project.Scripts.Const;
using _Project.Scripts.Galaxy.Config;
using _Project.Scripts.Galaxy.Data;
using _Project.Scripts.NPC.Fraction;

namespace _Project.Scripts.Stations
{
    /// <summary>Расставляет станции в системе с учётом планет и границ орбит.</summary>
    public static class StationSpawner
    {
        /// <summary>Создаёт одну станцию в системе для указанной фракции и дефиниции.</summary>
        public static Station CreateForSystem(in StarSys sys, StationTypeDef def, Fraction owner)
        {
            Vector3 position = FindPosition(in sys);
            return StationCreator.Create(def, owner, position);
        }

        private static Vector3 FindPosition(in StarSys sys)
        {
            float orbitUnit = OrbitMath.PlanetOrbitIndexToUnits(1);
            float innerRadius = Mathf.Max(0f, StarSysemConstants.InnerDeadZoneOrbits * orbitUnit);
            int maxOrbitIndex = Mathf.Max(1, GetMaxOrbitIndex(sys));
            int outerIndex = Mathf.Min(maxOrbitIndex, StarSysemConstants.StationSpawnMaxOrbitIndex);
            float outerRadius = OrbitMath.PlanetOrbitIndexToUnits(outerIndex);
            if (outerRadius <= 0f)
                outerRadius = OrbitMath.PlanetOrbitIndexToUnits(StationConsts.FallbackOrbit); // запасной вариант

            if (outerRadius <= 0f || outerRadius <= innerRadius)
                return Vector3.zero;

            int targetOrbit = PickOrbitIndex(in sys);
            float targetRadius = Mathf.Max(innerRadius + orbitUnit, OrbitMath.PlanetOrbitIndexToUnits(targetOrbit));
            var planetPositions = CollectPlanetPositions(in sys, orbitUnit);
            if (planetPositions.Count == 0)
                return new Vector3(targetRadius, 0f, 0f); // если планет нет, поставим на выбранном радиусе

            float bestScore = -1f;
            float bestAngle = 0f;

            float angle = OrbitMath.SeedAngle(sys.Uid.Id);
            for (int i = 0; i < StarSysemConstants.MaxAngleAttempts; i++)
            {
                Vector3 candidate = AngleToPos(angle, targetRadius);
                float score = ScorePosition(candidate, planetPositions, targetRadius, outerRadius);
                if (score > bestScore)
                {
                    bestScore = score;
                    bestAngle = angle;
                }

                angle += StarSysemConstants.GoldenAngleRad;
            }

            return AngleToPos(bestAngle, targetRadius);
        }

        private static float ScorePosition(in Vector3 candidate, IReadOnlyList<Vector3> others, float radius, float outerRadius)
        {
            float minDistSq = float.MaxValue;
            for (int i = 0; i < others.Count; i++)
            {
                float d = (candidate - others[i]).sqrMagnitude;
                if (d < minDistSq)
                    minDistSq = d;
            }

            float distToOuter = Mathf.Max(0f, outerRadius - radius);
            float distScore = Mathf.Sqrt(minDistSq);
            return Mathf.Min(distScore, distToOuter); // ближе к объектам или границе — хуже
        }

        private static int GetMaxOrbitIndex(in StarSys sys)
        {
            int maxIndex = 0;

            if (sys.PlanetOrbits != null)
            {
                for (int i = 0; i < sys.PlanetOrbits.Length; i++)
                    maxIndex = Mathf.Max(maxIndex, sys.PlanetOrbits[i]);
            }

            if (sys.PlanetSysArr != null)
            {
                for (int i = 0; i < sys.PlanetSysArr.Length; i++)
                    maxIndex = Mathf.Max(maxIndex, sys.PlanetSysArr[i].OrbitIndex);
            }

            if (maxIndex <= 0)
                maxIndex = StationConsts.FallbackOrbit;

            return maxIndex;
        }

        private static int PickOrbitIndex(in StarSys sys)
        {
            var occupied = new HashSet<int>();
            if (sys.PlanetSysArr != null)
            {
                for (int i = 0; i < sys.PlanetSysArr.Length; i++)
                {
                    int idx = Mathf.Max(0, sys.PlanetSysArr[i].OrbitIndex);
                    occupied.Add(idx);
                }
            }

            int preferred = StationConsts.PreferredOrbit;
            int minOrbit = StationConsts.MinimumOrbit;
            int maxOrbit = StarSysemConstants.OrbitSlots;

            if (!occupied.Contains(preferred))
                return preferred;

            for (int delta = 1; delta <= maxOrbit; delta++)
            {
                int left = preferred - delta;
                int right = preferred + delta;

                if (left >= minOrbit && left <= maxOrbit && !occupied.Contains(left))
                    return left;
                if (right >= minOrbit && right <= maxOrbit && !occupied.Contains(right))
                    return right;
            }

            return Mathf.Clamp(preferred, minOrbit, maxOrbit);
        }

        private static List<Vector3> CollectPlanetPositions(in StarSys sys, float orbitUnit)
        {
            var list = new List<Vector3>();
            if (sys.PlanetSysArr == null || sys.PlanetSysArr.Length == 0)
                return list;

            for (int i = 0; i < sys.PlanetSysArr.Length; i++)
            {
                var p = sys.PlanetSysArr[i];
                float r = Mathf.Max(0, p.OrbitIndex) * orbitUnit;
                float angle = p.OrbitPosition;
                list.Add(new Vector3(Mathf.Cos(angle) * r, Mathf.Sin(angle) * r, 0f));
            }

            return list;
        }

        private static Vector3 AngleToPos(float angle, float radius)
        {
            return new Vector3(Mathf.Cos(angle) * radius, Mathf.Sin(angle) * radius, 0f);
        }
    }
}
