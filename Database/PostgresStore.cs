using System.Globalization;
using System.IO;
using System.Text;
using Npgsql;
using NpgsqlTypes;
using WpfApp1.Models;

namespace WpfApp1.Database;

public sealed class PostgresStore : IAnalyticsStore
{
    private readonly string _connectionString;

    public PostgresStore(string connectionUri) => _connectionString = BuildConnectionString(connectionUri);

    public async Task<IReadOnlyList<PositionRecord>> GetPositionsAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("""
            SELECT position_id, symbol, side, opened_at, closed_at, average_open_price, average_close_price,
                   open_quantity, close_quantity, leverage, margin_mode, gross_pnl, trading_fee,
                   funding_cash_flow, initial_margin, raw_json::text
            FROM positions ORDER BY closed_at DESC;
            """, connection);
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
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("""
            SELECT record_id, position_id, symbol, amount, settled_at, raw_json::text
            FROM position_funding ORDER BY settled_at;
            """, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var records = new List<PositionFunding>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            records.Add(new PositionFunding(reader.GetString(0), reader.IsDBNull(1) ? null : reader.GetString(1),
                reader.GetString(2), reader.GetDecimal(3), reader.GetFieldValue<DateTimeOffset>(4), reader.GetString(5)));
        return records;
    }

