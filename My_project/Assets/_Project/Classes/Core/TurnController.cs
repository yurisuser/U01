using System;
using _Project.Scripts.Const;
using _Project.Scripts.Core.GameState;
using _Project.Scripts.Simulation;
using _Project.Scripts.Thinker;

namespace _Project.Scripts.Core
{
    // Только основной поток меняет роли снимков и открывает готовый ход сцене.
    public sealed partial class TurnController
    {
        // Загрузка карты может задержать показ на границе, не меняя выбранный режим времени.
        private readonly Func<WorldSnapshot, bool> _viewReady;
        private readonly GameStateService _state;
        private readonly ITurnCalculation _calculation;
        private readonly double _playbackSeconds;
        private double _elapsed;
        private bool _prepared;
        private bool _ready;
        private int _local;
        private WorldSnapshot _previous = new();
        private WorldSnapshot _current;
        private WorldSnapshot _next = new();
        private ShipTurnPlayback _shown = new();
        private ShipTurnPlayback _pending = new();

        public TurnController(GameStateService state, ITurnCalculation calculation,
            double playbackSeconds = SimulationConsts.DefaultPlaybackSeconds, WorldSnapshot initial = null,
            Func<WorldSnapshot, bool> viewReady = null)
        {
            if (!(playbackSeconds > 0) || double.IsInfinity(playbackSeconds))
                throw new ArgumentOutOfRangeException(nameof(playbackSeconds));
            _state = state ?? throw new ArgumentNullException(nameof(state));
            _calculation = calculation ?? throw new ArgumentNullException(nameof(calculation));
            _viewReady = viewReady;
            _playbackSeconds = _elapsed = playbackSeconds;
            _current = initial ?? new WorldSnapshot { Systems = state.Galaxy, Turn = state.CurrentTurnNumber };
            _current.InitializeStationContacts();
            _state.StartAt(_current);
        }

        private void Prepare()
        {
            _ready = false;
            _state.BeginCalculation(); // До завершения обоих проходов снимок N доступен только для чтения.
            _local = _calculation.PrepareTurn(_current, _next, _state.PreviewSystemIndex, _pending);
            _prepared = true;
        }

        public void Tick(double elapsedSeconds)
        {
            if (!(elapsedSeconds >= 0) || double.IsInfinity(elapsedSeconds))
                throw new ArgumentOutOfRangeException(nameof(elapsedSeconds));

            // Правки между тиками уже внесены в N. Полностью заменяем подготовленный N+1.
            if (!_prepared || _state.RecalculationRequired) Prepare();

            if (_elapsed < _playbackSeconds)
            {
                _elapsed = Math.Min(_elapsed + elapsedSeconds, _playbackSeconds);
                _state.SetTurnProgress(_elapsed / _playbackSeconds);
                if (_elapsed < _playbackSeconds) return;
                if (_state.RunMode == ERunMode.Step && _state.RequestedRunMode == ERunMode.Step)
                    _state.SetRequestedRunMode(ERunMode.Paused);
            }

            if (!_ready)
            {
                if (!_calculation.TryCompleteTurn()) return; // При задержке остаёмся на конце N.
                _ready = true;
            }
            if (_local != _state.PreviewSystemIndex && _state.PreviewSystemIndex >= 0)
            {
                Prepare(); // Только при смене системы отладки без пилота.
                return;
            }

            if (!_state.AtBoundary) _state.ReachBoundary();
            if (_saveRequested && CanSave) WriteRequestedSave();
            var mode = _state.RequestedRunMode;
            if (mode == ERunMode.Paused || _state.RecalculationRequired)
            {
                _state.SetRunMode(ERunMode.Paused);
                _viewReady?.Invoke(_current);
                return;
            }

            if (_viewReady != null && !_viewReady(_next)) return;
            if (_state.RecalculationRequired) return; // Обработчик карты мог изменить N.

            (_previous, _current, _next) = (_current, _next, _previous);
            (_shown, _pending) = (_pending, _shown);
            _elapsed = 0;
            _state.PublishTurn(_previous, _current, _local, mode);
            Prepare(); // Подписчики уже перешли на новую пару.
        }
    }
}
