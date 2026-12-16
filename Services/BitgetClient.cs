using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using WpfApp1.Models;

namespace WpfApp1.Services;

/// <summary>Read-only Classic USDT perpetual REST client. No order or account mutation endpoints exist here.</summary>
public sealed class BitgetClient : IDisposable
{
    private readonly HttpClient _http;
    private readonly BitgetCredentials _credentials;
    public BitgetClient(BitgetCredentials credentials, HttpClient? httpClient = null)
    {
        _credentials = credentials with
        {
            ApiKey = credentials.ApiKey.Trim(),
            Secret = credentials.Secret.Trim(),
            Passphrase = credentials.Passphrase.Trim()
        };
        _http = httpClient ?? new HttpClient { BaseAddress = new Uri("https://api.bitget.com"), Timeout = TimeSpan.FromSeconds(25) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("WpfApp1-ReadOnly/1.0");
    }

    public async Task TestConnectionAsync(BitgetAccountApi api, CancellationToken cancellationToken = default)
    {
        if (api == BitgetAccountApi.Unified)
        {
            await SendSignedGetAsync("/api/v3/account/assets", new SortedDictionary<string, string>(), cancellationToken).ConfigureAwait(false);
            return;
        }

        await SendSignedGetAsync("/api/v2/mix/position/all-position",
            new SortedDictionary<string, string> { ["productType"] = "USDT-FUTURES" }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<PositionRecord>> GetHistoryPositionsAsync(DateTimeOffset start, DateTimeOffset end,
        CancellationToken cancellationToken = default, IProgress<string>? progress = null)
    {
        if (end <= start) throw new ArgumentException("End time must be after start time.");
        if (end - start > TimeSpan.FromDays(90)) throw new ArgumentOutOfRangeException(nameof(start), "Classic position history is limited to the latest 3 months. Split older imports into supported windows or import Bitget exports.");
        var result = new List<PositionRecord>();
        string? cursor = null;
        var pageNumber = 0;
        do
        {
            pageNumber++;
            progress?.Report($"倉位歷史：讀取第 {pageNumber} 頁…");
            var query = new SortedDictionary<string, string>
            {
                ["productType"] = "USDT-FUTURES", ["startTime"] = start.ToUnixTimeMilliseconds().ToString(),
                ["endTime"] = end.ToUnixTimeMilliseconds().ToString(), ["limit"] = "100"
            };
            if (!string.IsNullOrEmpty(cursor)) query["idLessThan"] = cursor;
            var path = "/api/v2/mix/position/history-position";
            var json = await SendSignedGetAsync(path, query, cancellationToken).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            EnsureSuccess(doc.RootElement);
            if (!TryGetObject(doc.RootElement, "data", out var data) || !TryGetArray(data, "list", out var list)) break;
            foreach (var item in list.EnumerateArray()) result.Add(MapClassicPosition(item));
            progress?.Report($"倉位歷史：第 {pageNumber} 頁完成，本次 {list.GetArrayLength()} 筆，累計 {result.Count} 筆。");
            cursor = list.GetArrayLength() == 100 && data.TryGetProperty("endId", out var id) ? id.GetString() : null;
            if (cursor is null && list.GetArrayLength() == 100 && list[list.GetArrayLength() - 1].TryGetProperty("endId", out var itemId))
                cursor = itemId.GetString();
        } while (!string.IsNullOrEmpty(cursor));
        return result;
    }

    public async Task<string> GetAccountBillsPageAsync(DateTimeOffset start, DateTimeOffset end,
        string? idLessThan = null, CancellationToken cancellationToken = default)
    {
        var query = new SortedDictionary<string, string>
        {
            ["productType"] = "USDT-FUTURES", ["startTime"] = start.ToUnixTimeMilliseconds().ToString(),
            ["endTime"] = end.ToUnixTimeMilliseconds().ToString(), ["limit"] = "100"
        };
        if (!string.IsNullOrWhiteSpace(idLessThan)) query["idLessThan"] = idLessThan;
        return await SendSignedGetAsync("/api/v2/mix/account/bill", query, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<PositionFunding>> GetFundingHistoryAsync(DateTimeOffset start, DateTimeOffset end,
        CancellationToken cancellationToken = default, IProgress<string>? progress = null)
    {
        if (end <= start || end - start > TimeSpan.FromDays(90))
            throw new ArgumentOutOfRangeException(nameof(end), "Classic account history is limited to the latest 90 days.");
        var funding = new List<PositionFunding>();
        for (var windowStart = start; windowStart < end;)
        {
            var windowEnd = windowStart.AddDays(30) < end ? windowStart.AddDays(30) : end;
            string? cursor = null;
            var pageNumber = 0;
            do
            {
                pageNumber++;
                progress?.Report($"帳戶資金費：{windowStart:yyyy-MM-dd} 至 {windowEnd:yyyy-MM-dd}，第 {pageNumber} 頁…");
                var json = await GetAccountBillsPageAsync(windowStart, windowEnd, cursor, cancellationToken).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(json);
                if (!TryGetObject(doc.RootElement, "data", out var data) || !TryGetArray(data, "bills", out var bills)) break;
                foreach (var bill in bills.EnumerateArray())
                {
                    var businessType = GetString(bill, "businessType");
                    if (!string.Equals(businessType, "contract_settle_fee", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!decimal.TryParse(GetString(bill, "amount"), NumberStyles.Any, CultureInfo.InvariantCulture, out var amount)) continue;
                    if (!long.TryParse(GetString(bill, "cTime"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var millis)) continue;
                    funding.Add(new PositionFunding(GetString(bill, "billId"), null, GetString(bill, "symbol"), amount,
                        DateTimeOffset.FromUnixTimeMilliseconds(millis), bill.GetRawText()));
                }
                progress?.Report($"帳戶資金費：區間頁面完成，累計符合紀錄 {funding.Count} 筆。");
                cursor = bills.GetArrayLength() == 100 && data.TryGetProperty("endId", out var id) ? id.GetString() : null;
            } while (!string.IsNullOrEmpty(cursor));
            windowStart = windowEnd;
        }
        return funding;
    }

    public async Task<string> GetFillHistoryPageAsync(DateTimeOffset start, DateTimeOffset end,
        string? symbol = null, string? idLessThan = null, CancellationToken cancellationToken = default)
    {
        if (end <= start || end - start > TimeSpan.FromDays(7))
            throw new ArgumentOutOfRangeException(nameof(end), "Classic fill-history queries support at most 7 days per request.");
        var query = new SortedDictionary<string, string>
        {
            ["productType"] = "USDT-FUTURES", ["startTime"] = start.ToUnixTimeMilliseconds().ToString(),
            ["endTime"] = end.ToUnixTimeMilliseconds().ToString(), ["limit"] = "100"
        };
        if (!string.IsNullOrWhiteSpace(symbol)) query["symbol"] = symbol;
        if (!string.IsNullOrWhiteSpace(idLessThan)) query["idLessThan"] = idLessThan;
        return await SendSignedGetAsync("/api/v2/mix/order/fill-history", query, cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<TradeFill>> GetFillHistoryAsync(DateTimeOffset start, DateTimeOffset end,
        CancellationToken cancellationToken = default, IProgress<string>? progress = null)
    {
        if (end <= start || end - start > TimeSpan.FromDays(90))
            throw new ArgumentOutOfRangeException(nameof(end), "Classic fill history is limited to the latest 90 days.");
        var fills = new List<TradeFill>();
        for (var windowStart = start; windowStart < end;)
        {
            var windowEnd = windowStart.AddDays(7) < end ? windowStart.AddDays(7) : end;
            var pageNumber = 0;
            string? cursor = null;
            do
            {
                pageNumber++;
                progress?.Report($"歷史成交：{windowStart:yyyy-MM-dd} 至 {windowEnd:yyyy-MM-dd}，第 {pageNumber} 頁…");
                var json = await GetFillHistoryPageAsync(windowStart, windowEnd, idLessThan: cursor,
                    cancellationToken: cancellationToken).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(json);
                if (!TryGetObject(doc.RootElement, "data", out var data) || !TryGetArray(data, "fillList", out var list)) break;
                foreach (var item in list.EnumerateArray()) fills.Add(MapFill(item));
                progress?.Report($"歷史成交：本區間第 {pageNumber} 頁完成，累計 {fills.Count} 筆。");
                cursor = list.GetArrayLength() == 100 && data.TryGetProperty("endId", out var id) ? id.GetString() : null;
            } while (!string.IsNullOrEmpty(cursor));
            windowStart = windowEnd;
        }
        return fills;
    }

    public async Task<string> GetCurrentPositionsAsync(CancellationToken cancellationToken = default) =>
        await SendSignedGetAsync("/api/v2/mix/position/all-position",
            new SortedDictionary<string, string> { ["productType"] = "USDT-FUTURES" }, cancellationToken).ConfigureAwait(false);

    public async Task<IReadOnlyList<OpenPosition>> GetCurrentPositionsMappedAsync(CancellationToken cancellationToken = default)
    {
        var json = await GetCurrentPositionsAsync(cancellationToken).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(json);
        return GetArrayOrEmpty(doc.RootElement, "data").EnumerateArray().Select(MapOpenPosition).ToArray();
    }

    public async Task<IReadOnlyList<FundingRate>> GetMarketFundingRatesAsync(string symbol, DateTimeOffset since,
        CancellationToken cancellationToken = default, IProgress<string>? progress = null)
    {
        var rates = new List<FundingRate>();
        for (var page = 1; page <= 100; page++)
        {
            progress?.Report($"市場費率 {symbol}：讀取第 {page} 頁…");
            var json = await SendPublicGetAsync("/api/v2/mix/market/history-fund-rate", new SortedDictionary<string, string>
            {
                ["symbol"] = symbol, ["productType"] = "USDT-FUTURES", ["pageNo"] = page.ToString(CultureInfo.InvariantCulture), ["pageSize"] = "100"
            }, cancellationToken).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            var items = GetArrayOrEmpty(doc.RootElement, "data");
            progress?.Report($"市場費率 {symbol}：第 {page} 頁回傳 {items.GetArrayLength()} 筆。");
            var oldEnough = false;
            foreach (var item in items.EnumerateArray())
            {
                if (!decimal.TryParse(GetString(item, "fundingRate"), NumberStyles.Any, CultureInfo.InvariantCulture, out var rate) ||
                    !long.TryParse(GetString(item, "fundingTime"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var millis)) continue;
                var settledAt = DateTimeOffset.FromUnixTimeMilliseconds(millis);
                if (settledAt < since) { oldEnough = true; continue; }
                rates.Add(new FundingRate(GetString(item, "symbol"), rate, settledAt, item.GetRawText()));
            }
            if (items.GetArrayLength() < 100 || oldEnough) break;
        }
        return rates;
    }

    public async Task<IReadOnlyList<PositionSnapshot>> GetCurrentPositionSnapshotsAsync(DateTimeOffset capturedAt,
        CancellationToken cancellationToken = default)
    {
        var json = await GetCurrentPositionsAsync(cancellationToken).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(json);
        return GetArrayOrEmpty(doc.RootElement, "data").EnumerateArray().Select(item =>
        {
            var pos = MapOpenPosition(item);
            return new PositionSnapshot(null, pos.Symbol, pos.Side, capturedAt, pos.Leverage, pos.PositionValue, pos.Margin,
                pos.UnrealizedPnl, item.GetRawText());
        }).ToArray();
    }

    public async Task<string> GetMarketFundingRatesAsync(string symbol, CancellationToken cancellationToken = default) =>
        await SendPublicGetAsync("/api/v2/mix/market/history-fund-rate", new SortedDictionary<string, string>
        { ["symbol"] = symbol, ["productType"] = "USDT-FUTURES", ["pageSize"] = "100" }, cancellationToken).ConfigureAwait(false);

    private async Task<string> SendSignedGetAsync(string path, SortedDictionary<string, string> query, CancellationToken ct)
    {
        // Bitget's signature guide requires the raw query string (do not URL-encode it before signing).
        // All query values used here are API identifiers/timestamps, not free-form user text.
        var queryString = string.Join("&", query.OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => $"{kv.Key}={kv.Value}"));
        var requestPath = string.IsNullOrEmpty(queryString) ? path : path + "?" + queryString;
        var timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);
        var prehash = timestamp + "GET" + requestPath;
        using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(_credentials.Secret));
        var signature = Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(prehash)));
        var requestUri = new Uri(_http.BaseAddress ?? new Uri("https://api.bitget.com"), requestPath);
        using var request = new HttpRequestMessage(HttpMethod.Get, requestUri);
        request.Headers.TryAddWithoutValidation("ACCESS-KEY", _credentials.ApiKey);
        request.Headers.TryAddWithoutValidation("ACCESS-SIGN", signature);
        request.Headers.TryAddWithoutValidation("ACCESS-PASSPHRASE", _credentials.Passphrase);
        request.Headers.TryAddWithoutValidation("ACCESS-TIMESTAMP", timestamp);
        request.Headers.TryAddWithoutValidation("locale", "zh-TW");
        return await SendAsync(request, ct).ConfigureAwait(false);
    }

    private async Task<string> SendPublicGetAsync(string path, SortedDictionary<string, string> query, CancellationToken ct)
    {
        var qs = string.Join("&", query.Select(kv => $"{Uri.EscapeDataString(kv.Key)}={Uri.EscapeDataString(kv.Value)}"));
        var requestPath = string.IsNullOrEmpty(qs) ? path : path + "?" + qs;
        using var request = new HttpRequestMessage(HttpMethod.Get, requestPath);
        return await SendAsync(request, ct).ConfigureAwait(false);
    }

    private string GetCanonicalPathAndQuery(string relativePath)
    {
        var baseUri = _http.BaseAddress ?? new Uri("https://api.bitget.com");
        return new Uri(baseUri, relativePath).PathAndQuery;
    }

    private async Task<string> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                if (response.StatusCode == (HttpStatusCode)429 && attempt < 3)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(500 * (attempt + 1)), ct).ConfigureAwait(false);
                    request = CloneRequestAsync(request);
                    continue;
                }
                if (!response.IsSuccessStatusCode)
                {
                    var detail = DescribeApiError(body);
                    var trace = detail.Contains("40009", StringComparison.Ordinal) ? GetSignatureTrace(request) : "";
                    throw new HttpRequestException($"Bitget HTTP {(int)response.StatusCode} ({response.StatusCode}): {detail}{trace}", null, response.StatusCode);
                }
                using var doc = JsonDocument.Parse(body);
                try { EnsureSuccess(doc.RootElement); }
                catch (InvalidOperationException ex) when (ex.Message.Contains("40009", StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(ex.Message + GetSignatureTrace(request), ex);
                }
                return body;
            }
            catch (HttpRequestException ex) when (attempt < 2 && ex.StatusCode is null)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(300 * (attempt + 1)), ct).ConfigureAwait(false);
                request = CloneRequestAsync(request);
            }
        }
    }

    private static string GetSignatureTrace(HttpRequestMessage request)
    {
        if (!request.Headers.TryGetValues("ACCESS-TIMESTAMP", out var timestampValues)) return "";
        var timestamp = timestampValues.FirstOrDefault() ?? "";
        var uri = request.RequestUri!;
        var pathAndQuery = uri.IsAbsoluteUri ? uri.PathAndQuery : uri.OriginalString;
        return $"\n簽章診斷（不含金鑰）：GET {pathAndQuery}; timestamp={timestamp}";
    }

    private HttpRequestMessage CloneRequestAsync(HttpRequestMessage old)
    {
        var clone = new HttpRequestMessage(old.Method, old.RequestUri);
        foreach (var header in old.Headers) clone.Headers.TryAddWithoutValidation(header.Key, header.Value);
        if (clone.Headers.Contains("ACCESS-TIMESTAMP"))
        {
            clone.Headers.Remove("ACCESS-TIMESTAMP");
            clone.Headers.Remove("ACCESS-SIGN");
            var timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture);
            var oldUri = old.RequestUri!;
            var pathAndQuery = oldUri.IsAbsoluteUri ? oldUri.PathAndQuery : GetCanonicalPathAndQuery(oldUri.OriginalString);
            using var hmac = new HMACSHA256(Encoding.UTF8.GetBytes(_credentials.Secret));
            var signature = Convert.ToBase64String(hmac.ComputeHash(Encoding.UTF8.GetBytes(timestamp + "GET" + pathAndQuery)));
            clone.Headers.TryAddWithoutValidation("ACCESS-TIMESTAMP", timestamp);
            clone.Headers.TryAddWithoutValidation("ACCESS-SIGN", signature);
        }
        return clone;
    }

    private static void EnsureSuccess(JsonElement root)
    {
        if (!root.TryGetProperty("code", out var code) || code.GetString() != "00000")
        {
            var errorCode = root.TryGetProperty("code", out var codeValue) ? codeValue.ToString() : "unknown";
            var message = root.TryGetProperty("msg", out var msgValue) ? msgValue.ToString() : "No error message returned";
            throw new InvalidOperationException($"Bitget API error {errorCode}: {message}");
        }
    }

    private static string DescribeApiError(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            var code = root.TryGetProperty("code", out var codeValue) ? codeValue.ToString() : "unknown";
            var message = root.TryGetProperty("msg", out var messageValue) ? messageValue.ToString() : "No error message returned";
            return $"API code {code}: {message}";
        }
        catch (JsonException)
        {
            return body.Length > 300 ? body[..300] : body;
        }
    }

    private static PositionRecord MapClassicPosition(JsonElement x)
    {
        string Str(string name) => x.TryGetProperty(name, out var value) ? value.ToString() : "";
        decimal? Num(string name) => decimal.TryParse(Str(name), NumberStyles.Any, CultureInfo.InvariantCulture, out var n) ? n : null;
        DateTimeOffset Time(string name) => long.TryParse(Str(name), out var ms) ? DateTimeOffset.FromUnixTimeMilliseconds(ms) : DateTimeOffset.MinValue;
        var openFee = Num("openFee");
        var closeFee = Num("closeFee");
        decimal? tradingFee = openFee is null && closeFee is null ? null : Math.Abs((openFee ?? 0) + (closeFee ?? 0));
        return new PositionRecord(Str("positionId"), Str("symbol"), Str("holdSide"), Time("ctime"), Time("utime"),
            Num("openAvgPrice"), Num("closeAvgPrice"), Num("openTotalPos"), Num("closeTotalPos"), null,
            Str("marginMode"), Num("pnl"), tradingFee, Num("totalFunding"),
            null, x.GetRawText());
    }

    private static TradeFill MapFill(JsonElement x)
    {
        decimal? Parse(string value) => decimal.TryParse(value, NumberStyles.Any, CultureInfo.InvariantCulture, out var n) ? n : null;
        var feeDetails = x.TryGetProperty("feeDetail", out var details) && details.ValueKind == JsonValueKind.Array
            ? details.EnumerateArray().ToArray() : [];
        var fee = feeDetails.FirstOrDefault(d => string.Equals(GetString(d, "feeCoin"), "USDT", StringComparison.OrdinalIgnoreCase));
        if (fee.ValueKind == JsonValueKind.Undefined && feeDetails.Length > 0) fee = feeDetails[0];
        var feeAmount = fee.ValueKind == JsonValueKind.Undefined ? null : Parse(GetString(fee, "totalFee"));
        var feeCoin = fee.ValueKind == JsonValueKind.Undefined ? null : GetString(fee, "feeCoin");
        long.TryParse(GetString(x, "cTime"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var millis);
        return new TradeFill(GetString(x, "tradeId"), GetString(x, "orderId"), GetString(x, "symbol"),
            Parse(GetString(x, "price")) ?? 0, Parse(GetString(x, "baseVolume")) ?? 0, GetString(x, "side"),
            GetString(x, "tradeSide"), feeAmount is null ? null : Math.Abs(feeAmount.Value), feeCoin,
            millis == 0 ? DateTimeOffset.MinValue : DateTimeOffset.FromUnixTimeMilliseconds(millis), x.GetRawText());
    }

    private static OpenPosition MapOpenPosition(JsonElement x)
    {
        decimal? Num(string name) => decimal.TryParse(GetString(x, name), NumberStyles.Any, CultureInfo.InvariantCulture, out var n) ? n : null;
        var quantity = Num("total");
        var mark = Num("markPrice");
        return new OpenPosition(GetString(x, "symbol"), GetString(x, "holdSide"), Num("openPriceAvg"), mark,
            PositionCalculator.PositionValue(quantity, mark), Num("leverage"), Num("marginSize"), Num("unrealizedPL"),
            Num("liquidationPrice"), x.GetRawText());
    }

    private static string GetString(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) ? value.ToString() : "";

    private static JsonElement GetArrayOrEmpty(JsonElement parent, string property) =>
        TryGetArray(parent, property, out var array) ? array : EmptyArray;

    private static readonly JsonElement EmptyArray = JsonDocument.Parse("[]").RootElement.Clone();

    private static bool TryGetArray(JsonElement parent, string property, out JsonElement array)
    {
        array = default;
        return parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(property, out array) &&
               array.ValueKind == JsonValueKind.Array;
    }

    private static bool TryGetObject(JsonElement parent, string property, out JsonElement value)
    {
        value = default;
        return parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(property, out value) &&
               value.ValueKind == JsonValueKind.Object;
    }

    public void Dispose() => _http.Dispose();
}
