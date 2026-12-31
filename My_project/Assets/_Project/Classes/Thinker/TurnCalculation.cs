using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using _Project.Scripts.Ships;
using _Project.Scripts.Stations;
using _Project.Scripts.Simulation;
using _Project.Scripts.Simulation.Continuum;
using _Project.Scripts.Simulation.Jump;

namespace _Project.Scripts.Thinker
{
    // Координатор одного расчёта. Время, публикация и выбор буферов остаются у ядра игры.
    public sealed class TurnCalculation : Core.ITurnCalculation, IDisposable
    {
        private readonly WorldCopy _copy = new();
        private readonly bool _patrolOnly;
        private SystemTurn[] _plans = Array.Empty<SystemTurn>();
        private readonly List<ContinuumTransit> _remaining = new();
        private readonly List<ContinuumTransit> _arrivals = new();
        private Task _worker;
        private TurnIndex _index;
        private WorldSnapshot _target;
        private Dictionary<int, ShipOrder> _assigned;
        private ShipTurnPlayback _playback;
        private int _local;
        private IReadOnlyDictionary<int, StationTradeSettings> _trade;
        private bool _closed;
        private bool _complete;

        public TurnCalculation(bool patrolOnly = false)
        {
            _patrolOnly = patrolOnly;
            // Патруль не получает поручений станций. Один пустой набор на все ходы.
            if (patrolOnly) _assigned = new Dictionary<int, ShipOrder>();
        }

        public int PrepareTurn(WorldSnapshot source, WorldSnapshot target, int local,
            ShipTurnPlayback playback, IReadOnlyDictionary<int, ShipOrder> manual)
        {
            if (_worker != null && !_complete) throw new InvalidOperationException("Предыдущий расчёт ещё занят");
            _target = target;
            // При наличии пилота выбор карты не участвует в расчёте.
            _local = source.Player?.SystemIndex ?? local;
            _closed = _complete = false;
            _playback = playback;
            _playback.Clear();
            _copy.Prepare(source, target);
            _index = new TurnIndex(source, _patrolOnly);
            _target.Markets = _index.Markets;
            if (!_patrolOnly) _assigned = SupplyPlanner.Assign(_index, _copy.BySupervisor);
            Array.Resize(ref _plans, target.Systems.Length);
            for (int i = 0; i < _plans.Length; i++) _plans[i] ??= new SystemTurn();
            if (!_patrolOnly) PrepareTransit();

            // Фоновый проход не обращается к Unity-сцене, вводу или локальным объектам N+1.
            var frozen = manual == null || manual.Count == 0 ? null : new Dictionary<int, ShipOrder>(manual);
            _worker = Task.Run(() =>
            {
                for (int i = 0; i < _plans.Length; i++)
                    if (i != _local) _plans[i].Calculate(i, target.Systems[i], _index, _assigned, frozen, null);
            });
            CalculateLocal(manual);
            return _local;
        }

#if UNITY_EDITOR
        internal int LocalCalculationCount { get; private set; }
#endif

        private void CalculateLocal(IReadOnlyDictionary<int, ShipOrder> manual)
        {
            if (_local < 0) return;
#if UNITY_EDITOR
            LocalCalculationCount++; // Считаем и подготовку хода, и повторный расчёт.
#endif
            // При пересчёте берём положение из N, даже если предыдущий вариант уже отправил корабль в путь.
            _target.Player = _plans[_local].Calculate(_local, _target.Systems[_local], _index, _assigned,
                manual, _playback, _index.Source.Player);
            _target.Systems[_local].State.Playback = _playback;
        }

