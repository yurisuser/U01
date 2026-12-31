namespace _Project.Scripts.Thinker
{
    public struct TaskFrame
    {
        public ShipOrder Order;
        public EAttackRule AttackRule; // Сбрасывается вместе с задачей, даже при новом приказе на ту же цель.
        public bool ArmedResistance; // Цель незаконно стреляла по этому патрулю в ходе данной атаки.
        public int Step; // Индекс инструкции внутри встроенной схемы.
        public ShipCommand Command;

        public bool Pursuing(int targetId) => AttackRule != EAttackRule.None &&
            Order.Type == EOrderType.Attack && Order.TargetId == targetId;
    }
}
