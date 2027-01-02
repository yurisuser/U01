using System;
using _Project.CONST;

namespace _Project.Trade
{
    // В каталоге цены указаны в кредитах. В сделках, кошельках и рыночных отчётах храним целые копейки.
    public static class Credits
    {
        // Округляем только цену единицы перед публикацией. Половину копейки округляем вверх.
        public static int UnitPrice(double basis, float multiplier)
        {
            if (basis <= 0 || multiplier <= 0) return 0;
            decimal cents = (decimal)basis * (decimal)multiplier * EconomyConstants.CentsPerCredit;
            return Math.Max(1, checked((int)Math.Round(cents, MidpointRounding.AwayFromZero)));
        }

        // Планирование по опубликованной цене. Деньги списываются только при исполнении сделки.
        internal static int AffordableQuantity(long balance, int unitPrice, int maximum) =>
            balance <= 0 || unitPrice <= 0 || maximum <= 0 ? 0 : (int)Math.Min(maximum, balance / unitPrice);

        public static string Format(long cents) =>
            ((decimal)cents / EconomyConstants.CentsPerCredit).ToString("F2");
    }
}
