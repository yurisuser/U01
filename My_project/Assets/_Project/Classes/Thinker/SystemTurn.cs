using System;
using System.Collections.Generic;
using _Project.Scripts.Const;
using _Project.Scripts.Galaxy.Data;
using _Project.Scripts.Ships;
using _Project.Scripts.Simulation;
using _Project.Scripts.Simulation.Continuum;
using _Project.Scripts.Stations;
using UnityEngine;

namespace _Project.Scripts.Thinker
{
    internal sealed class SystemTurn
    {
        public readonly List<TradeRequest> Trades = new();
        public readonly List<ContinuumTransit> Departures = new();
        public readonly List<TurnEvent> Events = new();
        private List<int> _unseen;
        private Dictionary<Ship, (DockModuleState dock, Vector3 position)> _admitted;

        public PlayerLocation Calculate(int number, StarSys system, TurnIndex index, Dictionary<int, ShipOrder> assigned,
            IReadOnlyDictionary<int, ShipOrder> manual, ShipTurnPlayback playback, PlayerLocation player = null)
        {
            Trades.Clear();
            Departures.Clear();
            Events.Clear();
            _admitted?.Clear(); // При пересчёте прежние подтверждения недействительны.
            playback?.Clear();
            int turn = index.Source.Turn + 1;
            var state = system.State;
            var stations = system.Stations ?? Array.Empty<Station>();
            var ships = index.PatrolOnly ? state.Ships : system.Residents();
            foreach (var ship in ships)
            {
                bool inWarp = ship.Warp.Phase == EShipWarpPhase.Warp;
                ShipDecisions.Plan(ship, number, index, assigned, manual);
                // Выход в метрику происходит до боя и возможной зарядки следующего варпа.
                if (inWarp && !index.PatrolOnly && ship.Warp.Phase == EShipWarpPhase.Metric &&
                    ship.IsActive && ship.Owner?.FractionType == EFractionTypes.Player)
                    stations.DiscoverInRange(ship.Position);
            }

            if (!index.PatrolOnly)
            {
                ConfirmDocking(system, stations, turn);
                Combat.Resolve(system, turn, _admitted?.Keys, Events);
            }
            bool hasObserver = false;
            foreach (var ship in state.Ships)
            {
                if (!ship.IsActive) continue;
                Flight.Begin(ship);
                if (ship.Owner?.FractionType == EFractionTypes.Player && ship.Warp.Phase == EShipWarpPhase.Metric)
                    hasObserver = true;
            }

            // Список общий для кораблей этой системы. В известных системах радар не перебирает станции на каждом шаге.
            _unseen?.Clear();
            if (hasObserver && !index.PatrolOnly)
                for (int i = 0; i < stations.Length; i++)
                    if (!stations[i].KnownToPlayer) (_unseen ??= new()).Add(i);

            playback?.Record(state.Ships);
            if (state.Ships.Count != 0 || playback != null)
                for (int tick = 0; tick < SimulationConsts.LocalStepsPerTurn; tick++)
                {
                    foreach (var ship in state.Ships)
                    {
                        if (!ship.IsActive) continue;
                        var start = ship.Position;
                        Flight.Step(ship, tick);
                        if (_unseen?.Count > 0 && ship.Owner?.FractionType == EFractionTypes.Player &&
                            ship.Warp.Phase == EShipWarpPhase.Metric)
                            ObservePassage(stations, start, ship.Position);
                    }
                    if (tick + 1 < SimulationConsts.LocalStepsPerTurn) playback?.Record(state.Ships);
                }

            // В проверке патруля расчёт заканчивается полётом. Доков и взаимодействий нет.
            if (index.PatrolOnly)
            {
                playback?.Record(state.Ships);
                return player;
            }

            // Меняем место корабля только после обхода. Только что прибывшие повторно не обрабатываются.
            for (int i = state.Ships.Count - 1; i >= 0; i--)
            {
                var ship = state.Ships[i];
                if (!ship.IsActive)
                {
                    if (player?.Aboard(ship) == true) player = player.WithoutShip();
                    state.Ships.RemoveAt(i);
                    continue;
                }
                ref var task = ref (ship.Work.Escaping ? ref ship.Work.Escape : ref ship.Work.Mission);
                ref var command = ref task.Command;
                if (task.Order.Type == EOrderType.Investigate && command.Type == ECommandType.Move)
                    CheckDistressPoint(ship, state);
                if (command.Type == ECommandType.Jump)
                {
                    if (player?.Aboard(ship) == true) player = player.MoveTo(-1);
                    Departures.Add(ContinuumTransit.Create(ship, number, command.Target, ContinuumConsts.JumpDurationTurns));
                    state.Ships.RemoveAt(i);
                    continue;
                }
                // Переносим только по подтверждению, в тот док, который уже захватил корабль.
                if (command.Type != ECommandType.Dock || _admitted == null || !_admitted.TryGetValue(ship, out var accepted)) continue;
                state.Ships.RemoveAt(i);
                accepted.dock.DockedShips.Add(ship);
                if (ship.Owner?.FractionType == EFractionTypes.Player)
                    stations.DiscoverInRange(accepted.position);
                ship.CurrentSpeed = 0;
                ship.Position = accepted.position;
                command.Status = ECommandStatus.Success;
                Events.Add(new TurnEvent { Command = ECommandType.Dock, ShipId = ship.Uid.Id, TargetId = command.Target, Time = 1 });
                RouteProgram.ContinueAfterDock(ref task);
            }

            foreach (var station in stations)
            {
                var dock = station.Module<DockModuleState>();
                if (dock == null) continue;
                for (int i = dock.DockedShips.Count - 1; i >= 0; i--)
                {
                    var ship = dock.DockedShips[i];
                    ref var task = ref (ship.Work.Escaping ? ref ship.Work.Escape : ref ship.Work.Mission);
                    if (task.Command.Type == ECommandType.Undock)
                    {
                        dock.DockedShips.RemoveAt(i);
                        state.Ships.Add(ship);
                        task.Command.Status = ECommandStatus.Success;
                    }
                    else if (task.Command.Type == ECommandType.Buy || task.Command.Type == ECommandType.Unload ||
                        task.Command.Type == ECommandType.Sell)
                        Trades.Add(new TradeRequest(ship, turn));
                }
            }
            playback?.Record(state.Ships);
            Trades.Sort((a,b) => a.Priority != b.Priority ? a.Priority.CompareTo(b.Priority) : a.Ship.Uid.Id.CompareTo(b.Ship.Uid.Id));
            return player;
        }

