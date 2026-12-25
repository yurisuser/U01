using System;
using System.Collections.Generic;
using System.Threading;
using _Project.Items;
using _Project.Scripts.Core;
using _Project.Scripts.Galaxy.Data;
using _Project.Scripts.NPC.Fraction;
using _Project.Scripts.Ships;
using _Project.Scripts.Simulation;
using _Project.Scripts.Simulation.Jump;
using _Project.Scripts.Stations;
using _Project.Scripts.Thinker;
using UnityEditor;
using UnityEngine;

namespace _Project.Scripts.Editor
{
    public static class ThinkerVerification
    {
        private static readonly ItemKey Goods = new(ItemType.Item, 1);

        [MenuItem("Tools/Tests/Verify Thinker")]
        public static void Run()
        {
            VerifyTrip(0);
            VerifyTrip(-1);
            VerifyShortage();
            VerifyRecalculation();
            VerifyJump();
            VerifyLimit();
            Debug.Log("THINKER_VERIFICATION_PASS");
        }

        private static void Check(bool success, string reason)
        {
            if (!success) throw new InvalidOperationException(reason);
        }

        private static Ship Transport(int id, Fraction owner)
        {
            return new Ship(new UID(EntityType.Ship, id), default, owner, EShipType.Transport, Vector3.zero,
                Quaternion.identity, 100, 0, 1000, 6, true, 100, 1, "transport", 100);
        }

        private static Station Port(int id, Fraction owner, int amount)
        {
            var storage = new StorageModuleState();
            storage.Cargo.Add(Goods, amount);
            var trade = new TradeModuleState();
            trade.OrdersSell.Add(Goods, new OrderSell { Key = Goods, Amount = amount, Price = 2 });
            return new Station
            {
                Uid = new UID(EntityType.Station, id), Owner = owner,
                Modules = new[]
                {
                    new StationModule { Type = EStationModuleType.Storage, State = storage },
                    new StationModule { Type = EStationModuleType.Trade, State = trade },
                    new StationModule { Type = EStationModuleType.Dock, State = new DockModuleState(),
                        Data = new DockModuleData { DockingRange = 0.1f } }
                }
            };
        }

        internal static WorldSnapshot World(int stock = 100)
        {
            var player = new Fraction(1, "player", 0, 0, null, EFractionTypes.Player, 300);
            var npc = new Fraction(2, "seller", 0, 0, null, EFractionTypes.Regular, 0);
            var a = Port(1, npc, stock);
            var b = Port(2, player, 0);
            b.Position = Vector3.up;
            var ship = Transport(42, player);
            ship.Work.Mission.Order = ShipOrder.Deliver(1, 2, Goods, 100);
            var system = new StarSys { OwnerFrac = player, State = new LocalSysRuntimeContext(),
                Stations = new[] { a, b }, links = new[] { 1 }, PlanetSysArr = new[]
                {
                    new PlanetSys { Moons = new[] { new Moon { ResourceDeposits = new ResourceDeposit[1] } } }
                } };
            system.State.Ships.Add(ship);
            var second = new StarSys { OwnerFrac = player, State = new LocalSysRuntimeContext(),
                Stations = new[] { Port(3, npc, 100) }, GalaxyPosition = Vector3.right, links = new[] { 0 } };
            return new WorldSnapshot { Turn = 17, Systems = new[] { system, second } };
        }

        private static DockModuleState Dock(WorldSnapshot world, int station, int system = 0) =>
            (DockModuleState)world.Systems[system].Stations[station].Modules[2].State;

        private static void Finish(TurnCalculation calc)
        {
            calc.CloseInput();
            Check(SpinWait.SpinUntil(calc.TryCompleteTurn, TimeSpan.FromSeconds(10)), "Расчёт не завершён");
            Check(calc.TryCompleteTurn(), "Результат не удержан");
        }

        private static WorldSnapshot Step(WorldSnapshot source, int local, WorldSnapshot buffer = null)
        {
            var target = buffer ?? new WorldSnapshot();
            using var calc = new TurnCalculation();
            calc.PrepareTurn(source, target, local, new ShipTurnPlayback(), null);
            Finish(calc);
            return target;
        }

