using System;
using _Project.CONST;
using _Project.Scripts.Const;

namespace _Project.Scripts.NPC.Fraction
{
    public class Fraction
    {
        public readonly int Id;
        public readonly string Name;
        public readonly int HomeSector;
        public readonly int HomeConstellationId;
        public readonly string Color;
        public readonly EFractionTypes FractionType;

        // Один порог для всех месторождений и станций игрока в этом снимке.
        public float MiningThreshold { get; private set; }

        public bool TryLowerMiningThreshold(float threshold)
        {
            if (FractionType != EFractionTypes.Player || !(threshold >= 0f && threshold < MiningThreshold))
                return false;
            MiningThreshold = threshold;
            return true;
        }

        private long _money;

        public long Money
        {
            get => FractionType == EFractionTypes.Player ? _money : EconomyConstants.NpcInfiniteMoney; // деньги игрока реальные, у NPC фиктивный лимит
            set
            {
                if (FractionType == EFractionTypes.Player) // менять деньги можно только у игрока
                    _money = value;
            }
        }
        
        public Fraction(int id, string name, int homeSector = 0, int homeConstellationId = 0,
            string color = null, EFractionTypes fractionType = EFractionTypes.Regular, long money = 0,
            float miningThreshold = StationConsts.InitialMiningThreshold)
        {
            if (!(miningThreshold >= 0f && miningThreshold <= 1f))
                throw new ArgumentOutOfRangeException(nameof(miningThreshold));
            MiningThreshold = miningThreshold;
            Id = id;
            Name = name;
            HomeSector = homeSector;
            HomeConstellationId = homeConstellationId;
            Color = color;
            FractionType = fractionType;
            _money = money;
        }
    }
}
