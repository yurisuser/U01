namespace _Project.Scripts.Stations
{
    /// <summary>Конфиг модуля хранилища.</summary>
    public sealed class StorageModuleData : IStationModuleData
    {
        public _Project.Items.ECargoType Category { get; internal set; }
        public int Capacity { get; internal set; } // вместимость хранилища
        public EStationModuleType ModuleType => EStationModuleType.Storage; // идентификатор типа
    }
}
