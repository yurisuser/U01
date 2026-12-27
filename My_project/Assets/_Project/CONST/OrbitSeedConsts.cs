namespace _Project.Scripts.Const
{
    // Коэффициенты воспроизводимого размещения. Их смена сдвинет объекты в уже созданных системах.
    internal static class OrbitSeedConsts
    {
        public const int Primary = 73_856_093;
        public const int Secondary = 19_349_663;
        public const int Orbit = 83_492_791;

        public const int FirstShift = 17;
        public const int SecondShift = 11;
        public const int ThirdShift = 15;
        public const int FinalShift = 14;
        public const uint FirstMultiplier = 0xED5AD4BBu;
        public const uint SecondMultiplier = 0xAC4C1B51u;
        public const uint ThirdMultiplier = 0x31848BABu;
        public const uint SampleCount = 1u << 24; // число точно представимых значений в выбранных 24 битах
        public const uint SampleMask = SampleCount - 1;
    }
}
