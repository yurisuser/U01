using System.Collections.Generic;
using UnityEngine;
using _Project.Scripts.Core;
using _Project.Items;
using _Project.Scripts.NPC.Fraction;
using _Project.Trade;
using _Project.Scripts.Const;

namespace _Project.Scripts.Stations
{
    // Комплектация и запас относятся к одному снимку мира.
    public struct Station : ITradeActor
    {
        public UID Uid;
        public Fraction Owner;
        public Vector3 Position;
        public string TypeKey;
        public string PrefabKey;
        public StationModule[] Modules;
        public float Hull;
        public EStationFrame Frame;
        public int? PlanetIndex; // null для станции без привязки
        public int? MoonIndex;   // null для орбиты самой планеты
        public int PowerCapacity;
        public int PowerDemand;
        public StationStorage Storage;
        public Cargo Cargo => Storage;
        public int SlotCount => Frame switch
        {
            EStationFrame.S => StationConsts.SmallSlots,
            EStationFrame.M => StationConsts.MediumSlots,
            EStationFrame.L => StationConsts.LargeSlots,
            _ => throw new System.ArgumentOutOfRangeException(nameof(Frame))
        };

        // После смены комплектации или рецепта удаляем заявки только по исключённым товарам.
        internal void ConfigureGoods()
        {
            var previous = Storage.Configure(Modules);
            if (previous.Count == 0) return;
            foreach (var module in Modules)
            {
                if (module.State is not TradeModuleState market) continue;
                foreach (var key in previous)
                {
                    if (Storage.Shares.ContainsKey(key)) continue;
                    market.OrdersBuy.Remove(key);
                    market.OrdersSell.Remove(key);
                }
            }
        }

        public bool SetShares(ECargoType category, IReadOnlyDictionary<ItemKey, double> shares) =>
            Owner?.FractionType == EFractionTypes.Player && Storage != null && Storage.SetShares(category, shares);

        Fraction ITradeActor.Owner => Owner;
        long ITradeActor.Money => Owner.Money;
    }
}
