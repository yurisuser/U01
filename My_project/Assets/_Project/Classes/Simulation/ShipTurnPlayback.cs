using System;
using System.Collections.Generic;
using _Project.Scripts.Const;
using _Project.Scripts.Ships;
using UnityEngine;

namespace _Project.Scripts.Simulation
{
    /// <summary>Траектории только показываемой системы. Списки используются повторно в каждом ходу.</summary>
    public sealed class ShipTurnPlayback
    {
        private List<(Ship source, Vector3 position, Quaternion rotation)> _poses = new();
        private int[] _ends = new int[SimulationConsts.LocalStepsPerTurn + 1];
        private Dictionary<Ship, (Ship previous, Ship current)> _views = new();
        private List<Ship> _previous = new();
        private List<Ship> _current = new();
        private int _count;
        private int _frame = -1;

        public IReadOnlyList<Ship> Previous => _previous;
        public IReadOnlyList<Ship> Current => _current;
        public float Interpolation { get; private set; }

        internal void Transfer(_Project.Scripts.Core.TurnArchive archive) =>
            archive.Playback(ref _count, _ends, _poses);

#if UNITY_EDITOR
        // Копируем значения до повторного использования буфера, не перемещая курсор показа.
        internal (int id, Vector3 position, Quaternion rotation)[][] CaptureMotion()
        {
            var frames = new (int, Vector3, Quaternion)[_count][];
            int start = 0;
            for (int step = 0; step < _count; step++)
            {
                frames[step] = new (int, Vector3, Quaternion)[_ends[step] - start];
                for (int i = start; i < _ends[step]; i++)
                {
                    var pose = _poses[i];
                    frames[step][i - start] = (pose.source.Uid.Id, pose.position, pose.rotation);
                }
                start = _ends[step];
            }
            return frames;
        }
#endif

        public void Clear()
        {
            _poses.Clear();
            _views.Clear();
            _previous.Clear();
            _current.Clear();
            _count = 0;
            _frame = -1;
        }

        // Для каждой точки пути достаточно позиции и поворота. Корабли могут появляться и исчезать.
        public void Record(List<Ship> ships)
        {
            foreach (var ship in ships)
                _poses.Add((ship, ship.Position, ship.Rotation));
            _ends[_count++] = _poses.Count;
        }

        internal void ReplaceLast(List<Ship> ships)
        {
            _count--;
            int start = _ends[_count - 1];
            _poses.RemoveRange(start, _poses.Count - start);
            Record(ships);
        }

        public void Seek(double progress)
        {
            if (_count == 0) return;
            double sample = progress * (_count - 1);
            int next = (int)Math.Ceiling(sample);
            int previous = Math.Max(0, next - 1);
            Interpolation = (float)(sample - previous);
            // У последнего шага два состава кораблей — до границы и на самой границе.
            bool beforeBoundary = next == _count - 1 && progress < 1d;
            int frame = beforeBoundary ? _count : next;
            if (_frame == frame) return;
            _frame = frame;
            ReadFrame(previous, _previous, false);
            ReadFrame(beforeBoundary ? previous : next, _current, true);
            if (!beforeBoundary) return;

            // Продолжаем интерполяцию тех, кто остаётся на сцене. Прибытия и уходы покажем на границе.
            for (int i = _ends[previous]; i < _ends[next]; i++)
            {
                var pose = _poses[i];
                if (!_views.TryGetValue(pose.source, out var pair)) continue;
                pair.current.Position = pose.position;
                pair.current.Rotation = pose.rotation;
            }
        }

        private void ReadFrame(int frame, List<Ship> destination, bool current)
        {
            destination.Clear();
            int first = frame == 0 ? 0 : _ends[frame - 1];
            for (int i = first; i < _ends[frame]; i++)
            {
                var pose = _poses[i];
                if (!_views.TryGetValue(pose.source, out var pair))
                {
                    // Две копии для отрисовки на корабль за ход. Координаты мира при показе не меняются.
                    pair = (pose.source.Clone(), pose.source.Clone());
                    _views.Add(pose.source, pair);
                }

                var view = current ? pair.current : pair.previous;
                view.Position = pose.position;
                view.Rotation = pose.rotation;
                destination.Add(view);
            }
        }
    }
}
