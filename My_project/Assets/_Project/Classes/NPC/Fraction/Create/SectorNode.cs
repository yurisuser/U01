using System;

namespace _Project.Scripts.NPC.Fraction.Create
{
    // Роли берутся из home.scenario. Только отмеченные узлы продолжаются к окраинам.
    [Serializable]
    internal sealed class SectorNode
    {
        public string role;
        public float radial;
        public float angular;
        public string[] connectTo;
        public bool fringe;
    }
}
