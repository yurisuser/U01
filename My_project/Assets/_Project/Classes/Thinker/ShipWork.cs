namespace _Project.Scripts.Thinker
{
    // Mission — вершина обычных задач. Спасение временно перехватывает исполнение.
    public struct ShipWork
    {
        public EShipBehavior Behavior;
        public int? TradeCenter; // При первом выборе работы фиксируется текущая система.
        public int TradeRadius;
        public int SupervisorId;
        public TaskFrame Mission;
        internal SuspendedTask Suspended;
        public TaskFrame Escape;
        public int RetryAt;
        public int AttackedOn;
        public int AttackerId;
        public int CompletedOn;
        public int EscapedOn;
        public string Failure;

        // Один и тот же хвост безопасно разделяют снимки N и N+1.
        internal void Suspend()
        {
            if (Mission.Order.Type != EOrderType.None) Suspended = new SuspendedTask(Mission, Suspended);
        }

        internal void Pop()
        {
            Mission = Suspended?.Frame ?? default;
            Suspended = Suspended?.Next;
        }

        public bool Escaping => Escape.Order.Type != EOrderType.None;
        public TaskFrame Current => Escaping ? Escape : Mission;
        public bool Patrolling => Behavior == EShipBehavior.Patrol && !Escaping && Mission.Order.Type == EOrderType.Move;
    }
}
