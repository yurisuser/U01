using System;
using _Project.Scripts.Const;
using _Project.Scripts.Core;
using _Project.Scripts.Core.GameState;
using _Project.Scripts.Simulation.Continuum;
using _Project.Scripts.Simulation.Global;
using _Project.Scripts.Simulation.Local;

namespace _Project.Scripts.Simulation.Core
{
    /// <summary>Адаптер действующих обработчиков, которые меняют мир по месту.</summary>
    public sealed class SimulationTurnCalculation : ITurnCalculation, IDisposable
    {
        private readonly GameStateService _state;
        private readonly ISimulationPipeline _local;
        private readonly SimulationGlobalWorker _worker;
        private readonly ContinuumService _continuum;
        private readonly SimulationEventBus _globalEvents = new();
        private readonly SimulationEventBus _localEvents = new();
        private readonly ShipTurnPlayback _playback = new();
        private LocalSysRuntimeContext _shownSystem;
        private int _turn;
        private int _localIndex;
        private ERunMode _mode;

        public SimulationTurnCalculation(GameStateService state)
        {
            _state = state ?? throw new ArgumentNullException(nameof(state));
            _local = new LocalSimulationPipeline();
            _continuum = new ContinuumService();
            _worker = new SimulationGlobalWorker(new GlobalSimulationPipeline(), _continuum);
        }

        public void PrepareTurn(int turn)
        {
            // До появления независимого рабочего снимка менять общий мир при открытом вводе нельзя.
            _turn = turn;
        }

        public void CloseInput(ERunMode mode)
        {
            _mode = mode;
            _localIndex = _state.RequestedLocalSystemIndex; // Один индекс для обоих проходов до конца расчёта.
            _state.IsUpdatingWorld = true;
            _globalEvents.Clear();
            var step = new SimulationStepContext(_state, _turn, SimulationConsts.GlobalStepSeconds,
                mode, _globalEvents, _localIndex, true);
            _worker.StartTurn(in step);
        }

        // После завершения глобального прохода можно безопасно читать прибытия из Continuum.
        public bool TryCompleteTurn()
        {
            if (!_worker.IsComplete())
                return false;

            if (_shownSystem != null)
                _shownSystem.Playback = null;

            _playback.Clear();
            _state.ApplyLocalSystem(_localIndex);
            _shownSystem = ResolveLocalSystem();
            if (_shownSystem != null)
                CalculateLocalTurn(); // На карте галактики все системы уже обработаны глобально.

            _state.IsUpdatingWorld = false;
            return true;
        }

        private void CalculateLocalTurn()
        {
            _playback.Record(_shownSystem.Ships);
            for (int i = 0; i < SimulationConsts.LocalStepsPerTurn; i++)
            {
                _localEvents.Clear();
                var step = new SimulationStepContext(_state, _turn, SimulationConsts.LocalStepSeconds,
                    _mode, _localEvents, _state.ActiveLocalSystemIndex, i == 0);
                _local.RunStep(in step);
                _playback.Record(_shownSystem.Ships);
            }

            _shownSystem.Playback = _playback;
        }

        private LocalSysRuntimeContext ResolveLocalSystem()
        {
            int index = _state.ActiveLocalSystemIndex;
            if (index < 0)
                return null;

            return _state.Galaxy[index].State ??= new LocalSysRuntimeContext();
        }

        public void Dispose()
        {
            _worker.Dispose();
            _continuum.Detach();
        }
    }
}
