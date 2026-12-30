namespace _Project.Industry.Recipes
{
    // Из числа одинаковых устройств только часть турелей получает разрешение на перехват.
    public readonly struct LoadoutDevice
    {
        public readonly int RecipeId;
        public readonly int Amount;
        public readonly int InterceptCount;

        public LoadoutDevice(int recipeId, int amount, int interceptCount)
        {
            RecipeId = recipeId;
            Amount = amount;
            InterceptCount = interceptCount;
        }
    }
}
