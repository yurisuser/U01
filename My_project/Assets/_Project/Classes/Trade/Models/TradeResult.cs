namespace _Project.Trade
{
    public struct TradeResult
    {
        public bool Success;
        public int MovedAmount;
        public long TotalCents;
        public ETradeFailReason FailReason;

        // Разрешение на обмен ещё не означает передачу товара или оплату.
        public static TradeResult Validated() => new() { Success = true };

        // Вызывается после передачи всей согласованной партии.
        public static TradeResult Executed(in TradeOffer offer) => new()
        {
            Success = true,
            MovedAmount = offer.Amount,
            TotalCents = offer.TotalCents
        };

        public static TradeResult Fail(ETradeFailReason reason) => new() { FailReason = reason };
    }
}
