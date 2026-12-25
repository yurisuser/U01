using System;
using _Project.Scripts.Const;
using _Project.Scripts.Core.GameState;

namespace _Project.Scripts.Core
{
    /// <summary>Владеет переходом между ходами. Вызывается только в основном потоке.</summary>
    public sealed class TurnController
    {
        private readonly GameStateService _state;
        private readonly ITurnCalculation _calculation;
        private readonly double _playbackSeconds;
        private double _elapsed;
        private bool _prepared;
        private bool _inputClosed;

        public TurnController(GameStateService state, ITurnCalculation calculation,
            double playbackSeconds = SimulationConsts.DefaultPlaybackSeconds)
        {
            if (!(playbackSeconds > 0) || double.IsInfinity(playbackSeconds))
                throw new ArgumentOutOfRangeException(nameof(playbackSeconds));

            _state = state ?? throw new ArgumentNullException(nameof(state));
            _calculation = calculation ?? throw new ArgumentNullException(nameof(calculation));
            _playbackSeconds = playbackSeconds;
            _elapsed = playbackSeconds; // Исходный мир уже на границе. Нулевой день проигрывать не нужно.
        }

        /// <summary>Один вызов от источника времени. За вызов допускается только один переход.</summary>
        public void Tick(double elapsedSeconds)
        {
            if (!(elapsedSeconds >= 0) || double.IsInfinity(elapsedSeconds))
                throw new ArgumentOutOfRangeException(nameof(elapsedSeconds));

            if (_elapsed < _playbackSeconds)
            {
                _elapsed = Math.Min(_elapsed + elapsedSeconds, _playbackSeconds);
                _state.SetTurnProgress(_elapsed / _playbackSeconds);
                if (_elapsed < _playbackSeconds)
                    return; // Пауза и смена снимков возможны только после полного показа.

                if (_state.RunMode == ERunMode.Step && _state.RequestedRunMode == ERunMode.Step)
                    _state.SetRequestedRunMode(ERunMode.Paused); // Запрос одного хода исчерпан.
            }

            var mode = _state.RequestedRunMode;
            if (mode == ERunMode.Paused)
            {
                _state.SetRunMode(ERunMode.Paused);
                return; // На обычной паузе ввод для следующего хода остаётся открытым.
            }

            int next = checked(_state.CurrentTurnNumber + 1);
            if (!_prepared)
            {
                _calculation.PrepareTurn(next); // Первый расчёт при старте игры.
                _prepared = true;
            }

            if (!_inputClosed)
            {
                _calculation.CloseInput(mode);
                _inputClosed = true;
            }

            if (!_calculation.TryCompleteTurn())
                return; // Остаёмся в конце текущего хода без блокировки Unity и накопления времени.

            _elapsed = 0;
            _inputClosed = false;
            _state.PublishTurn(next, mode); // Данные, номер и начало показа видны вместе.
            _calculation.PrepareTurn(checked(next + 1));
        }
    }
}
