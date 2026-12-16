using Microsoft.Data.SqlClient;
using System.IO;
using WpfApp1.Models;

namespace WpfApp1.Database;

public sealed class SqlServerStore(string connectionString) : IAnalyticsStore
{
    public async Task<IReadOnlyList<PositionRecord>> GetPositionsAsync(CancellationToken cancellationToken = default)
    {
        const string sql = "SELECT PositionId, Symbol, Side, OpenedAt, ClosedAt, AverageOpenPrice, AverageClosePrice, OpenQuantity, CloseQuantity, Leverage, MarginMode, GrossPnl, TradingFee, FundingCashFlow, InitialMargin, RawJson FROM dbo.Positions ORDER BY ClosedAt DESC";
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new SqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var positions = new List<PositionRecord>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            decimal? D(int i) => reader.IsDBNull(i) ? null : reader.GetDecimal(i);
            positions.Add(new PositionRecord(reader.GetString(0), reader.GetString(1), reader.GetString(2),
                reader.GetFieldValue<DateTimeOffset>(3), reader.GetFieldValue<DateTimeOffset>(4), D(5), D(6), D(7), D(8),
                D(9), reader.IsDBNull(10) ? null : reader.GetString(10), D(11), D(12), D(13), D(14), reader.GetString(15)));
        }
        return positions;
    }

    public async Task<IReadOnlyList<PositionFunding>> GetFundingAsync(CancellationToken cancellationToken = default)
    {
        const string sql = "SELECT RecordId, PositionId, Symbol, Amount, SettledAt, RawJson FROM dbo.PositionFunding ORDER BY SettledAt";
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new SqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var records = new List<PositionFunding>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            records.Add(new PositionFunding(reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1),
                reader.GetString(2), reader.GetDecimal(3), reader.GetFieldValue<DateTimeOffset>(4), reader.GetString(5)));
        return records;
    }

    public async Task<DashboardSummary> GetDashboardSummaryAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT COUNT(*) AS PositionCount,
                   COUNT(CASE WHEN GrossPnl IS NOT NULL AND TradingFee IS NOT NULL AND FundingCashFlow IS NOT NULL THEN 1 END) AS PnlEvaluable,
                   SUM(CASE WHEN GrossPnl IS NOT NULL AND TradingFee IS NOT NULL AND FundingCashFlow IS NOT NULL
                            THEN GrossPnl - TradingFee + FundingCashFlow END) AS NetPnl,
                   SUM(CASE WHEN GrossPnl IS NOT NULL AND TradingFee IS NOT NULL AND FundingCashFlow IS NOT NULL
                             AND GrossPnl - TradingFee + FundingCashFlow > 0 THEN 1 ELSE 0 END) AS Winners,
                   SUM(TradingFee) AS TotalFees, COUNT(TradingFee) AS FeesKnown,
                   SUM(FundingCashFlow) AS NetFunding, COUNT(FundingCashFlow) AS FundingKnown
            FROM dbo.Positions;
            """;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        var count = reader.GetInt32(0);
        var evaluable = reader.GetInt32(1);
        decimal? net = reader.IsDBNull(2) || evaluable != count ? null : reader.GetDecimal(2);
        var winners = reader.IsDBNull(3) ? 0 : reader.GetInt32(3);
        return new DashboardSummary(count, evaluable, net, evaluable == 0 ? 0 : (decimal)winners / evaluable * 100m,
            reader.IsDBNull(4) || reader.GetInt32(5) != count ? null : reader.GetDecimal(4),
            reader.IsDBNull(6) || reader.GetInt32(7) != count ? null : reader.GetDecimal(6));
    }

    public async Task TestConnectionAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        var scriptPath = Path.Combine(AppContext.BaseDirectory, "Database", "schema.sql");
        if (!File.Exists(scriptPath)) throw new FileNotFoundException("Database schema.sql is missing from the application output.", scriptPath);
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = await File.ReadAllTextAsync(scriptPath, cancellationToken).ConfigureAwait(false);
        command.CommandTimeout = 60;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<int> ImportPositionsAsync(IEnumerable<PositionRecord> records, CancellationToken cancellationToken = default)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var inserted = 0;
        foreach (var p in records)
        {
            await using var cmd = connection.CreateCommand();
            cmd.Transaction = transaction;
            cmd.CommandText = """
                IF NOT EXISTS (SELECT 1 FROM dbo.Positions WHERE PositionId = @PositionId)
                BEGIN
                    INSERT dbo.Positions(PositionId, Symbol, Side, OpenedAt, ClosedAt, AverageOpenPrice, AverageClosePrice,
                        OpenQuantity, CloseQuantity, Leverage, MarginMode, GrossPnl, TradingFee, FundingCashFlow, InitialMargin, RawJson)
                    VALUES(@PositionId, @Symbol, @Side, @OpenedAt, @ClosedAt, @AverageOpenPrice, @AverageClosePrice,
                        @OpenQuantity, @CloseQuantity, @Leverage, @MarginMode, @GrossPnl, @TradingFee, @FundingCashFlow, @InitialMargin, @RawJson);
                    SELECT 1;
                END
                ELSE SELECT 0;
                """;
            cmd.Parameters.AddWithValue("@PositionId", p.PositionId);
            cmd.Parameters.AddWithValue("@Symbol", p.Symbol);
            cmd.Parameters.AddWithValue("@Side", p.Side);
            cmd.Parameters.AddWithValue("@OpenedAt", p.OpenedAt);
            cmd.Parameters.AddWithValue("@ClosedAt", p.ClosedAt);
            AddDecimal(cmd, "@AverageOpenPrice", p.AverageOpenPrice);
            AddDecimal(cmd, "@AverageClosePrice", p.AverageClosePrice);
            AddDecimal(cmd, "@OpenQuantity", p.OpenQuantity);
            AddDecimal(cmd, "@CloseQuantity", p.CloseQuantity);
            AddDecimal(cmd, "@Leverage", p.Leverage);
            cmd.Parameters.AddWithValue("@MarginMode", (object?)p.MarginMode ?? DBNull.Value);
            AddDecimal(cmd, "@GrossPnl", p.GrossPnl);
            AddDecimal(cmd, "@TradingFee", p.TradingFee);
            AddDecimal(cmd, "@FundingCashFlow", p.FundingFee);
            AddDecimal(cmd, "@InitialMargin", p.InitialMargin);
            cmd.Parameters.AddWithValue("@RawJson", p.RawJson);
            inserted += Convert.ToInt32(await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
        }
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return inserted;
    }

    public async Task<int> ImportFillsAsync(IEnumerable<TradeFill> records, CancellationToken cancellationToken = default, IProgress<string>? progress = null)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var inserted = 0;
        foreach (var fill in records)
        {
            await using var cmd = connection.CreateCommand(); cmd.Transaction = transaction;
            cmd.CommandText = """
                IF NOT EXISTS (SELECT 1 FROM dbo.TradeFills WHERE FillId = @FillId)
                BEGIN
                    INSERT dbo.TradeFills(FillId, OrderId, Symbol, Price, Quantity, Side, TradeSide, Fee, FeeCoin, ExecutedAt, RawJson)
                    VALUES(@FillId, @OrderId, @Symbol, @Price, @Quantity, @Side, @TradeSide, @Fee, @FeeCoin, @ExecutedAt, @RawJson);
                    SELECT 1;
                END ELSE SELECT 0;
                """;
            cmd.Parameters.AddWithValue("@FillId", fill.FillId);
            cmd.Parameters.AddWithValue("@OrderId", fill.OrderId);
            cmd.Parameters.AddWithValue("@Symbol", fill.Symbol);
            AddDecimal(cmd, "@Price", fill.Price); AddDecimal(cmd, "@Quantity", fill.Quantity);
            cmd.Parameters.AddWithValue("@Side", fill.Side); cmd.Parameters.AddWithValue("@TradeSide", fill.TradeSide);
            AddDecimal(cmd, "@Fee", fill.Fee);
            cmd.Parameters.AddWithValue("@FeeCoin", (object?)fill.FeeCoin ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@ExecutedAt", fill.ExecutedAt); cmd.Parameters.AddWithValue("@RawJson", fill.RawJson);
            inserted += Convert.ToInt32(await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
        }
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return inserted;
    }

    public async Task<int> ImportFundingAsync(IEnumerable<PositionFunding> records, CancellationToken cancellationToken = default)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var inserted = 0;
        foreach (var funding in records)
        {
            await using var cmd = connection.CreateCommand(); cmd.Transaction = transaction;
            cmd.CommandText = """
                IF NOT EXISTS (SELECT 1 FROM dbo.PositionFunding WHERE RecordId = @RecordId)
                BEGIN
                    INSERT dbo.PositionFunding(RecordId, PositionId, Symbol, SettledAt, Amount, RawJson)
                    VALUES(@RecordId, @PositionId, @Symbol, @SettledAt, @Amount, @RawJson);
                    SELECT 1;
                END ELSE SELECT 0;
                """;
            cmd.Parameters.AddWithValue("@RecordId", funding.RecordId);
            cmd.Parameters.AddWithValue("@PositionId", (object?)funding.PositionId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@Symbol", funding.Symbol); cmd.Parameters.AddWithValue("@SettledAt", funding.SettledAt);
            AddDecimal(cmd, "@Amount", funding.Amount); cmd.Parameters.AddWithValue("@RawJson", funding.RawJson);
            inserted += Convert.ToInt32(await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
        }
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return inserted;
    }

    public async Task<int> ImportFundingRatesAsync(IEnumerable<FundingRate> records, CancellationToken cancellationToken = default, IProgress<string>? progress = null)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var inserted = 0;
        foreach (var rate in records)
        {
            await using var cmd = connection.CreateCommand(); cmd.Transaction = transaction;
            cmd.CommandText = """
                IF NOT EXISTS (SELECT 1 FROM dbo.FundingRates WHERE Symbol = @Symbol AND SettledAt = @SettledAt)
                BEGIN
                    INSERT dbo.FundingRates(Symbol, SettledAt, Rate, RawJson) VALUES(@Symbol, @SettledAt, @Rate, @RawJson);
                    SELECT 1;
                END ELSE SELECT 0;
                """;
            cmd.Parameters.AddWithValue("@Symbol", rate.Symbol); cmd.Parameters.AddWithValue("@SettledAt", rate.SettledAt);
            AddDecimal(cmd, "@Rate", rate.Rate); cmd.Parameters.AddWithValue("@RawJson", rate.RawJson);
            inserted += Convert.ToInt32(await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
        }
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return inserted;
    }

    public async Task<IReadOnlyList<FundingRate>> GetFundingRatesAsync(CancellationToken cancellationToken = default)
    {
        const string sql = "SELECT Symbol, Rate, SettledAt, RawJson FROM dbo.FundingRates ORDER BY Symbol, SettledAt";
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new SqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var rates = new List<FundingRate>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            rates.Add(new FundingRate(reader.GetString(0), reader.GetDecimal(1),
                reader.GetFieldValue<DateTimeOffset>(2), reader.GetString(3)));
        return rates;
    }

    public async Task<int> ImportSnapshotsAsync(IEnumerable<PositionSnapshot> records, CancellationToken cancellationToken = default)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var inserted = 0;
        foreach (var snapshot in records)
        {
            await using var cmd = connection.CreateCommand(); cmd.Transaction = transaction;
            cmd.CommandText = """
                INSERT dbo.PositionSnapshots(PositionId, Symbol, CapturedAt, Leverage, PositionValue, Margin, UnrealizedPnl, RawJson)
                VALUES(@PositionId, @Symbol, @CapturedAt, @Leverage, @PositionValue, @Margin, @UnrealizedPnl, @RawJson);
                SELECT CAST(SCOPE_IDENTITY() AS bigint);
                """;
            cmd.Parameters.AddWithValue("@PositionId", (object?)snapshot.PositionId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@Symbol", snapshot.Symbol); cmd.Parameters.AddWithValue("@CapturedAt", snapshot.CapturedAt);
            AddDecimal(cmd, "@Leverage", snapshot.Leverage); AddDecimal(cmd, "@PositionValue", snapshot.PositionValue);
            AddDecimal(cmd, "@Margin", snapshot.Margin); AddDecimal(cmd, "@UnrealizedPnl", snapshot.UnrealizedPnl);
            cmd.Parameters.AddWithValue("@RawJson", snapshot.RawJson);
            inserted += await cmd.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) is null ? 0 : 1;
        }
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return inserted;
    }

    private static void AddDecimal(SqlCommand cmd, string name, decimal? value)
    {
        var parameter = cmd.Parameters.Add(name, System.Data.SqlDbType.Decimal);
        parameter.Precision = 28;
        parameter.Scale = 12;
        parameter.Value = value is null ? DBNull.Value : value.Value;
    }
}
