using System;
using _Project.Scripts.Const;
using _Project.Scripts.Core;
using _Project.Scripts.Ships;
using _Project.Scripts.Thinker;
using UnityEngine;

namespace _Project.Scripts.Editor
{
    // Одно состояние A на границе хода. Ссылок на корабли из оборотных снимков здесь нет.
    internal sealed class PatrolTurnSample
    {
        private readonly (int id, Vector3 position, Quaternion rotation, float speed, ShipWarpState warp, ShipWork work)[] _ships;
        private readonly (int id, Vector3 position, Quaternion rotation)[][] _motion;
        private readonly int _turn;

        public PatrolTurnSample()
        {
            var state = GameBootstrap.GameState;
            _turn = state.CurrentTurnNumber;
            var ships = state.Galaxy[0].State.Ships;
            _motion = GameBootstrap.Instance.CaptureLocalMotion();
            if (state.ActiveLocalSystemIndex != 0 || ships.Count != SimulationConsts.ShipsPerSystem + 1 ||
                _motion == null || _motion.Length != SimulationConsts.LocalStepsPerTurn + 1)
                throw new InvalidOperationException($"Ход {_turn}. Неполная запись патруля A");

            int patrol = 0;
            _ships = new (int, Vector3, Quaternion, float, ShipWarpState, ShipWork)[ships.Count];
            for (int i = 0; i < ships.Count; i++)
            {
                var ship = ships[i];
                if (ship.Uid.Id == state.Current.Player.ShipId)
                {
                    if (ship.Work.Current.Command.Type != ECommandType.Hold || ship.Position != Vector3.zero)
                        throw new InvalidOperationException($"Ход {_turn}. Личный корабль не удерживает позицию");
                }
                else if (ship.Work.Patrolling && ship.Work.Current.Command.Type == ECommandType.Move) patrol++;
                else throw new InvalidOperationException($"Ход {_turn}. Корабль №{ship.Uid.Id} не патрулирует");
                _ships[i] = (ship.Uid.Id, ship.Position, ship.Rotation, ship.CurrentSpeed, ship.Warp, ship.Work);
            }

            if (patrol != SimulationConsts.ShipsPerSystem)
                throw new InvalidOperationException($"Ход {_turn}. Потерян личный корабль или изменился состав патруля");

            // На этом маршруте весь патруль остаётся в A. Пустые или устаревшие записи не пройдут.
            bool moved = false;
            foreach (var frame in _motion)
            {
                if (frame.Length != ships.Count) throw new InvalidOperationException($"Ход {_turn}. Потерян корабль в записи A");
                for (int i = 0; i < frame.Length; i++)
                {
                    if (frame[i].id != _ships[i].id)
                        throw new InvalidOperationException($"Ход {_turn}. Нарушен состав патруля в записи A");
                    moved |= !frame[i].position.Equals(_motion[0][i].position);
                }
            }
            if (!moved) throw new InvalidOperationException($"Ход {_turn}. Вся запись A неподвижна");
            for (int i = 0; i < ships.Count; i++)
                if (!_motion[_motion.Length - 1][i].Equals((_ships[i].id, _ships[i].position, _ships[i].rotation)))
                    throw new InvalidOperationException($"Ход {_turn}. Конец записи №{_ships[i].id} не совпадает со снимком");
        }

        // Equals сравнивает компоненты точно, в отличие от приближённого оператора Unity ==.
        public void Compare(PatrolTurnSample actual)
        {
            if (_turn != actual._turn) throw new InvalidOperationException($"Вместо хода {_turn} показан {actual._turn}");
            for (int i = 0; i < _ships.Length; i++)
            {
                if (!_ships[i].Equals(actual._ships[i]))
                    throw new InvalidOperationException($"Ход {_turn}. Различается состояние или задание №{_ships[i].id}");
                for (int step = 0; step < _motion.Length; step++)
                    if (!_motion[step][i].Equals(actual._motion[step][i]))
                        throw new InvalidOperationException($"Ход {_turn}, шаг {step}. Различается траектория №{_ships[i].id}");
            }
        }
    }
}
