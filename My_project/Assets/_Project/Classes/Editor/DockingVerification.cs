using System;
using System.Collections.Generic;
using _Project.Scripts.Const;
using _Project.Scripts.Ships;
using _Project.Scripts.Simulation;
using _Project.Scripts.Simulation.Jump;
using _Project.Scripts.Stations;
using _Project.Scripts.Thinker;
using UnityEngine;
using static _Project.Scripts.Const.VerificationConsts;
using static _Project.Scripts.Editor.StationVerification;
using static _Project.Scripts.Editor.ThinkerVerification;

namespace _Project.Scripts.Editor
{
    internal static class DockingVerification
    {
        internal static void Run()
        {
            VerifyMissingDock();
            VerifyShelter(0);
            VerifyShelter(-1);
            VerifyRejectedEscape(gates: true);
            VerifyRejectedEscape(gates: false);
            VerifyRevision();
            VerifyReturnTrip();
            Debug.Log("DOCKING_VERIFICATION_PASS");
        }

        private static Ship Find(WorldSnapshot world, int id) => world.Systems[0].State.Ships.Find(s => s.Uid.Id == id);
        private static bool Fired(WorldSnapshot world, int id) =>
            world.Events.Exists(e => e.Command == ECommandType.Fire && e.ShipId == id);

        private static void Arm(Ship ship)
        {
            ship.Equipment.Init(1);
            ship.Equipment.W0.Weapon = new WeaponEntity { Damage = 1, Range = FarContact };
        }

        // Транспорт уже в радиусе стыковки. Два противника видят его и могут стрелять.
        private static WorldSnapshot UnderFire(bool escaping)
        {
            var world = World();
            var system = world.Systems[0];
            var transport = Find(world, PlayerShipId);
            Arm(transport);
            foreach (int id in new[] { GuardId, SecondGuardId })
            {
                var attacker = TestShip(id, system.Stations[0].Owner, EShipType.Fighter);
                attacker.Position = Vector3.right * NearContact;
                attacker.Work.Mission.Order = new ShipOrder { Type = EOrderType.Attack, TargetId = PlayerShipId };
                Arm(attacker);
                system.State.Ships.Add(attacker);
                if (escaping) transport.Threats[id] = world.Turn + ThinkerConsts.ThreatTurns;
            }
            if (escaping)
            {
                transport.Work.AttackedOn = world.Turn;
                transport.Work.AttackerId = GuardId;
            }
            return world;
        }

        private static void VerifyMissingDock()
        {
            var world = UnderFire(false);
            ref var port = ref world.Systems[0].Stations[0];
            port.Modules = Array.FindAll(port.Modules, module => module.Type != EStationModuleType.Dock);
            var result = Step(world, 0);
            var ship = Find(result, PlayerShipId);
            var command = ship.Work.Mission.Command;
            Check(command.Type == ECommandType.Dock && command.Status == ECommandStatus.Failed && command.Reason == "Нет дока",
                "При отсутствии дока ожидался отказ в стыковке");
            Check(Fired(result, GuardId) && Fired(result, SecondGuardId) && ship.Stats.Hp == Find(world, PlayerShipId).Stats.Hp - 2,
                "Неудачная попытка стыковки защитила от обстрела");
            Check(!result.Events.Exists(e => e.Command == ECommandType.Dock || e.Command == ECommandType.Buy) &&
                ship.Cargo.Used == 0, "После отказа в стыковке произошла сделка или появился вход в док");
        }

        private static List<Ship> Docked(WorldSnapshot world, int system = 0)
        {
            var modules = world.Systems[system].Stations[0].Modules;
            return ((DockModuleState)Array.Find(modules, m => m.Type == EStationModuleType.Dock).State).DockedShips;
        }