        // Проверяем весь метрический отрезок, даже когда оба его конца за пределами радара.
        private void ObservePassage(Station[] stations, Vector3 start, Vector3 end)
        {
            var delta = end - start;
            float lengthSquared = delta.sqrMagnitude;
            for (int i = _unseen.Count - 1; i >= 0; i--)
            {
                ref var station = ref stations[_unseen[i]];
                float t = lengthSquared > 0 ? Mathf.Clamp01(Vector3.Dot(station.Position - start, delta) / lengthSquared) : 0;
                if (!station.InRadarRange(start + delta * t)) continue;
                station.KnownToPlayer = true;
                _unseen.RemoveAt(i);
            }
        }

        // Укрытие и торговый рейс используют один допуск. Доступ к рынку проверит сама сделка.
        private void ConfirmDocking(in StarSys system, Station[] stations, int turn)
        {
            foreach (var ship in system.State.Ships)
            {
                ref var task = ref (ship.Work.Escaping ? ref ship.Work.Escape : ref ship.Work.Mission);
                ref var command = ref task.Command;
                if (!ship.IsActive || command.Type != ECommandType.Dock || command.Status != ECommandStatus.Running) continue;
                var station = DockTarget(stations, command.Target);
                var dock = station.Module<DockModuleState>();
                if (dock == null || LocalLaw.IsOutlaw(ship, system, turn))
                {
                    command.Status = ECommandStatus.Failed;
                    command.Reason = dock == null ? "Нет дока" : "Корабль вне закона в этой системе";
                    continue;
                }
                (_admitted ??= new()).Add(ship, (dock, station.Position));
            }
        }

        // TurnIndex ссылается на N. Корабль переносится в рабочий снимок N+1.
        private static Station DockTarget(Station[] stations, int id)
        {
            foreach (var station in stations)
                if (station.Uid.Id == id) return station;
            return default;
        }

        private static void CheckDistressPoint(Ship ship, LocalSysRuntimeContext state)
        {
            ref var task = ref ship.Work.Mission;
            float radius = ThinkerConsts.DistressVisitRadius;
            if ((ship.Position - task.Order.Point).sqrMagnitude > radius * radius) return;
            task.Command.Status = ECommandStatus.Success;
            for (int i = 0; i < state.Signals.Count; i++)
            {
                var signal = state.Signals[i];
                if (signal.VictimId != task.Order.TargetId) continue;
                if ((ship.Position - signal.Point).sqrMagnitude <= radius * radius)
                    state.Signals.RemoveAt(i);
                else
                {
                    task.Order.Point = signal.Point; // Сначала проверили исходную точку вызова.
                    task.Command.Status = ECommandStatus.Running;
                }
                return;
            }
        }
    }
}
