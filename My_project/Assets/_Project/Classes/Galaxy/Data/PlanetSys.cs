namespace _Project.Scripts.Galaxy.Data
{
    public struct PlanetSys
    {
        public Core.UID MotherStarUid; // Имя и параметры берём у звезды в том же снимке.
        public int OrbitIndex;    // Номер орбиты вокруг звезды
        public Planet Planet;
        public float OrbitPosition; //Угловая позиция на орбите
        public Moon[] Moons; //Массив спутников, если есть
    }
}