        private static void VerifyShelter(int local)
        {
            var world = UnderFire(true);
            // Два запроса к одному доку. В соседней системе разыскивается только первый транспорт.
            var free = Find(world, PlayerShipId);
            free.OutlawUntil[NeighborSystemId] = world.Turn + ThinkerConsts.OutlawTurns;
            var wanted = Transport(LocalOutlawId, world.Systems[0].Stations[0].Owner);
            wanted.Work.Mission.Order = free.Work.Mission.Order;
            wanted.OutlawUntil[HomeSystemId] = world.Turn + 1;
            var ships = world.Systems[0].State.Ships;
            ships.Add(wanted);
            if (local < 0) ships.Reverse();
            var result = Step(world, local);
            var dock = Docked(result);
            Check(dock.Count == 1 && dock[0].Uid.Id == PlayerShipId && dock[0].Threats.Count == 2 &&
                result.Events.FindAll(e => e.Command == ECommandType.Dock).Count == 1 &&
                !result.Events.Exists(e => e.Command == ECommandType.Fire), "Захват не остановил огонь обеих сторон или сбросил агро");
            var refused = Find(result, LocalOutlawId);
            Check(refused.Work.Mission.Command.Status == ECommandStatus.Failed && refused.Work.Mission.Command.Type == ECommandType.Dock &&
                refused.Cargo.Used == 0 && !result.Events.Exists(e => e.Command == ECommandType.Buy),
                "Своя станция приняла нарушителя в последний ход розыска");

            var saved = Reload(result);
            Check(Docked(saved)[0].OutlawUntil[NeighborSystemId] == free.OutlawUntil[NeighborSystemId] &&
                Find(saved, LocalOutlawId).OutlawUntil[HomeSystemId] == result.Turn, "Загрузка сдвинула сроки в доке или в космосе");
            var next = Step(saved, local, manual: new Dictionary<int, ShipOrder> { [LocalOutlawId] = wanted.Work.Mission.Order });
            Check(Docked(next).Exists(s => s.Uid.Id == LocalOutlawId && s.OutlawUntil.Count == 0) &&
                next.Events.Exists(e => e.ShipId == LocalOutlawId && e.Command == ECommandType.Dock),
                "На первом ходу после окончания розыска станция не приняла корабль");
        }

        private static void VerifyRejectedEscape(bool gates)
        {
            var world = UnderFire(true);
            var target = Find(world, PlayerShipId);
            target.OutlawUntil[HomeSystemId] = world.Turn + 1;
            target.OutlawUntil[NeighborSystemId] = world.Turn + ThinkerConsts.OutlawTurns;
            if (!gates) world.Systems[0].links = Array.Empty<int>();
            var result = Step(world, 0);
            var ship = Find(result, PlayerShipId);
            Check(ship.Work.Escape.Command.Status == ECommandStatus.Failed && Docked(result).Count == 0 &&
                Fired(result, GuardId) && Fired(result, SecondGuardId) && Fired(result, PlayerShipId),
                "При отказе в укрытии пропали выстрелы или возникла защита");
            Check(ship.OutlawUntil[HomeSystemId] == result.Turn + ThinkerConsts.OutlawTurns &&
                ship.OutlawUntil[NeighborSystemId] == target.OutlawUntil[NeighborSystemId] &&
                target.OutlawUntil[HomeSystemId] == result.Turn, "Выстрел изменил чужой срок или исходный снимок");
            var saved = Reload(result);
            var restored = Find(saved, PlayerShipId);
            Check(restored.OutlawUntil.Count == 2 && restored.OutlawUntil[HomeSystemId] == ship.OutlawUntil[HomeSystemId] &&
                restored.OutlawUntil[NeighborSystemId] == ship.OutlawUntil[NeighborSystemId], "Не восстановлены два местных срока");
            var next = Step(saved, 0);
            var work = Find(next, PlayerShipId).Work;
            Check(work.Escaping && work.Escape.Order.TargetId == 0 && work.Escape.Order.TargetSystem == (gates ? 1 : -1) &&
                work.Mission.Order.Type == EOrderType.Deliver, "После отказа забыта доставка или повторно выбрана станция");

            target.Stats.Hp = 1;
            var lethal = Step(world, -1);
            Check(Find(lethal, PlayerShipId) == null && Docked(lethal).Count == 0 &&
                !lethal.Events.Exists(e => e.Command == ECommandType.Dock), "Погибший после отказа попал в док");
        }