        private static void VerifyTrip(int local)
        {
            var start = World();
            var purchased = Step(start, local);
            Check(purchased.Systems[0].OwnerFrac.Money == 100 && Dock(purchased, 0).DockedShips[0].Cargo.Used == 100,
                "Стыковка и точная покупка должны пройти в 18");
            Check(start.Systems[0].OwnerFrac.Money == 300 && start.Systems[0].Stations[0].Cargo.Used == 100 &&
                start.Systems[0].State.Ships[0].Cargo.Used == 0, "Изменён принятый снимок");
            Check(!ReferenceEquals(start.Systems[0].PlanetSysArr[0].Moons[0].ResourceDeposits,
                purchased.Systems[0].PlanetSysArr[0].Moons[0].ResourceDeposits), "Общие недра луны");
            var flight = Step(purchased, local);
            var pirate = Transport(90, flight.Systems[0].Stations[0].Owner);
            pirate.Work.Behavior = ShipBehavior.Pirate;
            pirate.Work.Mission.Order = new ShipOrder { Type = OrderType.Attack, TargetId = 42 };
            pirate.Equipment.Init(1);
            pirate.Equipment.W0.Weapon = new WeaponEntity { Damage = 10, Range = 5 };
            flight.Systems[0].State.Ships.Add(pirate);
            var patrol = Transport(91, flight.Systems[0].OwnerFrac);
            patrol.Work.Behavior = ShipBehavior.Guard;
            flight.Systems[0].State.Ships.Add(patrol);
            var attack = Step(flight, local, start);
            var victim = attack.Systems[0].State.Ships[0];
            Check(attack.Turn == 20 && victim.Stats.Hp == 90 && !victim.Work.Escaping &&
                victim.Position == Vector3.up && attack.Systems[0].State.Signals.Count == 1, "Атака в 20");
            var refuge = Step(attack, local, purchased);
            Check(Dock(refuge, 1).DockedShips[0].Work.Escaping, "Спасение в доке B в 21");
            Check(refuge.Systems[0].State.Ships.Find(s => s.Uid.Id == 91).Work.Mission.Order.Type == OrderType.Investigate,
                "Патруль не принял вызов");
            Check(Dock(refuge, 1).DockedShips[0].Stats.Hp == 90, "Урон во время стыковки");
            VerifySave(refuge, local);
            var unload = Step(refuge, local, flight);
            Check(unload.Systems[0].Stations[1].Cargo.Used == 100 && Dock(unload, 1).DockedShips[0].Cargo.Used == 0,
                "Разгрузка в 22");
            var final = Step(unload, local, attack);
            Check(Dock(final, 1).DockedShips[0].Work.CompletedOn == 23 &&
                final.Systems[0].Stations[1].Cargo.Used == 100, "Одно завершение в 23");
        }

        private static void VerifySave(WorldSnapshot refuge, int local)
        {
            using var calc = new TurnCalculation();
            var state = new Core.GameState.GameStateService();
            var turns = new TurnController(state, calc, 1, refuge);
            if (local >= 0)
            {
                state.SelectSystemByIndex(local);
                state.ActivateLocalFromSelectedSystem();
            }
            Check(SpinWait.SpinUntil(() => { turns.Tick(0); return turns.CanSave; }, TimeSpan.FromSeconds(10)),
                "Нет готового 22");
            state.InputFormOpen = true;
            Check(!turns.CanSave && !turns.RequestSave("blocked"), "Открытая форма не закрыла сохранение");
            state.InputFormOpen = false;
            using var stream = new System.IO.MemoryStream();
            turns.Save(stream);
            stream.Position = 0;
            var restored = new Core.GameState.GameStateService();
            using var other = new TurnCalculation();
            var loaded = new TurnController(restored, other, 1);
            loaded.Load(stream);
            Check(restored.CurrentTurnNumber == 21 && Dock(restored.Current, 1).DockedShips[0].Work.Escaping,
                "Не восстановлена граница 21");
            restored.SetRequestedRunMode(Core.GameState.ERunMode.Step);
            loaded.Tick(0);
            Check(restored.CurrentTurnNumber == 22 && restored.Galaxy[0].Stations[1].Cargo.Used == 100 &&
                restored.Current.Events.FindAll(e => e.Command == CommandType.Unload).Count == 1 &&
                restored.Current.Events.TrueForAll(e => e.Command != CommandType.Dock) &&
                restored.Galaxy[0].OwnerFrac == Dock(restored.Current, 1).DockedShips[0].Owner &&
                restored.Galaxy[0].OwnerFrac.Money == 100, "Неверная сделка после загрузки");
            loaded.Tick(1);
            Check(SpinWait.SpinUntil(() => { loaded.Tick(0); return loaded.CanSave; }, TimeSpan.FromSeconds(10)),
                "Нет готового 23");
            restored.SetRequestedRunMode(Core.GameState.ERunMode.Step);
            loaded.Tick(0);
            Check(Dock(restored.Current, 1).DockedShips[0].Work.CompletedOn == 23 &&
                restored.Galaxy[0].Stations[1].Cargo.Used == 100, "Повторная разгрузка");
        }

