namespace _Project.Scripts.Thinker
{
    // Для рейса достаточно двух уровней стека. Повторное нападение не вкладывает новое спасение.
    public struct ShipWork
    {
        public EShipBehavior Behavior;
        public int? TradeCenter; // При первом выборе работы фиксируется текущая система.
        public int TradeRadius;
        public int SupervisorId;
        public TaskFrame Mission;
        public TaskFrame Escape;
        public int RetryAt;
        public int AttackedOn;
        public int AttackerId;
        public int CompletedOn;
        public int EscapedOn;
        public int OutlawUntil;
        public string Failure;

        public bool Escaping => Escape.Order.Type != EOrderType.None;
        public TaskFrame Current => Escaping ? Escape : Mission;
        public bool Patrolling => Behavior == EShipBehavior.Patrol && !Escaping && Mission.Order.Type == EOrderType.Move;
    }
}
