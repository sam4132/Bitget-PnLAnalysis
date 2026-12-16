using WpfApp1.Models;

namespace WpfApp1.Services;

public static class PositionCalculator
{
    // Fee and funding amounts are signed cash flows: costs are negative. Convert fees from
    // exchange payloads before calculation if the endpoint returns positive costs.
    public static decimal? NetPnl(decimal? grossPnl, decimal? feesPaid, decimal? fundingCashFlow) =>
        grossPnl is null || feesPaid is null || fundingCashFlow is null
            ? null
            : grossPnl - feesPaid + fundingCashFlow;

    public static decimal? RoiPercent(decimal? netPnl, decimal? initialMargin) =>
        netPnl is null || initialMargin is null or 0 ? null : netPnl / initialMargin * 100m;

    public static decimal? PositionValue(decimal? quantity, decimal? price) =>
        quantity is null || price is null ? null : Math.Abs(quantity.Value * price.Value);
}
