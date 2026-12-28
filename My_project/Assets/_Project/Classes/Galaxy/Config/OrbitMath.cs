using _Project.Scripts.Const;
using UnityEngine;

namespace _Project.Scripts.Galaxy.Config
{
    /// <summary>
    /// Вспомогательные функции для перевода орбит в юниты сцены.
    /// </summary>
    public static class OrbitMath
    {
        // Первая орбита станции отсчитывается от центра луны или входа в гиперкоридор.
        public static Vector3 FirstSatelliteOrbitPosition(Vector3 center, Vector3 direction)
        {
            if (direction.sqrMagnitude <= StationConsts.MinimumDirectionSquared)
                direction = Vector3.right;
            return center + direction.normalized * StarSysemConstants.SatelliteOrbitUnit;
        }

        // Расстановка станции и отрисовка луны должны использовать один угол.
        public static float MoonAngle(int planetIndex, int moonIndex, int orbitIndex) =>
            SeedAngle(planetIndex + 1, moonIndex + 1, Mathf.Max(0, orbitIndex));

        public static float SeedAngle(int first, int second, int orbit = 0) =>
            SeedAngle(unchecked(first * OrbitSeedConsts.Primary ^ second * OrbitSeedConsts.Secondary ^ orbit * OrbitSeedConsts.Orbit));

        // Сохраняем порядок операций для совпадения с ранее сгенерированными системами.
        public static float SeedAngle(int seed)
        {
            unchecked
            {
                uint x = (uint)seed;
                x ^= x >> OrbitSeedConsts.FirstShift;
                x *= OrbitSeedConsts.FirstMultiplier;
                x ^= x >> OrbitSeedConsts.SecondShift;
                x *= OrbitSeedConsts.SecondMultiplier;
                x ^= x >> OrbitSeedConsts.ThirdShift;
                x *= OrbitSeedConsts.ThirdMultiplier;
                x ^= x >> OrbitSeedConsts.FinalShift;
                return (x & OrbitSeedConsts.SampleMask) / (float)OrbitSeedConsts.SampleCount * Mathf.PI * 2f;
            }
        }

        // Внешняя планетная орбита системы, даже если на ней нет планеты.
        public static float OuterOrbitRadius => PlanetOrbitIndexToUnits(StarSysemConstants.OrbitSlots);

        public static float PlanetOrbitIndexToUnits(int orbitIndex)
        {
            return Mathf.Max(0, orbitIndex) * StarSysemConstants.PlanetOrbitUnit;
        }
    }
}
