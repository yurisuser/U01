using _Project.Scripts.Galaxy.Data;
using _Project.Scripts.Ships;

namespace _Project.Scripts.Thinker
{
    // Патруль, док и расчёт огня проверяют одну юрисдикцию на один и тот же ход.
    internal static class LocalLaw
    {
        internal static bool IsOutlaw(Ship ship, in StarSys system, int turn) =>
            system.OwnerFrac != null && ship.OutlawUntil.TryGetValue(system.Uid.Id, out int until) && until >= turn;

        internal static bool LawfulFire(Ship attacker, Ship victim, in StarSys system, int turn)
        {
            if (system.OwnerFrac == null || IsOutlaw(victim, system, turn)) return true;
            if (IsOutlaw(attacker, system, turn)) return false;
            return attacker.Work.Current.ArmedResistance && LocalPursuer(attacker, victim, system);
        }

        internal static bool LocalPursuer(Ship guard, Ship target, in StarSys system) =>
            system.OwnerFrac != null && guard.Work.Behavior == EShipBehavior.Guard &&
            guard.Owner?.Id == system.OwnerFrac.Id && guard.Work.Current.Pursuing(target.Uid.Id);
    }
}
