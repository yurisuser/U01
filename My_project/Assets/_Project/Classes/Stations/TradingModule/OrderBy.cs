namespace _Project.Scripts.Stations
{
    /// <summary>Ордер на покупку.</summary>
    public struct OrderBy
    {
        public _Project.Items.ItemKey Key; // тип + id предмета
        public int Price; // копеек за единицу
        public int Amount; // сколько нужно купить
    }
}