    public async Task TestConnectionAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Database", "schema.postgres.sql");
        if (!File.Exists(path)) throw new FileNotFoundException("PostgreSQL schema file is missing from the application output.", path);
        var statements = (await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false))
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        foreach (var statement in statements)
        {
            await using var command = new NpgsqlCommand(statement, connection);
            command.CommandTimeout = 60;
            await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public async Task<int> ImportPositionsAsync(IEnumerable<PositionRecord> records, CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var inserted = 0;
        foreach (var p in records)
        {
            await using var command = new NpgsqlCommand("""
                INSERT INTO positions(position_id, symbol, side, opened_at, closed_at, average_open_price, average_close_price,
                    open_quantity, close_quantity, leverage, margin_mode, gross_pnl, trading_fee, funding_cash_flow, initial_margin, raw_json)
                VALUES (@position_id, @symbol, @side, @opened_at, @closed_at, @average_open_price, @average_close_price,
                    @open_quantity, @close_quantity, @leverage, @margin_mode, @gross_pnl, @trading_fee, @funding_cash_flow, @initial_margin, @raw_json::jsonb)
                ON CONFLICT (position_id) DO NOTHING;
                """, connection, transaction);
            command.Parameters.AddWithValue("position_id", p.PositionId);
            command.Parameters.AddWithValue("symbol", p.Symbol);
            command.Parameters.AddWithValue("side", p.Side);
            command.Parameters.AddWithValue("opened_at", p.OpenedAt);
            command.Parameters.AddWithValue("closed_at", p.ClosedAt);
            AddNullable(command, "average_open_price", NpgsqlDbType.Numeric, p.AverageOpenPrice);
            AddNullable(command, "average_close_price", NpgsqlDbType.Numeric, p.AverageClosePrice);
            AddNullable(command, "open_quantity", NpgsqlDbType.Numeric, p.OpenQuantity);
            AddNullable(command, "close_quantity", NpgsqlDbType.Numeric, p.CloseQuantity);
            AddNullable(command, "leverage", NpgsqlDbType.Numeric, p.Leverage);
            AddNullable(command, "margin_mode", NpgsqlDbType.Varchar, p.MarginMode);
            AddNullable(command, "gross_pnl", NpgsqlDbType.Numeric, p.GrossPnl);
            AddNullable(command, "trading_fee", NpgsqlDbType.Numeric, p.TradingFee);
            AddNullable(command, "funding_cash_flow", NpgsqlDbType.Numeric, p.FundingFee);
            AddNullable(command, "initial_margin", NpgsqlDbType.Numeric, p.InitialMargin);
            command.Parameters.AddWithValue("raw_json", NpgsqlDbType.Jsonb, p.RawJson);
            inserted += await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return inserted;
    }

    public async Task<int> ImportFillsAsync(IEnumerable<TradeFill> records, CancellationToken cancellationToken = default, IProgress<string>? progress = null)
    {
        var fills = records.ToArray();
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        var inserted = 0;
        const int batchSize = 200;
        for (var offset = 0; offset < fills.Length; offset += batchSize)
        {
            var take = Math.Min(batchSize, fills.Length - offset);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using var cmd = new NpgsqlCommand { Connection = connection, Transaction = transaction };
            var sql = new StringBuilder("INSERT INTO trade_fills(fill_id, order_id, symbol, price, quantity, side, trade_side, fee, fee_coin, executed_at, raw_json) VALUES ");
            for (var i = 0; i < take; i++)
            {
                if (i > 0) sql.Append(',');
                sql.Append($"(@fill_id{i}, @order_id{i}, @symbol{i}, @price{i}, @quantity{i}, @side{i}, @trade_side{i}, @fee{i}, @fee_coin{i}, @executed_at{i}, @raw_json{i}::jsonb)");
                var f = fills[offset + i];
                cmd.Parameters.AddWithValue($"fill_id{i}", f.FillId);
                AddNullable(cmd, $"order_id{i}", NpgsqlDbType.Varchar, f.OrderId);
                cmd.Parameters.AddWithValue($"symbol{i}", f.Symbol);
                cmd.Parameters.AddWithValue($"price{i}", f.Price);
                cmd.Parameters.AddWithValue($"quantity{i}", f.Quantity);
                cmd.Parameters.AddWithValue($"side{i}", f.Side);
                AddNullable(cmd, $"trade_side{i}", NpgsqlDbType.Varchar, f.TradeSide);
                AddNullable(cmd, $"fee{i}", NpgsqlDbType.Numeric, f.Fee);
                AddNullable(cmd, $"fee_coin{i}", NpgsqlDbType.Varchar, f.FeeCoin);
                cmd.Parameters.AddWithValue($"executed_at{i}", f.ExecutedAt);
                cmd.Parameters.AddWithValue($"raw_json{i}", NpgsqlDbType.Jsonb, f.RawJson);
            }
            cmd.CommandText = sql.Append(" ON CONFLICT (fill_id) DO NOTHING;").ToString();
            inserted += await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            progress?.Report($"Neon 成交寫入：{Math.Min(offset + take, fills.Length):N0}/{fills.Length:N0} 筆，已新增 {inserted:N0} 筆。");
        }
        return inserted;
    }

    public async Task<int> ImportFundingAsync(IEnumerable<PositionFunding> records, CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var inserted = 0;
        foreach (var f in records)
        {
            await using var cmd = new NpgsqlCommand("""
                INSERT INTO position_funding(record_id, position_id, symbol, settled_at, amount, raw_json)
                VALUES(@record_id, @position_id, @symbol, @settled_at, @amount, @raw_json::jsonb)
                ON CONFLICT (record_id) DO NOTHING;
                """, connection, transaction);
            cmd.Parameters.AddWithValue("record_id", f.RecordId); AddNullable(cmd, "position_id", NpgsqlDbType.Varchar, f.PositionId);
            cmd.Parameters.AddWithValue("symbol", f.Symbol); cmd.Parameters.AddWithValue("settled_at", f.SettledAt);
            cmd.Parameters.AddWithValue("amount", f.Amount); cmd.Parameters.AddWithValue("raw_json", NpgsqlDbType.Jsonb, f.RawJson);
            inserted += await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return inserted;
    }

    public async Task<int> ImportFundingRatesAsync(IEnumerable<FundingRate> records, CancellationToken cancellationToken = default, IProgress<string>? progress = null)
    {
        var rates = records.ToArray();
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        var inserted = 0;
        const int batchSize = 500;
        for (var offset = 0; offset < rates.Length; offset += batchSize)
        {
            var take = Math.Min(batchSize, rates.Length - offset);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using var cmd = new NpgsqlCommand { Connection = connection, Transaction = transaction };
            var sql = new StringBuilder("INSERT INTO funding_rates(symbol, settled_at, rate, raw_json) VALUES ");
            for (var i = 0; i < take; i++)
            {
                if (i > 0) sql.Append(',');
                sql.Append($"(@symbol{i}, @settled_at{i}, @rate{i}, @raw_json{i}::jsonb)");
                var f = rates[offset + i];
                cmd.Parameters.AddWithValue($"symbol{i}", f.Symbol);
                cmd.Parameters.AddWithValue($"settled_at{i}", f.SettledAt);
                cmd.Parameters.AddWithValue($"rate{i}", f.Rate);
                cmd.Parameters.AddWithValue($"raw_json{i}", NpgsqlDbType.Jsonb, f.RawJson);
            }
            cmd.CommandText = sql.Append(" ON CONFLICT (symbol, settled_at) DO NOTHING;").ToString();
            inserted += await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            progress?.Report($"Neon 市場費率寫入：{Math.Min(offset + take, rates.Length):N0}/{rates.Length:N0} 筆，已新增 {inserted:N0} 筆。");
        }
        return inserted;
    }

    public async Task<IReadOnlyList<FundingRate>> GetFundingRatesAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("""
            SELECT symbol, rate, settled_at, raw_json::text
            FROM funding_rates ORDER BY symbol, settled_at;
            """, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        var rates = new List<FundingRate>();
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
            rates.Add(new FundingRate(reader.GetString(0), reader.GetDecimal(1),
                reader.GetFieldValue<DateTimeOffset>(2), reader.GetString(3)));
        return rates;
    }

    public async Task<int> ImportSnapshotsAsync(IEnumerable<PositionSnapshot> records, CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        var inserted = 0;
        foreach (var s in records)
        {
            await using var cmd = new NpgsqlCommand("""
                INSERT INTO position_snapshots(position_id, symbol, captured_at, leverage, position_value, margin, unrealized_pnl, raw_json)
                VALUES(@position_id, @symbol, @captured_at, @leverage, @position_value, @margin, @unrealized_pnl, @raw_json::jsonb);
                """, connection, transaction);
            AddNullable(cmd, "position_id", NpgsqlDbType.Varchar, s.PositionId); cmd.Parameters.AddWithValue("symbol", s.Symbol);
            cmd.Parameters.AddWithValue("captured_at", s.CapturedAt); AddNullable(cmd, "leverage", NpgsqlDbType.Numeric, s.Leverage);
            AddNullable(cmd, "position_value", NpgsqlDbType.Numeric, s.PositionValue); AddNullable(cmd, "margin", NpgsqlDbType.Numeric, s.Margin);
            AddNullable(cmd, "unrealized_pnl", NpgsqlDbType.Numeric, s.UnrealizedPnl);
            cmd.Parameters.AddWithValue("raw_json", NpgsqlDbType.Jsonb, s.RawJson);
            inserted += await cmd.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
        }
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return inserted;
    }

    public async Task<DashboardSummary> GetDashboardSummaryAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = new NpgsqlCommand("""
            SELECT count(*) AS position_count,
                   count(*) FILTER (WHERE gross_pnl IS NOT NULL AND trading_fee IS NOT NULL AND funding_cash_flow IS NOT NULL) AS pnl_evaluable,
                   sum(gross_pnl - trading_fee + funding_cash_flow) FILTER (WHERE gross_pnl IS NOT NULL AND trading_fee IS NOT NULL AND funding_cash_flow IS NOT NULL) AS net_pnl,
                   count(*) FILTER (WHERE gross_pnl IS NOT NULL AND trading_fee IS NOT NULL AND funding_cash_flow IS NOT NULL AND gross_pnl - trading_fee + funding_cash_flow > 0) AS winners,
                   sum(trading_fee) AS total_fees, count(trading_fee) AS fees_known,
                   sum(funding_cash_flow) AS net_funding, count(funding_cash_flow) AS funding_known
            FROM positions;
            """, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await reader.ReadAsync(cancellationToken).ConfigureAwait(false);
        var count = reader.GetInt64(0);
        var evaluable = reader.GetInt64(1);
        decimal? net = reader.IsDBNull(2) || evaluable != count ? null : reader.GetDecimal(2);
        var winners = reader.GetInt64(3);
        return new DashboardSummary((int)count, (int)evaluable, net, evaluable == 0 ? 0 : winners / (decimal)evaluable * 100m,
            reader.IsDBNull(4) || reader.GetInt64(5) != count ? null : reader.GetDecimal(4),
            reader.IsDBNull(6) || reader.GetInt64(7) != count ? null : reader.GetDecimal(6));
    }

    private static void AddNullable(NpgsqlCommand command, string name, NpgsqlDbType type, object? value)
    {
        command.Parameters.Add(name, type).Value = value ?? DBNull.Value;
    }

    private static string BuildConnectionString(string connectionUri)
    {
        if (!Uri.TryCreate(connectionUri, UriKind.Absolute, out var uri) ||
            (uri.Scheme != "postgresql" && uri.Scheme != "postgres"))
            throw new ArgumentException("Expected a PostgreSQL URI beginning with postgresql:// or postgres://.", nameof(connectionUri));

        var userInfo = uri.UserInfo.Split(':', 2);
        if (userInfo.Length != 2) throw new ArgumentException("PostgreSQL URI must include username and password.", nameof(connectionUri));
        var query = uri.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Select(part => part.Split('=', 2))
            .Where(parts => parts.Length == 2)
            .ToDictionary(parts => Uri.UnescapeDataString(parts[0]), parts => Uri.UnescapeDataString(parts[1]), StringComparer.OrdinalIgnoreCase);

        var builder = new NpgsqlConnectionStringBuilder
        {
            Host = uri.Host,
            Port = uri.IsDefaultPort ? 5432 : uri.Port,
            Username = Uri.UnescapeDataString(userInfo[0]),
            Password = Uri.UnescapeDataString(userInfo[1]),
            Database = Uri.UnescapeDataString(uri.AbsolutePath.Trim('/')),
            SslMode = query.TryGetValue("sslmode", out var sslMode) && Enum.TryParse<SslMode>(sslMode, true, out var mode)
                ? mode : SslMode.Require,
            ChannelBinding = query.TryGetValue("channel_binding", out var binding) && Enum.TryParse<ChannelBinding>(binding, true, out var channelBinding)
                ? channelBinding : ChannelBinding.Prefer,
            Timeout = 20,
            CommandTimeout = 60,
            ApplicationName = "WpfApp1 Bitget Analytics"
        };
        return builder.ConnectionString;
    }
}
