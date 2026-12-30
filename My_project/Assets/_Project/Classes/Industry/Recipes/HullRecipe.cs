using System.Collections.Generic;
using _Project.Items;

namespace _Project.Industry.Recipes
{
    // Один цикл верфи даёт один корпус. Входы не включают сменное оборудование.
    public sealed class HullRecipe
    {
        public string ModelKey { get; }
        public string DisplayName { get; }
        public EEquipmentSize Size { get; }
        public int CycleTurns { get; }
        public IReadOnlyList<ItemStack> Inputs { get; }

        public HullRecipe(string modelKey, string displayName, EEquipmentSize size, int cycleTurns, ItemStack[] inputs)
        {
            ModelKey = modelKey;
            DisplayName = displayName;
            Size = size;
            CycleTurns = cycleTurns;
            Inputs = inputs;
        }
    }
}
