namespace _Project.Scripts.Thinker
{
    // Для рейса достаточно двух уровней стека. Повторное нападение не вкладывает новое спасение.
    public struct ShipWork
    {
        public ShipBehavior Behavior;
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

        public bool Escaping => Escape.Order.Type != OrderType.None;
        public TaskFrame Current => Escaping ? Escape : Mission;
        public bool Patrolling => Behavior == ShipBehavior.Patrol && !Escaping && Mission.Order.Type == OrderType.Move;
    }
}
