namespace _Project.Scripts.Thinker
{
    public struct TaskFrame
    {
        public ShipOrder Order;
        public int Step; // Индекс инструкции внутри встроенной схемы.
        public ShipCommand Command;
    }
}
