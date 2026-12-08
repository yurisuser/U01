namespace _Project.Scripts.Const
{
    /// <summary>Константы для слоя Continuum.</summary>
    public static class ContinuumConsts
    {
        public const float JumpPointRadius = 20f;            // Радиус точки входа в гиперпереход
        public const float JumpPointOffset = 30f;            // Отступ от последней орбиты/звезды до точки входа
        public const int JumpDurationTurns = 3;              // Длительность прыжка в ходах
        public const int ArrivalMinOrbitIndex = 1;           // Минимальный номер орбиты для выхода
        public const int ArrivalMaxOrbitIndex = 3;           // Максимальный номер орбиты для выхода
        public const int ApproachTurns = 2;                   // Подлёты в системе: до зоны и от выхода до станции (упрощённо)
        public const int JumpExitOrbitIndex = 3;              // Орбита выхода по умолчанию
    }
}
