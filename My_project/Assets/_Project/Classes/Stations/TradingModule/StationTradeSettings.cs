using System;
using System.Collections.Generic;
using _Project.CONST;
using _Project.Items;

namespace _Project.Scripts.Stations
{
    // Настройки заменяются целиком. Снимки и буфер ввода могут читать один и тот же неизменяемый набор.
    public sealed class StationTradeSettings
    {
        public static readonly StationTradeSettings Default =
            new(IndustryTradeConstants.AllowExternalTradeByDefault, Array.Empty<ItemKey>());

        public bool AllowExternalTrade { get; }
        public IReadOnlyList<ItemKey> Resale { get; }

        internal StationTradeSettings(bool allowExternalTrade, ItemKey[] goods)
        {
            AllowExternalTrade = allowExternalTrade;
            Resale = Array.AsReadOnly(goods); // Массив создаёт Думатель или загрузчик, наружу отдаём только чтение.
        }

        internal bool SameGoods(StationTradeSettings other)
        {
            if (Resale.Count != other.Resale.Count) return false;
            foreach (var key in Resale)
                if (!other.Includes(key)) return false;
            return true;
        }

        internal bool Includes(ItemKey key)
        {
            for (int i = 0; i < Resale.Count; i++)
                if (Resale[i] == key) return true;
            return false;
        }
    }
}
