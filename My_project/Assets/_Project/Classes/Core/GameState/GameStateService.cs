using System;
using _Project.Items;
using _Project.Scripts.Thinker;
using _Project.Scripts.Core.GameState.GameStateMembers;
using _Project.Scripts.Galaxy.Data;
using _Project.Scripts.Stations;

namespace _Project.Scripts.Core.GameState
{
    /// <summary>Состояние игры для интерфейса и расчёта. Переходами управляет TurnController.</summary>
    public sealed class GameStateService
    {
        private StarSys[] _galaxy = Array.Empty<StarSys>();
        private int[][] _constellationList = Array.Empty<int[]>();
        private readonly SelectedService _selectedService = new SelectedService();
        private int _activeLocalSystemIndex = -1;
        private int _previewSystemIndex = -1;

        public event Action StateChanged;
        public event Action BoundaryReached;
        public bool InputFormOpen { get; set; }
        public bool AtBoundary { get; private set; }
        internal bool RecalculationRequired { get; private set; }
        internal bool CanEdit => RunMode == ERunMode.Paused && CanContactStations &&
            (AtBoundary || RecalculationRequired); // До следующего тика можно внести несколько правок.
        public WorldSnapshot Previous { get; private set; }
        public WorldSnapshot Current { get; private set; }
        internal bool ObserverMode { get; set; }

        // Связь определяет опубликованное положение пилота. В режиме без пилота перехода нет.
        internal bool CanContactStations => Current != null && Current.Player?.InTransit != true;

        // Просмотр карточки использует опубликованный снимок и сам по себе ничего не открывает.
        public TradeModuleState StationMarket(in Station station)
        {
            if (!CanContactStations) return null;
            return StationTradePlanner.PlayerMarket(station, ObserverMode && Current.Player == null);
        }

        internal void ReachBoundary()
        {
            AtBoundary = true;
            BoundaryReached?.Invoke();
        }

        internal void BeginCalculation()
        {
            AtBoundary = false;
            RecalculationRequired = false;
        }

        // Изменился сам N. Ранее рассчитанный N+1 больше нельзя публиковать.
        private void InvalidateNext()
        {
            AtBoundary = false;
            RecalculationRequired = true;
            NotifyChanged();
        }

        // Проверка доступа и пересчёт заявок остаются у планировщика станции.
        public bool TrySetStationTrade(int systemIndex, int stationId, bool allowExternal, params ItemKey[] goods)
        {
            if (!CanEdit || (uint)systemIndex >= Current.Systems.Length) return false;
            var stations = Current.Systems[systemIndex].Stations;
            if (stations == null) return false;
            foreach (var station in stations)
            {
                if (station.Uid.Id != stationId) continue;
                if (!StationTradePlanner.TrySetTradeSettings(station, allowExternal, goods, out bool changed)) return false;
                if (changed) InvalidateNext();
                return true;
            }
            return false;
        }

        public bool TryOrder(int id, ShipOrder order) => EditOrder(id, EOrderEdit.Replace, order);
        public bool TryAddOrder(int id, ShipOrder order) => EditOrder(id, EOrderEdit.Add, order);
        public bool TryRemoveLastOrder(int id) => EditOrder(id, EOrderEdit.Remove, default);

        // Доступны свои корабли в космосе и в доках, независимо от открытой карты. В переходе связи нет.
        private bool EditOrder(int id, EOrderEdit edit, ShipOrder order)
        {
            if (!CanEdit) return false;
            foreach (var system in Current.Systems)
            foreach (var ship in system.Residents())
            {
                if (ship.Uid.Id != id) continue;
                if (!ship.IsActive || ship.Owner?.FractionType != EFractionTypes.Player) return false;
                if (order.Type == EOrderType.Move && Current.Player?.Aboard(ship) != true) return false;
                if (edit != EOrderEdit.Remove && !ShipDecisions.CanAssign(ship, order)) return false;
                if (!ShipDecisions.TryEdit(ship, Current.Turn, edit, order)) return false;
                InvalidateNext();
                return true;
            }
            return false;
        }

        public ERunMode RunMode { get; private set; } = ERunMode.Paused;
        public ERunMode RequestedRunMode { get; private set; } = ERunMode.Paused;
        public int CurrentTurnNumber { get; private set; }
        public double TurnProgress { get; private set; } = 1d; // До первого хода показываем исходное состояние.
        public StarSys[] Galaxy => _galaxy;
        public int[][] ConstellationList => _constellationList;
        public int SelectedSystemIndex => _selectedService.SelectedSystemService.SelectedSystemIndex;
        public int ActiveLocalSystemIndex => _activeLocalSystemIndex;
        public int PlayerSystemIndex => Current?.Player?.SystemIndex ?? -1;
        // В проверочном мире без пилота любую систему можно открыть для отладки патруля.
        public bool IsRemoteView => Current?.Player != null && SelectedSystemIndex != PlayerSystemIndex;
        public SelectedService SelectedService => _selectedService;

