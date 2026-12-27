using UnityEngine;

namespace _Project.Scripts.Thinker
{
    // Координаты и ID события сохраняются даже после удаления участника.
    public struct TurnEvent
    {
        public ECommandType Command;
        public int ShipId;
        public int TargetId;
        public Vector3 Position;
        public int Value;
        public float Time;
    }
}
