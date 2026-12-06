namespace SchoolFeeBackend.Application.Services;

/// <summary>Money amounts are stored and compared in rupees with two decimals (paise), rounded half away from zero.</summary>
public static class Money
{
    public static decimal Round(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);

    public static decimal? Round(decimal? amount) => amount.HasValue ? Round(amount.Value) : null;
}
