namespace WpfApp1.Models;

public enum BitgetAccountApi { Classic, Unified }

public sealed record BitgetCredentials(string ApiKey, string Secret, string Passphrase);

public sealed record PositionRecord(
    string PositionId, string Symbol, string Side, DateTimeOffset OpenedAt, DateTimeOffset ClosedAt,
    decimal? AverageOpenPrice, decimal? AverageClosePrice, decimal? OpenQuantity, decimal? CloseQuantity,
    decimal? Leverage, string? MarginMode, decimal? GrossPnl, decimal? TradingFee,
    decimal? FundingFee, decimal? InitialMargin, string RawJson)
{
    // Position endpoint funding is not used for realized account funding analysis.
    public decimal? NetPnl => GrossPnl is null || TradingFee is null
        ? null : GrossPnl - TradingFee;
    public decimal? RoiPercent => NetPnl is null || InitialMargin is null or 0 ? null : NetPnl / InitialMargin * 100m;
    public TimeSpan HoldingDuration => ClosedAt - OpenedAt;
}

public sealed record TradeFill(string FillId, string OrderId, string Symbol, decimal Price, decimal Quantity,
    string Side, string TradeSide, decimal? Fee, string? FeeCoin, DateTimeOffset ExecutedAt, string RawJson);

public sealed record FundingRate(string Symbol, decimal Rate, DateTimeOffset SettledAt, string RawJson);

public sealed record PositionFunding(string RecordId, string? PositionId, string Symbol, decimal Amount,
    DateTimeOffset SettledAt, string RawJson);

public sealed record OpenPosition(string Symbol, string Side, decimal? AverageOpenPrice, decimal? MarkPrice,
    decimal? PositionValue, decimal? Leverage, decimal? Margin, decimal? UnrealizedPnl, decimal? LiquidationPrice,
    string RawJson);

public sealed record PositionSnapshot(string? PositionId, string Symbol, string Side, DateTimeOffset CapturedAt,
    decimal? Leverage, decimal? PositionValue, decimal? Margin, decimal? UnrealizedPnl, string RawJson);

public sealed record BitgetApiResponse<T>(string Code, string Message, T Data);

public sealed record DashboardSummary(int CompletedPositions, int PnlEvaluablePositions, decimal? NetPnl, decimal WinRatePercent,
    decimal? TotalTradingFees, decimal? NetFundingCashFlow);
