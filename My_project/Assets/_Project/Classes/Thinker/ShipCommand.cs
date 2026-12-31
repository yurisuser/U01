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
        public int Available; // Предложение или спрос перед проверкой сделки.
        public int TradeAmount; // Фактически куплено или продано.
        public long TradeTotalCents; // Стоимость этой партии в копейках.
    }
}
