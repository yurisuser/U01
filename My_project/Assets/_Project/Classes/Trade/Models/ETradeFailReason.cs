namespace _Project.Trade
{
    public enum ETradeFailReason
    {
        None = 0,
        InvalidInput,
        NotEnoughStock,
        NotEnoughCargoSpace,
        NotEnougMoney,
        OrderMissing,
        AccessDenied,
    }
}
