namespace _Project.Scripts.Galaxy.Data
{
    public struct Planet
    {
        public Core.UID Uid;
        public string Name;
        public float Mass;
        public EPlanetType Type;
        public float Atmosphere;
        public float Radius;
        public float OrbitalDistance;
        public float OrbitalPeriod;
        public float Temperature;
        public float Gravity;
        public ResourceDeposit[] ResourceDeposits;
        public bool isHome;
        public long Population; // Число жителей на этом теле, без соседних миров.
        public bool IsInhabited => isHome || Population > 0; // У старых родных миров численность не задана.

        public string DisplayName => string.IsNullOrWhiteSpace(Name) ? string.Empty : Name;
    }
}