        public void Revise(IReadOnlyDictionary<int, ShipOrder> manual)
        {
            if (_local < 0) throw new InvalidOperationException("Нет локальной системы для приказов");
            if (_complete && !_patrolOnly)
            {
                // Возвращаемся к независимым результатам удалённых систем до общего расчёта.
                foreach (var entry in _arrivals)
                    _target.Systems[entry.ToSystemIndex].State.Ships.Remove(entry.Ship);
                _target.Transit.Clear();
                _target.Events.Clear();
                _copy.ResetMarkets(_index.Source, _target, _plans);
            }
            _closed = _complete = false;
            _copy.ResetLocal(_index.Source, _target, _local);
            CalculateLocal(manual);
        }

        public void CloseInput(IReadOnlyDictionary<int, StationTradeSettings> trade = null)
        {
            _trade = trade;
            _closed = true;
        }

        public bool TryCompleteTurn()
        {
            if (_complete) return true;
            if (!_closed || !_worker.IsCompleted) return false;
            _worker.GetAwaiter().GetResult(); // Исключение из расчёта запрещает публикацию.
            // Снова собираем из N при пересчёте. Отменённый маршрут не открывает станции.
            _target.PlayerKnownStations.Clear();
            _target.PlayerKnownStations.UnionWith(_index.PlayerKnownStations);
            foreach (var plan in _plans)
                if (plan.Discoveries != null) _target.PlayerKnownStations.UnionWith(plan.Discoveries);
            // Поручения выданы по N. К моменту расчёта сделки уже действуют новые условия станции.
            if (_trade?.Count > 0)
                foreach (var system in _target.Systems)
                {
                    if (system.Stations == null) continue;
                    foreach (var station in system.Stations)
                        if (_trade.TryGetValue(station.Uid.Id, out var settings))
                            StationTradePlanner.ApplySettings(station, settings);
                }
            if (!_patrolOnly)
            {
                Settlement.Apply(_target, _plans, _index);
                _target.Transit.AddRange(_remaining);
                foreach (var entry in _arrivals)
                {
                    _target.Systems[entry.ToSystemIndex].State.Ships.Add(entry.Ship);
                    // Прибытие происходит после прохода систем. Контакт у выхода виден в N+1.
                    var stations = _target.Systems[entry.ToSystemIndex].Stations;
                    if (entry.Ship.Owner?.FractionType == EFractionTypes.Player && stations != null)
                        foreach (var station in stations)
                            if (station.InRadarRange(entry.Ship.Position))
                                _target.DiscoverStation(station);
                    if (_target.Player?.Aboard(entry.Ship) == true)
                        _target.Player = _target.Player.MoveTo(entry.ToSystemIndex);
                }
                if (_local >= 0) _playback.ReplaceLast(_target.Systems[_local].State.Ships);
            }
            // В обоих режимах Думатель обновляет заявки после сделок и производства по итоговому запасу.
            foreach (var system in _target.Systems)
            {
                StationTickService.TickTurn(system, _target.Turn);
                StationTradePlanner.Refresh(system);
            }
            _complete = true;
            return true;
        }

        private void PrepareTransit()
        {
            _arrivals.Clear();
            _remaining.Clear();
            foreach (var current in _target.Transit)
            {
                var entry = current;
                if (entry.RemainingTurns > 0) entry.RemainingTurns--;
                if (entry.RemainingTurns > 0 || !JumpPoint.TryCreate(_target.Systems, entry.ToSystemIndex,
                    entry.FromSystemIndex, out var exit))
                {
                    _remaining.Add(entry);
                    continue;
                }
                entry.Ship.Position = exit.Center;
                entry.Ship.CurrentSpeed = 0;
                if (entry.Ship.Work.Escaping) entry.Ship.Work.Escape.Command.Status = ECommandStatus.Success;
                else entry.Ship.Work.Mission.Command.Status = ECommandStatus.Success;
                // Только подтверждённый выход меняет запись движения до запуска обоих проходов.
                if (_target.Player?.Aboard(entry.Ship) == true) _local = entry.ToSystemIndex;
                _arrivals.Add(entry);
            }
            _target.Transit.Clear();
        }

        public void Dispose() => _worker?.GetAwaiter().GetResult();
    }
}
