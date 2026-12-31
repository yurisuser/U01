using System.Collections.Generic;
using _Project.Scripts.Const;
using _Project.Scripts.Core;
using _Project.Scripts.Galaxy.Data;
using _Project.Scripts.NPC.Fraction;
using _Project.Scripts.Ships;
using _Project.Scripts.Simulation;
using _Project.Scripts.Thinker;
using UnityEngine;
using static _Project.Scripts.Const.VerificationConsts;
using static _Project.Scripts.Editor.StationVerification;
using static _Project.Scripts.Editor.ThinkerVerification;

namespace _Project.Scripts.Editor
{
    // Проверяем фактический огонь в полном расчёте, включая повторную подготовку того же хода.
    internal static class GuardCombatVerification
    {
        internal static void Run()
        {
            VerifyExpiry();
            VerifyResistance();
            VerifyReturnFire();
            VerifyContact();
            VerifyOtherAttacker();
            VerifyLaw();
            VerifyForeignStatus();
            Debug.Log("GUARD_COMBAT_PASS");
        }

        private static Ship Fighter(int id, Fraction owner)
        {
            var ship = TestShip(id, owner, EShipType.Fighter);
            ship.Equipment.Init(1);
            ship.Equipment.W0.Weapon = new WeaponEntity { Damage = 1, Range = FarContact };
            return ship;
        }

        // Начинаем за два хода до конца розыска. У цели нет орудия для ответа.
        private static WorldSnapshot Encounter()
        {
            var owner = new Fraction(PlayerOwnerId, "local");
            var system = new StarSys { Uid = new UID(EEntityType.Star, HomeSystemId), OwnerFrac = owner, State = new LocalSysRuntimeContext() };
            var guard = Fighter(GuardId, owner);
            guard.Work.Behavior = EShipBehavior.Guard;
            var target = TestShip(LocalOutlawId, new Fraction(SellerOwnerId, "visitor"), EShipType.Fighter);
            target.Position = Vector3.right * NearContact;
            target.OutlawUntil[HomeSystemId] = ThinkerConsts.OutlawTurns;
            system.State.Ships.AddRange(new[] { guard, target });
            return new WorldSnapshot { Systems = new[] { system }, Turn = ThinkerConsts.OutlawTurns - 2 };
        }

        private static Ship Find(WorldSnapshot world, int id) => world.Systems[0].State.Ships.Find(s => s.Uid.Id == id);

        private static bool Fired(WorldSnapshot world, int source, int target) =>
            world.Events.Exists(e => e.Command == ECommandType.Fire && e.ShipId == source && e.TargetId == target);

        private static (int, ShipOrder) Attack(int source, int target) =>
            (source, new ShipOrder { Type = EOrderType.Attack, TargetId = target });

        private static void VerifyExpiry()
        {
            var chase = Step(Encounter(), 0);
            var last = new WorldSnapshot();
            using var calc = new TurnCalculation();
            calc.PrepareTurn(chase, last, 0, new ShipTurnPlayback());
            Finish(calc);
            Check(Fired(last, GuardId, LocalOutlawId), "Патруль не стрелял в последний ход розыска");
            CheckCancelled(last);

            // Прямой приказ на ту же цель переживает границу срока без повторного ввода.
            WithOrder(calc, chase, last, 0, Attack(GuardId, LocalOutlawId));
            Check(Fired(Step(StationVerification.Reload(last), -1), GuardId, LocalOutlawId),
                "Срок розыска отменил прямой приказ");
            calc.PrepareTurn(chase, last, 0, new ShipTurnPlayback());
            Finish(calc);
            CheckCancelled(StationVerification.Reload(last));
        }

        private static void CheckCancelled(WorldSnapshot last)
        {
            var next = Step(last, 0);
            var work = Find(next, GuardId).Work;
            Check(!Fired(next, GuardId, LocalOutlawId) && Find(next, LocalOutlawId).Stats.Hp == Find(last, LocalOutlawId).Stats.Hp,
                "Патруль продолжил стрелять по цели без розыска и сопротивления");
            Check(work.Mission.Order.Type == EOrderType.Move && work.CompletedOn == 0 && work.Failure == null &&
                work.RetryAt == 0, "Отмена погони записала результат или задержала выбор работы");
        }

