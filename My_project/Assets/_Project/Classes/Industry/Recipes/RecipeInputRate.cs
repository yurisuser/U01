namespace _Project.Industry.Recipes
{
    // Норма входного товара на объём до поправки на чистоту или на фактический выпуск.
    public readonly struct RecipeInputRate
    {
        public readonly int PerUnits;
        public readonly bool ByOutput;

        public RecipeInputRate(int perUnits, bool byOutput)
        {
            if (perUnits <= 0) throw new System.ArgumentOutOfRangeException(nameof(perUnits));
            PerUnits = perUnits;
            ByOutput = byOutput;
        }

        // Разность округлённых итогов. Первая единица нужна сразу, а не в конце сотого цикла.
        public int Required(int amount, long previous, int added)
        {
            int scale = PerUnits;
            long start = previous % scale;
            long Total(long units) => (units * amount + scale - 1) / scale;
            return checked((int)(Total(start + added) - Total(start)));
        }
    }
}
