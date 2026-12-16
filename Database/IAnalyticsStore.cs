using WpfApp1.Models;

namespace WpfApp1.Database;

public interface IAnalyticsStore
{
    Task TestConnectionAsync(CancellationToken cancellationToken = default);
    Task InitializeAsync(CancellationToken cancellationToken = default);
    Task<int> ImportPositionsAsync(IEnumerable<PositionRecord> records, CancellationToken cancellationToken = default);
    Task<int> ImportFillsAsync(IEnumerable<TradeFill> records, CancellationToken cancellationToken = default, IProgress<string>? progress = null);
    Task<int> ImportFundingAsync(IEnumerable<PositionFunding> records, CancellationToken cancellationToken = default);
    Task<int> ImportFundingRatesAsync(IEnumerable<FundingRate> records, CancellationToken cancellationToken = default, IProgress<string>? progress = null);
    Task<IReadOnlyList<FundingRate>> GetFundingRatesAsync(CancellationToken cancellationToken = default);
    Task<int> ImportSnapshotsAsync(IEnumerable<PositionSnapshot> records, CancellationToken cancellationToken = default);
    Task<DashboardSummary> GetDashboardSummaryAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PositionRecord>> GetPositionsAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PositionFunding>> GetFundingAsync(CancellationToken cancellationToken = default);
}

public static class AnalyticsStoreFactory
{
    public static IAnalyticsStore Create(string connectionString)
    {
        var value = connectionString.Trim();
        return value.StartsWith("postgresql://", StringComparison.OrdinalIgnoreCase) ||
               value.StartsWith("postgres://", StringComparison.OrdinalIgnoreCase)
            ? new PostgresStore(value)
            : new SqlServerStore(value);
    }
}
