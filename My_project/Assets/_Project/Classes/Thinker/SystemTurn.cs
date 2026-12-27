using System;
using System.Collections.Generic;
using _Project.Scripts.Const;
using _Project.Scripts.Galaxy.Data;
using _Project.Scripts.Ships;
using _Project.Scripts.Simulation;
using _Project.Scripts.Simulation.Continuum;
using _Project.Scripts.Stations;

namespace _Project.Scripts.Thinker
{
    internal sealed class SystemTurn
    {
        public readonly List<TradeRequest> Trades = new();
        public readonly List<ContinuumTransit> Departures = new();
        public readonly List<TurnEvent> Events = new();

        public PlayerLocation Calculate(int number, StarSys system, TurnIndex index, Dictionary<int, ShipOrder> assigned,
            IReadOnlyDictionary<int, ShipOrder> manual, ShipTurnPlayback playback, PlayerLocation player = null)
        {
            Trades.Clear();
            Departures.Clear();
            Events.Clear();
            playback?.Clear();
            int turn = index.Source.Turn + 1;
            var state = system.State;
            var ships = index.PatrolOnly ? state.Ships : system.Residents();
            foreach (var ship in ships)
                ShipDecisions.Plan(ship, number, index, assigned, manual);

            if (!index.PatrolOnly) Combat.Resolve(state, turn, Events);
            foreach (var ship in state.Ships)
                if (ship.IsActive) Flight.Begin(ship);

            playback?.Record(state.Ships);
            if (state.Ships.Count != 0 || playback != null)
                for (int tick = 0; tick < SimulationConsts.LocalStepsPerTurn; tick++)
                {
                    foreach (var ship in state.Ships)
                        if (ship.IsActive) Flight.Step(ship, tick);
                    if (tick + 1 < SimulationConsts.LocalStepsPerTurn) playback?.Record(state.Ships);
                }

            // В проверке патруля расчёт заканчивается полётом. Доков и взаимодействий нет.
            if (index.PatrolOnly)
            {
                playback?.Record(state.Ships);
                return player;
            }

            // Меняем место корабля только после обхода. Только что прибывшие повторно не обрабатываются.
            var stations = system.Stations ?? Array.Empty<Station>();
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
                if (command.Type != ECommandType.Dock) continue;
                int id = command.Target;
                var station = Array.Find(stations, s => s.Uid.Id == id);
                var dock = station.Module<DockModuleState>();
                if (dock == null)
                {
                    command.Status = ECommandStatus.Failed;
                    command.Reason = "Нет дока";
                    continue;
                }
                state.Ships.RemoveAt(i);
                dock.DockedShips.Add(ship);
                dock.Occupied.Add(ship.Uid);
                ship.CurrentSpeed = 0;
                ship.Position = station.Position;
                command.Status = ECommandStatus.Success;
                Events.Add(new TurnEvent { Command = ECommandType.Dock, ShipId = ship.Uid.Id, TargetId = id, Time = 1 });
                if (command.BuyAfterDock)
                {
                    task.Step++;
                    command = new ShipCommand { Type = ECommandType.Buy, Target = id, Status = ECommandStatus.Running };
                }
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
                        dock.Occupied.Remove(ship.Uid);
                        dock.DockedShips.RemoveAt(i);
                        state.Ships.Add(ship);
                        task.Command.Status = ECommandStatus.Success;
                    }
                    else if (task.Command.Type == ECommandType.Buy || task.Command.Type == ECommandType.Unload)
                        Trades.Add(new TradeRequest(ship, turn));
                }
            }
            playback?.Record(state.Ships);
            Trades.Sort((a,b) => a.Priority != b.Priority ? a.Priority.CompareTo(b.Priority) : a.Ship.Uid.Id.CompareTo(b.Ship.Uid.Id));
            return player;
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
