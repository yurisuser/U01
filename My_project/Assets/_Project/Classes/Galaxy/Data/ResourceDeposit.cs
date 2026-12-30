using System;
using _Project.CONST;

namespace _Project.Scripts.Galaxy.Data
{
    public struct ResourceDeposit
    {
        // Предел задан распространённостью при генерации. Вторую копию в сохранение не пишем.
        // Десятичный расчёт сохраняет границы ступеней, в частности 0.7f в Mono.
        public readonly int MiningModuleLimit => Math.Max(DepositConstants.MinimumMiningModules,
            (int)((decimal)Math.Clamp(Abundance, 0f, 1f) * DepositConstants.MiningModulesAtFullAbundance));

        public int DepositId; //id месторождения
        public int ResourceId; // id ресурса
        public float ResourcePurity; //Содержание ресурса (0-1) Чистота руды типа
        public float Abundance; // Распространённость ресурса на теле (0–1), независимо от качества.
        public float Availability; //Доступность ресурса для добычи. (0-1)
    }
}