        private static void VerifyRevision()
        {
            var world = UnderFire(false);
            var result = new WorldSnapshot();
            using var calc = new TurnCalculation();
            calc.PrepareTurn(world, result, 0, new ShipTurnPlayback(), null);
            Finish(calc);
            Check(Docked(result).Count == 1 && !Fired(result, GuardId), "Нет защиты при торговой стыковке");
            Check(result.Events.Exists(e => e.Command == ECommandType.Buy),
                $"При первой стыковке не состоялась покупка. {Docked(result)[0].Work.Mission.Command.Reason}");
            calc.Revise(new Dictionary<int, ShipOrder> { [PlayerShipId] = new ShipOrder { Type = EOrderType.Hold } });
            Finish(calc);
            Check(Docked(result).Count == 0 && Fired(result, GuardId) && Fired(result, SecondGuardId) &&
                Find(result, GuardId).OutlawUntil.ContainsKey(HomeSystemId), "Пересчёт оставил защиту отменённой стыковки");
            calc.Revise(null);
            Finish(calc);
            Check(Docked(result).Count == 1 && Find(result, GuardId).OutlawUntil.Count == 0, "Пересчёт сохранил розыск");
            Check(result.Events.FindAll(e => e.Command == ECommandType.Buy).Count == 1,
                $"При пересчёте ожидалась одна покупка. {Docked(result)[0].Work.Mission.Command.Reason}");
        }

        // У обеих систем один владелец, ID звёзд отличаются от индексов в массиве.
        private static void VerifyReturnTrip()
        {
            var world = World();
            Check(JumpPoint.TryCreate(world.Systems, 0, 1, out var from), "Нет ворот в соседнюю систему");
            Check(JumpPoint.TryCreate(world.Systems, 1, 0, out var to), "Нет обратных ворот");
            var ship = Find(world, PlayerShipId);
            int until = world.Turn + ThinkerConsts.OutlawTurns;
            ship.OutlawUntil[HomeSystemId] = until;
            ship.Position = world.Systems[0].Stations[0].Position = from.Center;
            world.Systems[1].Stations[0].Position = to.Center;
            var home = ship.Work.Mission.Order;
            ship.Work.Mission.Order = new ShipOrder { Type = EOrderType.Jump, TargetSystem = 1 };
            world = Reload(Step(world, 0));
            Check(world.Transit.Count == 1 && world.Transit[0].Ship.OutlawUntil[HomeSystemId] == until,
                "Загрузка в Континууме потеряла розыск");
            for (int i = 0; i < ContinuumConsts.JumpDurationTurns; i++) world = Step(world, -1);
            var visit = ShipOrder.Deliver(3, home.DestinationId, home.Goods, home.Amount);
            world = Step(world, 1, manual: new Dictionary<int, ShipOrder> { [PlayerShipId] = visit });
            Check(Docked(world, 1).Count == 1 && Docked(world, 1)[0].OutlawUntil[HomeSystemId] == until,
                "Розыск распространился на соседнюю систему или исчез после перелёта");

            var back = new ShipOrder { Type = EOrderType.Jump, TargetSystem = 0 };
            world = Step(world, 1, manual: new Dictionary<int, ShipOrder> { [PlayerShipId] = back });
            for (int i = 0; i <= ContinuumConsts.JumpDurationTurns; i++) world = Step(world, -1);
            world = Step(world, 0, manual: new Dictionary<int, ShipOrder> { [PlayerShipId] = home });
            Check(world.Turn <= until && Find(world, PlayerShipId).Work.Mission.Command.Status == ECommandStatus.Failed &&
                Find(world, PlayerShipId).Work.Mission.Command.Type == ECommandType.Dock && Docked(world).Count == 0,
                "Возвращение до истечения срока дало доступ к доку");
        }
    }
}
