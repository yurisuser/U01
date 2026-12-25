using _Project.Scripts.Core.GameState;

namespace _Project.Scripts.Core
{
    /// <summary>Один расчёт на границе с ядром игры. Время показа сюда не передаётся.</summary>
    public interface ITurnCalculation
    {
        void PrepareTurn(int turn); // Можно готовить следующий результат, пока игрок видит предыдущий ход.
        void CloseInput(ERunMode mode); // Один раз зафиксировать ввод и завершить расчёт по последним приказам.
        bool TryCompleteTurn(); // В основном потоке принять окончательный результат или вернуть false без ожидания.
    }
}
