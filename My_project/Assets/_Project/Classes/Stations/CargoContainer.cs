using _Project.Items;
using UnityEngine;

namespace _Project.Scripts.Stations
{
    // Занимает точку в системе и имеет собственный трюм.
    public struct CargoContainer
    {
        public Vector3 Position;
        public Cargo Cargo;
    }
}
