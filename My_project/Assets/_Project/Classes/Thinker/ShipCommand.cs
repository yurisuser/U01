using UnityEngine;

namespace _Project.Scripts.Thinker
{
    // Результат живёт в выданной команде до следующего обхода.
    public struct ShipCommand
    {
        public ECommandType Type;
        public ECommandStatus Status;
        public int Target;
        public Vector3 Point;
        public string Reason;
        public int Available;
        public bool BuyAfterDock;
    }
}
