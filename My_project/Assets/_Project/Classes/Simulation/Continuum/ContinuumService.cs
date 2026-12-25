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

        public ContinuumService()
        {
            if (Instance != null)
                throw new System.InvalidOperationException("Сервис переходов уже подключён к игре.");
            Instance = this;
        }

        // При повторном запуске игры процессоры прыжка должны видеть новый список переходов.
        internal void Detach()
        {
            if (ReferenceEquals(Instance, this))
                Instance = null;
        }

        /// <summary>Добавить корабль в континуум.</summary>
        public void Enqueue(in ContinuumTransit transit)
        {
            lock (_sync)
                _transits.Add(transit);
        }
    }
}
