using System;
using System.Runtime.ExceptionServices;
using System.Threading;
using _Project.Scripts.Simulation.Continuum;

namespace _Project.Scripts.Simulation.Core
{
    /// <summary>Один фоновый поток и один расчёт. Следующий ход до приёмки текущего недопустим.</summary>
    internal sealed class SimulationGlobalWorker : IDisposable
    {
        private readonly ISimulationPipeline _global;
        private readonly ContinuumPipeline _continuum;
        private readonly AutoResetEvent _start = new(false);
        private readonly Thread _thread;
        private SimulationStepContext _context;
        private ExceptionDispatchInfo _failure;
        private volatile bool _finished = true;
        private volatile bool _stopping;

        public SimulationGlobalWorker(ISimulationPipeline global, ContinuumService continuum)
        {
            _global = global;
            _continuum = new ContinuumPipeline(continuum);
            _thread = new Thread(Run) { IsBackground = true, Name = nameof(SimulationGlobalWorker) };
            _thread.Start();
        }

        public void StartTurn(in SimulationStepContext context)
        {
            if (_stopping)
                throw new ObjectDisposedException(nameof(SimulationGlobalWorker));
            if (!_finished)
                throw new InvalidOperationException("Предыдущий глобальный расчёт ещё выполняется.");

            _failure?.Throw();
            _context = context;
            _finished = false;
            _start.Set();
        }

        // Чтение volatile предшествует обращению к результатам фонового расчёта.
        public bool IsComplete()
        {
            if (!_finished)
                return false;

            _failure?.Throw(); // Ошибка расчёта не должна выглядеть как вечное ожидание или успех.
            return true;
        }

        private void Run()
        {
            while (true)
            {
                _start.WaitOne();
                if (_stopping)
                    return;

                try
                {
                    _continuum.RunStep(in _context);
                    _global.RunStep(in _context);
                }
                catch (Exception error)
                {
                    _failure = ExceptionDispatchInfo.Capture(error);
                }
                finally
                {
                    _finished = true;
                }
            }
        }

        public void Dispose()
        {
            if (_stopping)
                return;

            _stopping = true;
            _start.Set();
            _thread.Join(); // Только при остановке игры. Не освобождаем сигнал под работающим потоком.
            _start.Dispose();
        }
    }
}
