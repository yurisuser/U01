using System.Collections.Generic;
using UnityEngine;
using _Project.Scripts.Const;
using _Project.Scripts.NPC.Fraction;
using _Project.Scripts.Ships;
using _Project.Scripts.Simulation;

namespace _Project.Scripts.Thinker
{
    internal static class Combat
    {
        // Одни основания для продолжения погони и для оценки выстрела в системе под контролем фракции.
        internal static bool LawfulFire(Ship attacker, Ship victim, Fraction owner, int turn)
        {
            if (owner == null || victim.Work.OutlawUntil >= turn) return true;
            if (attacker.Work.OutlawUntil >= turn) return false;
            return attacker.Work.Current.ArmedResistance && LocalPursuer(attacker, victim, owner);
        }

        private static bool LocalPursuer(Ship guard, Ship target, Fraction owner) =>
            guard.Work.Behavior == EShipBehavior.Guard && guard.Owner?.Id == owner.Id &&
            guard.Work.Current.Pursuing(target.Uid.Id);

        // Все дистанции взяты из начала хода, попадания применяются по времени выстрела.
        public static void Resolve(LocalSysRuntimeContext state, Fraction owner, int turn, List<TurnEvent> events)
        {
            state.Signals.RemoveAll(s => s.Expires < turn);
            var shots = new List<(Ship source, Ship target, float time, int damage)>();
            foreach (var ship in state.Ships)
            {
                var command = ship.Work.Current.Command;
                int target = command.Type == ECommandType.Fire ? command.Target :
                    ship.Work.Escaping ? ship.Work.AttackerId : 0;
                if (target == 0) continue; // Без боевого приказа и противника оружие не используется.
                var victim = state.Ships.Find(other => other.Uid.Id == target);
                if (victim == null || victim == ship || victim.Work.Current.Command.Type == ECommandType.Dock)
                    continue; // С началом стыковки корабль уже под защитой дока.
                float distance = Vector3.Distance(ship.Position, victim.Position);
                int guns = ship.Equipment.WeaponSlotsCount;
                for (int i = 0; i < guns; i++)
                {
                    var weapon = ship.Equipment.GetWeaponSlot(i).Weapon;
                    if (weapon.Damage <= 0 || weapon.Range < distance) continue;
                    shots.Add((ship, victim, (i + 1f) / (guns + 1), Mathf.Max(1, Mathf.RoundToInt(weapon.Damage))));
                }
            }

            shots.Sort((a,b) => a.time.CompareTo(b.time));
            List<(Ship source, Ship target)> violations = null;
            for (int i = 0; i < shots.Count;)
            {
                int end = i + 1;
                while (end < shots.Count && shots[end].time == shots[i].time) end++;
                var hits = new Dictionary<Ship, int>();
                for (; i < end; i++)
                {
                    var shot = shots[i];
                    var attacker = shot.source;
                    var victim = shot.target;
                    if (!attacker.IsActive || !victim.IsActive) continue;
                    hits.TryGetValue(victim, out int damage);
                    hits[victim] = damage + shot.damage;
                    victim.Threats[attacker.Uid.Id] = turn + ThinkerConsts.ThreatTurns;
                    victim.Work.AttackedOn = turn;
                    victim.Work.AttackerId = attacker.Uid.Id;
                    events.Add(new TurnEvent { Command = ECommandType.Fire, ShipId = attacker.Uid.Id,
                        TargetId = victim.Uid.Id, Time = shot.time, Position = victim.Position, Value = shot.damage });
                    if (!LawfulFire(attacker, victim, owner, turn))
                        (violations ??= new List<(Ship, Ship)>()).Add((attacker, victim));
                }
                // Одновременные выстрелы оценены по одним и тем же статусам.
                if (violations != null)
                {
                    foreach (var (attacker, victim) in violations)
                    {
                        attacker.Work.OutlawUntil = turn + ThinkerConsts.OutlawTurns;
                        if (LocalPursuer(victim, attacker, owner))
                            victim.Work.Mission.ArmedResistance = true;
                        state.Signals.RemoveAll(s => s.VictimId == victim.Uid.Id);
                        state.Signals.Add(new DistressSignal { VictimId = victim.Uid.Id,
                            Point = victim.Position, Expires = turn + ThinkerConsts.SignalTurns });
                    }
                    violations.Clear();
                }
                foreach (var hit in hits)
                {
                    hit.Key.Stats.Hp = Mathf.Max(0, hit.Key.Stats.Hp - hit.Value);
                    hit.Key.IsActive = hit.Key.Stats.Hp > 0;
                }
            }
            foreach (var shot in shots)
                if (!shot.target.IsActive && shot.source.Work.Mission.Command.Type == ECommandType.Fire &&
                    shot.source.Work.Mission.Command.Target == shot.target.Uid.Id)
                    shot.source.Work.Mission.Command.Status = ECommandStatus.Success;
        }
    }
}
