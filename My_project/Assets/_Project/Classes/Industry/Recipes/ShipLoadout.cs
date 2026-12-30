using System.Collections.Generic;

namespace _Project.Industry.Recipes
{
    // Статический состав заказа. Выпущенный корабль хранит фактически установленные устройства.
    public sealed class ShipLoadout
    {
        public string Key { get; }
        public string ModelKey { get; }
        public string Role { get; }
        public IReadOnlyList<LoadoutDevice> Devices { get; }

        public ShipLoadout(string key, string modelKey, string role, LoadoutDevice[] devices)
        {
            Key = key;
            ModelKey = modelKey;
            Role = role;
            Devices = devices;
        }
    }
}
