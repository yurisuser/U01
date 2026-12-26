using System;
using System.Threading;
using _Project.Scripts.Core;
using _Project.Scripts.Galaxy.Data;
using _Project.Scripts.NPC.Fraction;
using _Project.Scripts.Ships;
using _Project.Scripts.Simulation;
using _Project.Scripts.Thinker;
using UnityEngine;

public static class ShipTravelAiVerification
{
    // Результат полёта сохраняется при смене видимой системы.
    public static int Run()
    {
        _Project.Scripts.Editor.TurnControllerVerification.Run();
        var owner = new Fraction(1, "pilot", 0, 0, null, EFractionTypes.Player, 300);
        // Скорость варпа 1 оставляет после торможения меньше единицы обратного пути к точной цели.
        var ship = new Ship(new UID(EntityType.Ship, 42), default, owner, EShipType.Transport,
            Vector3.zero, Quaternion.identity, 100, 1, 50, 5, true, 8, 1, "cargo", 100);
        ship.Work.Mission.Order = ShipOrder.Move(Vector3.up * 10);
        var source = new WorldSnapshot { Systems = new[] { new StarSys { State = new LocalSysRuntimeContext() } } };
        source.Systems[0].State.Ships.Add(ship);
        using var calculator = new TurnCalculation();
        var playback = new ShipTurnPlayback();
        bool warped = false;
        for (int turn = 0; turn < 100; turn++)
        {
            var next = new WorldSnapshot();
            calculator.PrepareTurn(source, next, turn % 2 == 0 ? 0 : -1, playback, null);
            calculator.CloseInput();
            if (!SpinWait.SpinUntil(calculator.TryCompleteTurn, TimeSpan.FromSeconds(10)))
                throw new TimeoutException("Переход между системами");
            var result = next.Systems[0].State.Ships[0];
            warped |= result.Warp.Phase == EShipWarpPhase.Warp;
            if (warped && result.Work.Mission.Command.Status == CommandStatus.Success &&
                result.Position == Vector3.up * 10 && result.CurrentSpeed == 0)
            {
                Debug.Log("TRAVEL_AI_CHECK_PASS");
                return 1;
            }
            source = next;
        }
        throw new InvalidOperationException("Потерян маршрут при смене карты");
    }
}
