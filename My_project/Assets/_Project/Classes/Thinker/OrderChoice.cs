using System;
using System.Collections.Generic;
using _Project.Scripts.Const;

namespace _Project.Scripts.Thinker
{
    // Роль отбирает равноценные варианты. Выбираем один раз при назначении нового приказа.
    internal static class OrderChoice
    {
        public static ShipOrder Pick(List<ShipOrder> candidates, int turn, int shipId, int operation)
        {
            if (candidates.Count == 1) return candidates[0];

            // Сортируем только список вариантов. Для атаки достаточно ID цели, для рейса важны оба порта и товар.
            candidates.Sort((a, b) => (a.TargetId, a.DestinationId, a.Goods.Id)
                .CompareTo((b.TargetId, b.DestinationId, b.Goods.Id)));
            int key = unchecked(turn * ThinkerConsts.SeedMultiplier ^ shipId ^ operation);
            return candidates[new Random(key).Next(candidates.Count)];
        }
    }
}
