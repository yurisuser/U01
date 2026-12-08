using System.Collections.Generic;

namespace _Project.Scripts.Simulation.Continuum
{
    /// <summary>Хранение кораблей, находящихся в межсистемном переходе.</summary>
    public sealed class ContinuumService
    {
        public static ContinuumService Instance { get; private set; }
        private readonly object _sync = new object();
        private readonly List<ContinuumTransit> _transits = new(32);

        // Список доступен обработчику только под общим замком локального шага и континуума.
        internal object SyncRoot => _sync;
        internal List<ContinuumTransit> TransitsUnsafe => _transits;

        public ContinuumService() { Instance ??= this; }

        /// <summary>Добавить корабль в континуум.</summary>
        public void Enqueue(in ContinuumTransit transit)
        {
            lock (_sync)
                _transits.Add(transit);
        }
    }
}