        private static void VerifyShortage()
        {
            var next = Step(World(60), 0);
            var ship = Dock(next, 0).DockedShips[0];
            Check(ship.Work.Mission.Command.Status == CommandStatus.Failed && ship.Work.Mission.Command.Available == 60 &&
                ship.Owner.Money == 300 && ship.Cargo.Used == 0 && next.Systems[0].Stations[0].Cargo.Used == 60,
                "Частичная покупка при нехватке товара");
            Check(Dock(Step(next, 0), 0).DockedShips[0].Work.Failure != null, "Потеряна причина отказа");
        }

        private static void VerifyRecalculation()
        {
            var source = World();
            var second = Transport(43, source.Systems[0].OwnerFrac);
            second.Work.Mission.Order = ShipOrder.Deliver(3, 2, Goods, 100);
            source.Systems[1].State.Ships.Add(second);
            var next = new WorldSnapshot();
            using var calc = new TurnCalculation();
            calc.PrepareTurn(source, next, 0, new ShipTurnPlayback(), null);
            Finish(calc);
            var remote = Dock(next, 0, 1).DockedShips[0];
            Check(Dock(next, 0).DockedShips[0].Cargo.Used == 100 && remote.Cargo.Used == 0, "Приоритет по снимку");
            calc.Revise(new Dictionary<int, ShipOrder> { [42] = new ShipOrder { Type = OrderType.Hold } });
            Finish(calc);
            Check(remote == Dock(next, 0, 1).DockedShips[0] && remote.Cargo.Used == 100 &&
                remote.Owner.Money == 100 && next.Systems[0].Stations[0].Cargo.Used == 100 &&
                next.Systems[0].State.Ships[0].Cargo.Used == 0, "Пересчёт общего счёта");
        }

        private static void VerifyJump()
        {
            var start = World();
            var ship = start.Systems[0].State.Ships[0];
            Check(JumpPoint.TryCreate(start.Systems, 0, 1, out var gate), "Нет ворот");
            ship.Position = gate.Center;
            ship.Work.Mission.Order = new ShipOrder { Type = OrderType.Jump, TargetSystem = 1 };
            var transit = Step(start, 0);
            Check(transit.Transit.Count == 1 && transit.Systems[0].State.Ships.Count == 0, "Двойная отправка");
            for (int day = 0; day < Const.ContinuumConsts.JumpDurationTurns; day++) transit = Step(transit, 1);
            Check(transit.Transit.Count == 0 && transit.Systems[1].State.Ships.Count == 1 &&
                transit.Systems[1].State.Ships[0].Work.Current.Command.Status == CommandStatus.Success, "Прибытие");
        }

        private static void VerifyLimit()
        {
            int count = 0;
            while (count < 200) RouteProgram.Enter(ref count, 42, 1);
            try { RouteProgram.Enter(ref count, 42, 1); }
            catch (InvalidOperationException) { return; }
            throw new InvalidOperationException("Пропущен блок 201");
        }
    }
}
