using System;
using _Project.CONST;

namespace _Project.Industry.Recipes
{
    // Норма входного товара на объём до поправки на чистоту или на фактический выпуск.
    public readonly struct RecipeInputRate
    {
        public readonly int PerUnits;
        public readonly bool ByOutput;

        public RecipeInputRate(int perUnits, bool byOutput)
        {
            if (perUnits <= 0) throw new ArgumentOutOfRangeException(nameof(perUnits));
            PerUnits = perUnits;
            ByOutput = byOutput;
        }

        // Поправка меняет затраты на извлечение. Нулевая доступность не запрещает добычу.
        private static decimal ExtractionFactor(float availability)
        {
            if (!(availability >= 0f && availability <= 1f))
                throw new ArgumentOutOfRangeException(nameof(availability));
            decimal a = (decimal)availability;
            decimal factor = DepositConstants.CostFloor +
                DepositConstants.CostScale / (a + DepositConstants.AvailabilityOffset);
            if (a <= DepositConstants.EasyExtraction) return factor;
            // Особенно доступные залежи допускают дешёвую добычу даже при низкой чистоте.
            decimal ratio = DepositConstants.EasyExtraction / a;
            return factor * ratio * ratio;
        }

        // Разность полных итогов. Дробная норма с поправкой может не повторяться через PerUnits.
        public int Required(int amount, long previous, int added, float availability)
        {
            if (added == 0) return 0;
            decimal quantity = ByOutput ? amount : amount * ExtractionFactor(availability);
            int scale = PerUnits;
            decimal Total(long units) => decimal.Ceiling(units * quantity / scale);
            return checked((int)(Total(previous + added) - Total(previous)));
        }
    }
}
