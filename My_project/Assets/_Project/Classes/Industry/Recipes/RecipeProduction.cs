namespace _Project.Industry.Recipes
{
    // Варианты размера одной модели имеют общий базовый рецепт, но разные выходные товары.
    public readonly struct RecipeProduction
    {
        public readonly int BaseRecipeId;
        public readonly EProductionSite Site;
        public readonly EEquipmentSize Size;

        public RecipeProduction(int baseRecipeId, EProductionSite site, EEquipmentSize size)
        {
            BaseRecipeId = baseRecipeId;
            Site = site;
            Size = size;
        }
    }
}