        private static WorldSnapshot Armed()
        {
            var source = Encounter();
            var target = Find(source, LocalOutlawId);
            target.Equipment.Init(1);
            target.Equipment.W0.Weapon = new WeaponEntity { Damage = 1, Range = FarContact };
            target.Work.Mission.Order = new ShipOrder { Type = EOrderType.Attack, TargetId = GuardId };
            return source;
        }

        private static void VerifyResistance()
        {
            var source = Armed();
            var second = Fighter(SecondGuardId, source.Systems[0].OwnerFrac);
            second.Work.Behavior = EShipBehavior.Guard;
            source.Systems[0].State.Ships.Add(second);
            var first = Step(source, 0);
            var reply = Step(first, -1, manual: Attack(LocalOutlawId, GuardId));
            int until = reply.Turn + ThinkerConsts.OutlawTurns;
            Check(Find(first, LocalOutlawId).OutlawUntil[HomeSystemId] == first.Turn + ThinkerConsts.OutlawTurns &&
                Find(reply, LocalOutlawId).OutlawUntil[HomeSystemId] == until &&
                Find(reply, GuardId).Threats[LocalOutlawId] == reply.Turn + ThinkerConsts.ThreatTurns &&
                !Find(reply, SecondGuardId).Threats.ContainsKey(LocalOutlawId), "Повторный выстрел неверно обновил сроки");

            // Обе атаки идут непрерывно до конца розыска, но только один патруль был обстрелян.
            var world = StationVerification.Reload(reply);
            Find(world, LocalOutlawId).Equipment.W0.Weapon = default;
            while (world.Turn < until)
            {
                world = Step(world, -1);
                Check(Fired(world, GuardId, LocalOutlawId) && Fired(world, SecondGuardId, LocalOutlawId),
                    "Патруль прервал бой при действующем розыске");
            }
            var next = Step(StationVerification.Reload(world), 0);
            var guard = Find(next, GuardId);
            Check(guard.Threats.Count == 0 && Fired(next, GuardId, LocalOutlawId) &&
                !Fired(next, SecondGuardId, LocalOutlawId) && guard.OutlawUntil.Count == 0 &&
                next.Systems[0].State.Signals.Count == 0, "Право завершить бой потеряно, передано соседу или сочтено нарушением");

            // После замены приказа прежнего разрешения нет даже у того же патрульного.
            var manual = Step(world, 0, manual: Attack(GuardId, LocalOutlawId));
            Check(Fired(manual, GuardId, LocalOutlawId) && Find(manual, GuardId).OutlawUntil[HomeSystemId] > manual.Turn,
                "Новый приказ унаследовал право прежней погони");
            // Прежний бой прерван. После снятия ожидания нужны действующие основания для огня.
            ShipDecisions.TryEdit(Find(world, GuardId), world.Turn, EOrderEdit.Add, new ShipOrder { Type = EOrderType.Hold });
            var interrupted = Step(world, 0);
            ShipDecisions.TryEdit(Find(interrupted, GuardId), interrupted.Turn, EOrderEdit.Remove, default);
            Check(!Fired(Step(interrupted, -1), GuardId, LocalOutlawId), "После прерывания вернулось право прежней погони");

            Find(next, LocalOutlawId).Stats.Hp = 1;
            var kill = Step(next, 0);
            Check(Find(kill, LocalOutlawId) == null && Find(kill, GuardId).Work.Mission.Command.Status == ECommandStatus.Success,
                "Уничтожение цели не завершило атаку");
            var done = Step(kill, 0);
            Check(Find(done, GuardId).Work.CompletedOn == done.Turn, "Не учтено успешное завершение атаки");
        }

