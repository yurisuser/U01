using System;
using System.Collections.Generic;
using _Project.Scripts.Ships;

namespace _Project.Scripts.Simulation
{
    /// <summary>Данные системы. Только для локального показа подключается запись движения.</summary>
    public sealed class LocalSysRuntimeContext
    {
        public List<Ship> Ships { get; } = new List<Ship>(50);
        public List<Thinker.DistressSignal> Signals { get; } = new();
        internal ShipTurnPlayback Playback { get; set; }
        public IReadOnlyList<Ship> PrevShipSnapshots => Playback?.Previous ?? Ships;
        public IReadOnlyList<Ship> CurrShipSnapshots => Playback?.Current ?? Ships;
        public float ShipInterpolation => Playback?.Interpolation ?? 0f;
    }
}
