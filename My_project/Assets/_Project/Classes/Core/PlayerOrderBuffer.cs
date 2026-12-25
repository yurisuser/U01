using System.Collections.Generic;
using _Project.Scripts.Thinker;

namespace _Project.Scripts.Core
{
    public sealed class PlayerOrderBuffer
    {
        private readonly Dictionary<int, ShipOrder> _orders = new();
        internal IReadOnlyDictionary<int, ShipOrder> Orders => _orders;
        internal bool Dirty { get; private set; }

        internal void Replace(int shipId, ShipOrder order)
        {
            _orders[shipId] = order; // История нажатий не нужна.
            Dirty = true;
        }

        public bool TryGet(int shipId, out ShipOrder order) => _orders.TryGetValue(shipId, out order);
        internal void Accepted() => Dirty = false;
        internal void Clear()
        {
            _orders.Clear();
            Accepted();
        }
    }
}