        private static void VerifyReturnFire()
        {
            // Пересчёт отменяет выставленный на этот ход огонь вместе с его последствиями.
            var source = Armed();
            var target = new WorldSnapshot();
            using var calc = new TurnCalculation();
            calc.PrepareTurn(source, target, 0, new ShipTurnPlayback());
            Finish(calc);
            Check(Find(target, GuardId).Work.Mission.ArmedResistance, "Не учтён незаконный ответ");
            WithOrder(calc, source, target, 0, (LocalOutlawId, new ShipOrder { Type = EOrderType.Hold }));
            Check(!Find(target, GuardId).Work.Mission.ArmedResistance && !Fired(target, LocalOutlawId, GuardId) &&
                Find(target, LocalOutlawId).OutlawUntil[HomeSystemId] == ThinkerConsts.OutlawTurns, "Пересчёт сохранил отменённый выстрел");

            // Транспорт отступает. Его турель отвечает сама, прямого приказа на атаку нет.
            var ships = source.Systems[0].State.Ships;
            var fighter = Find(source, LocalOutlawId);
            var transport = Transport(LocalOutlawId, fighter.Owner);
            transport.OutlawUntil[HomeSystemId] = fighter.OutlawUntil[HomeSystemId];
            transport.Equipment.Init(1);
            transport.Equipment.W0.Weapon = fighter.Equipment.W0.Weapon;
            ships.Remove(fighter);
            ships.Add(transport);
            var reply = Step(Step(source, 0), 0);
            Check(Find(reply, LocalOutlawId).Work.Escaping && Fired(reply, LocalOutlawId, GuardId) &&
                Find(reply, GuardId).Work.Mission.ArmedResistance &&
                Find(reply, LocalOutlawId).OutlawUntil[HomeSystemId] == reply.Turn + ThinkerConsts.OutlawTurns,
                "Автоматический ответ при отступлении не продлил розыск");
        }

        private static void VerifyContact()
        {
            var reply = Step(Armed(), 0);
            var target = Find(reply, LocalOutlawId);
            target.Equipment.W0.Weapon = default;
            target.Position = Vector3.right * (ThinkerConsts.DetectionRadius + FarContact);
            var lost = Step(reply, 0);
            var command = Find(lost, GuardId).Work.Mission.Command;
            Check(command.Status == ECommandStatus.Failed && command.Reason == "Цель потеряна" &&
                Find(lost, GuardId).Threats.ContainsKey(LocalOutlawId), "ID ответившей цели заменил радарный контакт");

            // Убираем вызов, чтобы свободный патруль снова выбирал цель по радару.
            lost.Systems[0].State.Signals.Clear();
            Find(lost, LocalOutlawId).Position = Vector3.right * NearContact;
            var renewed = Find(Step(lost, 0), GuardId).Work.Mission;
            Check(renewed.AttackRule == EAttackRule.Outlaw && !renewed.ArmedResistance,
                "Повторное обнаружение разыскиваемого возобновило прошлый бой");
            lost.Turn = Find(lost, LocalOutlawId).OutlawUntil[HomeSystemId];
            var found = Step(StationVerification.Reload(lost), -1);
            Check(Find(found, GuardId).Work.Mission.Order.Type != EOrderType.Attack, "После потери контакта вернулась старая погоня");

            target.Position = Vector3.right * ThinkerConsts.DetectionRadius;
            var distant = Step(reply, 0);
            Check(Find(distant, GuardId).Work.Mission.ArmedResistance &&
                !Fired(distant, GuardId, LocalOutlawId), "Выход за дальность орудия ошибочно оборвал контакт");
        }

        private static void VerifyOtherAttacker()
        {
            var source = Armed();
            var other = Fighter(ForeignOutlawId, Find(source, LocalOutlawId).Owner);
            other.Work.Mission.Order = new ShipOrder { Type = EOrderType.Attack, TargetId = GuardId };
            source.Systems[0].State.Ships.Add(other);
            for (int i = 0; i < 2; i++)
            {
                source.Systems[0].State.Ships.Reverse();
                var volley = Step(source, 0);
                var guard = Find(volley, GuardId);
                Check(guard.Threats.Count == 2 && guard.Work.Mission.ArmedResistance,
                    "Один одновременный выстрел затёр второй");
                Find(volley, ForeignOutlawId).Equipment.W0.Weapon = default;
                var defense = Step(StationVerification.Reload(volley), -1);
                var task = Find(defense, GuardId).Work.Mission;
                Check(Fired(defense, GuardId, ForeignOutlawId) && task.AttackRule == EAttackRule.SelfDefense && !task.ArmedResistance,
                    "Самооборона зависит от порядка стрелков или наследует прежнюю погоню");
                Check(Fired(Step(defense, 0), GuardId, ForeignOutlawId), "Патруль мечется между двумя целями самообороны");
            }

            // Из двух новых нападавших один исчез. Старая личная угроза без выстрела не участвует.
            var third = Fighter(SecondGuardId, other.Owner);
            third.Work.Mission.Order = other.Work.Mission.Order;
            source.Systems[0].State.Ships.Add(third);
            var attacked = Step(source, 0);
            var patrol = Find(attacked, GuardId);
            int missing = patrol.Work.AttackerId == SecondGuardId ? SecondGuardId : ForeignOutlawId;
            int visible = missing == SecondGuardId ? ForeignOutlawId : SecondGuardId;
            Find(attacked, missing).Position = Vector3.left * (ThinkerConsts.DetectionRadius + FarContact);
            attacked.Systems[0].State.Ships.Add(Fighter(PlayerShipId, other.Owner));
            patrol.Threats[PlayerShipId] = attacked.Turn + ThinkerConsts.ThreatTurns;
            var response = Step(attacked, 0);
            Check(Fired(response, GuardId, visible), "Недоступный стрелок скрыл оставшегося противника");
            Find(response, visible).Position = Find(attacked, missing).Position;
            // Старая цель снова выстрелила, пока новый противник уходил из поля зрения.
            Check(Fired(response, LocalOutlawId, GuardId), "Отсутствует новый обстрел патруля");
            Find(response, LocalOutlawId).Equipment.W0.Weapon = default;
            var replacement = Step(response, -1);
            var fresh = Find(replacement, GuardId).Work.Mission;
            Check(Fired(replacement, GuardId, LocalOutlawId) && fresh.AttackRule == EAttackRule.SelfDefense &&
                !fresh.ArmedResistance, "Потеря контакта заблокировала самооборону или вернула право из первого боя");
            Find(response, LocalOutlawId).Position = Find(attacked, missing).Position;
            Check(Find(Step(response, -1), GuardId).Work.Mission.Command.Status == ECommandStatus.Failed,
                "При самообороне патруль отслеживает пропавшего стрелка по ID");
        }

