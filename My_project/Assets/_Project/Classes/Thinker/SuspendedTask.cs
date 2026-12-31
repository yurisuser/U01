namespace _Project.Scripts.Thinker
{
    // Неизменяемое звено хранит прогресс задачи на момент прерывания.
    internal sealed class SuspendedTask
    {
        public readonly TaskFrame Frame;
        public readonly SuspendedTask Next;

        public SuspendedTask(TaskFrame frame, SuspendedTask next)
        {
            Frame = frame;
            Next = next;
        }
    }
}
