using System;
using System.Collections.Generic;
using System.IO;
using _Project.Scripts.Core.GameState;
using _Project.Scripts.Thinker;
using _Project.Scripts.Simulation;

namespace _Project.Scripts.Core
{
    public sealed partial class TurnController
    {
        private bool _loaded;
        private bool _saveRequested;
        private string _savePath;

        public bool CanSave => _ready && _state.AtBoundary && !_state.InputFormOpen && !_state.Orders.Dirty &&
            (_state.RequestedLocalSystemIndex < 0 || _state.RequestedLocalSystemIndex == _local);

        public bool RequestSave(string path)
        {
            if (_state.InputFormOpen) return false;
            _savePath = path;
            _saveRequested = true;
            return true;
        }

        private void WriteRequestedSave()
        {
            _saveRequested = false;
            string temporary = _savePath + ".tmp";
            using (var stream = File.Create(temporary)) Save(stream);
            if (File.Exists(_savePath)) File.Replace(temporary, _savePath, null);
            else File.Move(temporary, _savePath);
        }

        public void Save(Stream stream)
        {
            if (!CanSave) throw new InvalidOperationException("Сохранение доступно только на готовой границе");
            new TurnSave
            {
                Current = _current,
                Next = _next,
                Playback = _state.RequestedLocalSystemIndex < 0 ? new ShipTurnPlayback() : _pending,
                Orders = new Dictionary<int, ShipOrder>(_state.Orders.Orders),
                Paused = _state.RequestedRunMode == ERunMode.Paused,
                Local = _state.RequestedLocalSystemIndex,
                Selected = _state.SelectedSystemIndex,
                Constellations = _state.ConstellationList
            }.Write(stream);
        }

        public void Load(Stream stream)
        {
            if (_prepared && !CanSave) throw new InvalidOperationException("Для загрузки требуется граница хода");
            var save = TurnSave.Read(stream);
            _previous = new WorldSnapshot();
            _current = save.Current;
            _next = save.Next;
            _local = save.Local;
            _shown = new();
            _pending = save.Playback;
            if (_local >= 0) _next.Systems[_local].State.Playback = _pending;
            _elapsed = _playbackSeconds;
            _saveRequested = false;
            _loaded = _prepared = _inputClosed = _ready = true;
            _state.Orders.Clear();
            foreach (var item in save.Orders) _state.Orders.Replace(item.Key, item.Value);
            _state.Orders.Accepted();
            _state.RestoreBoundary(save);
        }
    }
}