        private static void VerifyLaw()
        {
            var source = Armed();
            var guard = Find(source, GuardId);
            guard.Owner = Find(source, LocalOutlawId).Owner;
            var foreign = Step(source, 0);
            Check(Fired(foreign, LocalOutlawId, GuardId) && !Find(foreign, GuardId).Work.Mission.ArmedResistance,
                "Чужой корабль получил полномочия местного патруля");
            guard.Owner = source.Systems[0].OwnerFrac;

            guard.OutlawUntil[HomeSystemId] = ThinkerConsts.OutlawTurns;
            var legal = Step(source, 0);
            Check(Fired(legal, LocalOutlawId, GuardId) && Find(legal, LocalOutlawId).OutlawUntil[HomeSystemId] == ThinkerConsts.OutlawTurns &&
                !Find(legal, GuardId).Work.Mission.ArmedResistance &&
                legal.Systems[0].State.Signals.Count == 0, "Законный огонь по нарушителю учтён как сопротивление");

            // Взаимный обстрел без розыска на момент залпа. Первый обработанный выстрел не оправдывает второй.
            guard.OutlawUntil.Clear();
            Find(source, LocalOutlawId).OutlawUntil.Clear();
            var both = Step(source, 0, manual: Attack(GuardId, LocalOutlawId));
            Check(Find(both, GuardId).OutlawUntil[HomeSystemId] > both.Turn &&
                Find(both, LocalOutlawId).OutlawUntil[HomeSystemId] > both.Turn,
                "Порядок одновременных выстрелов изменил их законность");
            source.Systems[0].OwnerFrac = null;
            var neutral = Step(source, 0);
            Check(Fired(neutral, LocalOutlawId, GuardId) && Find(neutral, LocalOutlawId).OutlawUntil.Count == 0 &&
                neutral.Systems[0].State.Signals.Count == 0, "В ничейной системе возникло местное правонарушение");
        }

        private static void VerifyForeignStatus()
        {
            var source = Encounter();
            var target = Find(source, LocalOutlawId);
            target.OutlawUntil[NeighborSystemId] = source.Turn + ThinkerConsts.OutlawTurns;
            target.OutlawUntil[HomeSystemId] = source.Turn + 1;
            var last = Step(source, 0);
            Check(Fired(last, GuardId, LocalOutlawId), "Местный розыск не дал начать погоню");
            CheckCancelled(last);
            target.OutlawUntil.Remove(HomeSystemId);
            var quiet = Step(source, 0);
            Check(!Fired(quiet, GuardId, LocalOutlawId), "Патруль выбрал цель по розыску в другой системе");
            var illegal = Step(source, -1, manual: Attack(GuardId, LocalOutlawId));
            Check(Find(illegal, GuardId).OutlawUntil.ContainsKey(HomeSystemId),
                "Розыск в соседней системе сделал местный обстрел законным");
        }
    }
}
