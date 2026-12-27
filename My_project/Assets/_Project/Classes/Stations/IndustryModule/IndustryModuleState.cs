namespace _Project.Scripts.Stations
{
    /// <summary>Текущее состояние индустриального модуля станции.</summary>
    public sealed class IndustryModuleState : IStationModuleState
    {
        internal IndustryModuleState Copy() => (IndustryModuleState)MemberwiseClone(); // Только числовые поля.

        public double Remainder; // дробная часть добычи, переносимая между циклами
        public int ResourceId; // ресурс линии
        public int DepositId; // месторождение линии
        public int LastProductionTurn; // последний ход, учтённый производством
        public int ProductionProgressTurns; // накопленный прогресс текущего цикла в ходах
    }
}