        public StarSys? GetSelectedSystem()
        {
            return _selectedService.SelectedSystemService.GetSelectedSystem(_galaxy);
        }

        public StarSys? GetActiveLocalSystem()
        {
            if (_activeLocalSystemIndex < 0 || _activeLocalSystemIndex >= _galaxy.Length)
                return null;

            return _galaxy[_activeLocalSystemIndex];
        }

        // Интерфейс меняет только запрос. Контроллер применит его на границе.
        public void SetRequestedRunMode(ERunMode mode)
        {
            if (RequestedRunMode == mode)
                return;

            RequestedRunMode = mode;
            NotifyChanged();
        }

        internal void SetRunMode(ERunMode mode)
        {
            if (RunMode == mode)
                return;

            RunMode = mode;
            NotifyChanged();
        }

        // Обновление каждого кадра не вызывает перерисовку всех панелей через StateChanged.
        internal void SetTurnProgress(double progress)
        {
            TurnProgress = progress;
            GetActiveLocalSystem()?.State?.Playback?.Seek(progress);
        }

        internal void PublishTurn(WorldSnapshot previous, WorldSnapshot current, int local, ERunMode mode)
        {
            Previous = previous;
            Current = current;
            _galaxy = current.Systems;
            _activeLocalSystemIndex = local;
            AtBoundary = false;
            CurrentTurnNumber = current.Turn;
            RunMode = mode;
            SetTurnProgress(0);
            NotifyChanged(); // Одно уведомление после смены всех данных показа.
        }

        internal void StartAt(WorldSnapshot snapshot)
        {
            Current = snapshot;
            CurrentTurnNumber = snapshot.Turn;
            _galaxy = snapshot.Systems;
            AtBoundary = true; // Исходный снимок до первого запуска Думателя.
            RecalculationRequired = false;
        }

        internal void RestoreBoundary(TurnSave save)
        {
            Previous = null;
            Current = save.Current;
            _galaxy = Current.Systems;
            _constellationList = save.Constellations;
            CurrentTurnNumber = Current.Turn;
            _selectedService.ClearSelected();
            if (save.Selected < 0) _selectedService.SelectedSystemService.ClearSelectedSystem();
            else _selectedService.SelectedSystemService.SelectSystemByIndex(save.Selected, _galaxy, out _);
            _activeLocalSystemIndex = save.ActiveLocal;
            _previewSystemIndex = Current.Player == null ? save.Local : -1;
            TurnProgress = 1;
            RequestedRunMode = RunMode = save.Paused ? ERunMode.Paused : ERunMode.Auto;
            AtBoundary = true;
            RecalculationRequired = false;
            NotifyChanged();
        }

        public void SetGalaxy(StarSys[] galaxy)
        {
            _galaxy = galaxy ?? Array.Empty<StarSys>();
            _selectedService.SelectedSystemService.OnGalaxySet(_galaxy);
            if (_activeLocalSystemIndex >= _galaxy.Length)
                _activeLocalSystemIndex = -1;
            if (_previewSystemIndex >= _galaxy.Length)
                _previewSystemIndex = -1;

            NotifyChanged();
        }

        internal void SetConstellationList(int[][] list)
        {
            _constellationList = list ?? Array.Empty<int[]>();
        }

        // Выбор на карте не меняет режим времени и не ждёт фоновый поток.
        public bool SelectSystemByIndex(int index)
        {
            bool success = _selectedService.SelectedSystemService.SelectSystemByIndex(index, _galaxy, out var changed);
            if (changed)
                NotifyChanged();
            return success;
        }

        public bool SelectSystemByUid(UID uid)
        {
            bool success = _selectedService.SelectedSystemService.SelectSystemByUid(uid, _galaxy, out var changed);
            if (changed)
                NotifyChanged();
            return success;
        }

        public void ClearSelectedSystem()
        {
            if (_selectedService.SelectedSystemService.ClearSelectedSystem())
                NotifyChanged();
        }

        public bool ActivateLocalFromSelectedSystem()
        {
            if (Current?.Player != null) return false; // Ручной выбор только в прототипе без пилота.
            int selected = SelectedSystemIndex;
            if (selected < 0 || selected >= _galaxy.Length)
                return false;

            _previewSystemIndex = selected;
            return true;
        }

        public bool DeactivateLocalSystem()
        {
            if (Current?.Player != null) return false;
            _previewSystemIndex = -1;
            return true;
        }

        // Только для ручного просмотра патруля без пилота игрока.
        internal int PreviewSystemIndex => Current?.Player == null ? _previewSystemIndex : -1;

        private void NotifyChanged() => StateChanged?.Invoke();
    }
}
