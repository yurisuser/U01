using System;
using System.Collections.Generic;
using System.Linq;
using _Project.CONST;

namespace _Project.Scripts.NPC.Fraction.Create
{
    // Общая для всех покупателей ёмкость источников. Балансы уже учитывают местное потребление.
    internal sealed class SettlementSupply
    {
        private readonly long[][] _balances;
        private readonly int _count;
        private readonly long[] _left;
        private readonly long[,] _flow;
        private readonly int[] _cost;
        private readonly int[] _previous;

        public SettlementSupply(IEnumerable<long[]> balances, int count)
        {
            _balances = balances.Where(b => b.Any(x => x < 0)).ToArray();
            _count = count;
            _left = new long[count];
            _flow = new long[count, count];
            _cost = new int[count];
            _previous = new int[count];
        }

        // Цена размещения в единицах груза × переходы. Для заказа верфей объёмы удвоены.
        public bool TryCost(int[,] distances, int[] sites, out long total)
        {
            total = 0;
            foreach (var balance in _balances)
            {
                balance.CopyTo(_left, 0);
                Array.Clear(_flow, 0, _flow.Length);
                while (true)
                {
                    bool pending = false;
                    for (int i = 0; i < _count; i++)
                    {
                        pending |= _left[i] < 0;
                        _cost[i] = _left[i] > 0 ? 0 : int.MaxValue;
                        _previous[i] = -1;
                    }
                    if (!pending) break;

                    // Кратчайший путь в остаточной сети. Обратная дуга позволяет уступить
                    // уже занятый объём тому покупателю, у которого нет другого источника.
                    for (int pass = 1; pass < _count; pass++)
                    {
                        bool changed = false;
                        for (int i = 0; i < _count; i++)
                        {
                            if (balance[i] <= 0) continue;
                            for (int j = 0; j < _count; j++)
                            {
                                if (balance[j] >= 0) continue;
                                int hops = distances[sites[i], sites[j]];
                                if (hops > IndustryTradeConstants.MaxSupplyRadius) continue;
                                changed |= Relax(i, j, hops);
                                if (_flow[i, j] > 0) changed |= Relax(j, i, -hops);
                            }
                        }
                        if (!changed) break;
                    }
                    int sink = -1;
                    for (int i = 0; i < _count; i++)
                        if (_left[i] < 0 && _cost[i] != int.MaxValue && (sink < 0 || _cost[i] < _cost[sink]))
                            sink = i;
                    if (sink < 0) return false;

                    long units = -_left[sink];
                    int source = sink;
                    while (_previous[source] >= 0)
                    {
                        if (balance[source] > 0) units = Math.Min(units, _flow[source, _previous[source]]);
                        source = _previous[source];
                    }
                    units = Math.Min(units, _left[source]);
                    _left[source] -= units;
                    _left[sink] += units;
                    total += units * _cost[sink];
                    for (int i = sink; i != source; i = _previous[i])
                    {
                        if (balance[i] < 0) _flow[_previous[i], i] += units;
                        else _flow[i, _previous[i]] -= units;
                    }
                }
            }
            return true;
        }

        private bool Relax(int from, int to, int cost)
        {
            if (_cost[from] == int.MaxValue || _cost[from] + cost >= _cost[to]) return false;
            _previous[to] = from;
            _cost[to] = _cost[from] + cost;
            return true;
        }
    }
}
