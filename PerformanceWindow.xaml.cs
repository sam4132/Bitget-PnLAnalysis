using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using LiveChartsCore.SkiaSharpView.WPF;
using SkiaSharp;
using WpfApp1.Database;
using WpfApp1.Models;

namespace WpfApp1;

public sealed record SymbolPerformance(string Symbol, int PositionCount, int EvaluableCount, decimal? NetPnl,
    decimal? AverageRoi, decimal? WinRate, decimal? AverageWin, decimal? AverageLoss,
    decimal? TradingFees);
public sealed record BehaviorPerformance(string Group, int PositionCount, int EvaluableCount,
    decimal? NetPnl, decimal? AverageRoiPercent, decimal? WinRatePercent, double AverageHoldingHours);
public sealed record FundingPerformance(string AccountName, int RecordCount, decimal Received, decimal Paid, decimal Net);
public sealed record MarketRatePerformance(string CloseRateBand, int PositionCount, int PnlEvaluableCount,
    decimal? CloseSettlementRatePercent, decimal? TotalNetPnl, decimal? WinRatePercent,
    double AverageHoldingHours);

public partial class PerformanceView : UserControl
{
    private readonly IAnalyticsStore _store;
    private IReadOnlyList<PositionRecord> _positions = [];
    private IReadOnlyList<FundingRate> _fundingRates = [];
    private IReadOnlyList<PositionFunding> _fundingBills = [];
    private IReadOnlyDictionary<string, string> _accountNames = new Dictionary<string, string>();

    public PerformanceView(IAnalyticsStore store)
    {
        InitializeComponent();
        _store = store;
        Loaded += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        ReloadButton.IsEnabled = false;
        CoverageText.Text = "正在載入資料…";
        try
        {
            _positions = (await _store.GetPositionsAsync()).Select(p => p with
            {
                OpenedAt = p.OpenedAt.ToLocalTime(),
                ClosedAt = p.ClosedAt.ToLocalTime()
            }).ToArray();
            _fundingRates = await _store.GetFundingRatesAsync();
            _fundingBills = await _store.GetFundingAsync();
            _accountNames = Services.AppSettings.Load().EffectiveAccounts.ToDictionary(a => a.Id, a => a.Name);
            RefreshAnalysis();
        }
        catch (Exception ex)
        {
            CoverageText.Text = "分析資料讀取失敗：" + ex.Message;
        }
        finally
        {
            ReloadButton.IsEnabled = true;
        }
    }

    private void RefreshAnalysis()
    {
        var today = DateTime.Today;
        var preset = (PeriodBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "all";
        DateTime? from = preset switch
        {
            "week" => today.AddDays(-6),
            "month" => today.AddMonths(-1),
            "custom" => FromDatePicker.SelectedDate?.Date,
            _ => null
        };
        DateTime? to = preset switch
        {
            "custom" => ToDatePicker.SelectedDate?.Date,
            "all" => null,
            _ => today
        };
        var positions = _positions.Where(p =>
            (!from.HasValue || p.ClosedAt.Date >= from.Value) &&
            (!to.HasValue || p.ClosedAt.Date <= to.Value)).ToArray();
        var bills = _fundingBills.Where(f =>
            (!from.HasValue || f.SettledAt.ToLocalTime().Date >= from.Value) &&
            (!to.HasValue || f.SettledAt.ToLocalTime().Date <= to.Value)).ToArray();
        var complete = positions.Where(p => p.NetPnl.HasValue).ToArray();
        EvaluableValue.Text = $"{complete.Length:N0} / {positions.Length:N0}";
        NetValue.Text = complete.Length == positions.Length && complete.Length > 0
            ? $"{complete.Sum(p => p.NetPnl!.Value):N2} USDT"
            : complete.Length == 0 ? (positions.Length == 0 ? "—" : "資料不足") : $"部分資料 {complete.Sum(p => p.NetPnl!.Value):N2}";
        WinRateValue.Text = complete.Length == 0 ? "—" : $"{complete.Count(p => p.NetPnl > 0) / (decimal)complete.Length:P1}";
        RangeText.Text = positions.Length == 0 && bills.Length == 0 ? "此期間沒有資料" :
            (from?.ToString("yyyy-MM-dd") ?? "最早") + " 至 " + (to?.ToString("yyyy-MM-dd") ?? "今天");
        CoverageText.Text = $"完整交易成本 {complete.Length:N0} 筆；缺少毛利或手續費 {positions.Length - complete.Length:N0} 筆。資金費帳單 {bills.Length:N0} 筆，按結算時間篩選。";

        var symbols = BuildSymbolSummary(positions);
        var directions = BuildBehaviorSummary(positions, p => DirectionName(p.Side));
        var weekdays = BuildBehaviorSummary(positions, p => WeekdayName(p.ClosedAt.DayOfWeek));
        var sessions = BuildBehaviorSummary(positions, p => SessionName(p.ClosedAt.Hour));
        var leverages = BuildLeverageSummary(positions);
        var durations = BuildBehaviorSummary(positions, p => DurationBand(p.HoldingDuration));
        var funding = BuildFundingSummary(bills, _accountNames);
        SymbolsGrid.ItemsSource = symbols;
        DirectionGrid.ItemsSource = directions;
        WeekdayGrid.ItemsSource = weekdays;
        SessionGrid.ItemsSource = sessions;
        LeverageGrid.ItemsSource = leverages;
        DurationGrid.ItemsSource = durations;
        FundingGrid.ItemsSource = funding;
        var rateAnalysis = BuildMarketRateSummary(positions, _fundingRates);
        MarketRateGrid.ItemsSource = rateAnalysis.Summary;
        var rateCoverage = rateAnalysis.MatchedPositions;
        CoverageText.Text += $" 平均 ROI 可計算 {positions.Count(p => p.RoiPercent.HasValue):N0} / {positions.Length:N0} 筆；歷史槓桿缺失 {positions.Count(p => !p.Leverage.HasValue):N0} 筆。費率可分類 {rateCoverage:N0} / {positions.Length:N0} 筆。";
        SetGroupedChart(SymbolChart, symbols.Select(x => (x.Symbol, x.NetPnl, x.PositionCount)));
        SetGroupedChart(DirectionChart, directions.Select(x => (x.Group, x.NetPnl, x.PositionCount)));
        SetGroupedChart(WeekdayChart, weekdays.Select(x => (x.Group, x.NetPnl, x.PositionCount)));
        SetGroupedChart(SessionChart, sessions.Select(x => (x.Group, x.NetPnl, x.PositionCount)));
        SetGroupedChart(LeverageChart, leverages.Select(x => (x.Group, x.NetPnl, x.PositionCount)));
        SetGroupedChart(DurationChart, durations.Select(x => (x.Group, x.NetPnl, x.PositionCount)));
        SetNetPnlChart(FundingChart, funding.Select(x => (x.AccountName, (decimal?)x.Net)), "帳戶資金費淨收支");
        SetNetPnlChart(MarketRateChart, rateAnalysis.Summary.Select(x => (x.CloseRateBand, x.TotalNetPnl)));
    }

    private void PeriodBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (FromDatePicker is null || ToDatePicker is null) return;
        var custom = (PeriodBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() == "custom";
        FromDatePicker.IsEnabled = custom;
        ToDatePicker.IsEnabled = custom;
        if (_positions.Count > 0 && !custom) RefreshAnalysis();
    }

    private void ApplyPeriodButton_Click(object sender, RoutedEventArgs e)
    {
        if ((PeriodBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() == "custom")
        {
            if (!FromDatePicker.SelectedDate.HasValue || !ToDatePicker.SelectedDate.HasValue)
            {
                RangeText.Text = "請選擇起始日與結束日";
                return;
            }
            if (FromDatePicker.SelectedDate.Value.Date > ToDatePicker.SelectedDate.Value.Date)
            {
                RangeText.Text = "起始日不能晚於結束日";
                return;
            }
        }
        RefreshAnalysis();
    }

    private static IReadOnlyList<SymbolPerformance> BuildSymbolSummary(IReadOnlyList<PositionRecord> positions) =>
        positions.GroupBy(p => p.Symbol, StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                var all = group.ToArray();
                var complete = all.Where(p => p.NetPnl.HasValue).ToArray();
                var wins = complete.Where(p => p.NetPnl > 0).Select(p => p.NetPnl!.Value).ToArray();
                var losses = complete.Where(p => p.NetPnl < 0).Select(p => p.NetPnl!.Value).ToArray();
                var rois = all.Where(p => p.RoiPercent.HasValue).Select(p => p.RoiPercent!.Value).ToArray();
                return new SymbolPerformance(group.Key, all.Length, complete.Length,
                    complete.Length == all.Length && complete.Length > 0 ? complete.Sum(p => p.NetPnl!.Value) : null,
                    rois.Length == 0 ? null : rois.Average(),
                    complete.Length == 0 ? null : complete.Count(p => p.NetPnl > 0) / (decimal)complete.Length * 100m,
                    wins.Length == 0 ? null : wins.Average(), losses.Length == 0 ? null : losses.Average(),
                    all.All(p => p.TradingFee.HasValue) ? all.Sum(p => p.TradingFee!.Value) : null);
            })
            .OrderByDescending(x => x.NetPnl ?? decimal.MinValue)
            .ThenBy(x => x.Symbol, StringComparer.OrdinalIgnoreCase)
            .ToArray();

    private static IReadOnlyList<BehaviorPerformance> BuildBehaviorSummary(
        IReadOnlyList<PositionRecord> positions, Func<PositionRecord, string> category) =>
        positions.GroupBy(category)
            .Select(group =>
            {
                var all = group.ToArray();
                var complete = all.Where(p => p.NetPnl.HasValue).ToArray();
                var roi = all.Where(p => p.RoiPercent.HasValue).Select(p => p.RoiPercent!.Value).ToArray();
                return new BehaviorPerformance(group.Key, all.Length, complete.Length,
                    complete.Length == all.Length && complete.Length > 0 ? complete.Sum(p => p.NetPnl!.Value) : null,
                    roi.Length == 0 ? null : roi.Average(),
                    complete.Length == 0 ? null : complete.Count(p => p.NetPnl > 0) / (decimal)complete.Length * 100m,
                    all.Length == 0 ? 0 : all.Average(p => p.HoldingDuration.TotalHours));
            })
            .OrderBy(x => x.Group, StringComparer.OrdinalIgnoreCase)
            .ToArray();

    private static IReadOnlyList<BehaviorPerformance> BuildLeverageSummary(IReadOnlyList<PositionRecord> positions)
    {
        var known = BuildBehaviorSummary(positions.Where(p => p.Leverage.HasValue).ToArray(),
            p => LeverageBand(p.Leverage!.Value)).ToList();
        var missing = positions.Where(p => !p.Leverage.HasValue).ToArray();
        if (missing.Length > 0)
            known.Add(new BehaviorPerformance("槓桿未提供（歷史資料）", missing.Length,
                missing.Count(p => p.NetPnl.HasValue), null, null, null,
                missing.Average(p => p.HoldingDuration.TotalHours)));
        return known;
    }

    private static IReadOnlyList<FundingPerformance> BuildFundingSummary(
        IReadOnlyList<PositionFunding> bills, IReadOnlyDictionary<string, string> accountNames) =>
        bills.GroupBy(b => AccountIdFromBillId(b.RecordId), StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                var amounts = group.Select(b => b.Amount).ToArray();
                var accountId = group.Key;
                return new FundingPerformance(accountNames.TryGetValue(accountId, out var name) ? name : "未分類／舊帳單",
                    amounts.Length, amounts.Where(a => a > 0).Sum(), Math.Abs(amounts.Where(a => a < 0).Sum()), amounts.Sum());
            })
            .OrderBy(x => x.AccountName, StringComparer.OrdinalIgnoreCase)
            .ToArray();

    private static string AccountIdFromBillId(string recordId)
    {
        var separator = recordId.IndexOf('_');
        return separator > 0 ? recordId[..separator] : "";
    }

    private static (IReadOnlyList<MarketRatePerformance> Summary, int MatchedPositions) BuildMarketRateSummary(
        IReadOnlyList<PositionRecord> positions, IReadOnlyList<FundingRate> rates)
    {
        var bySymbol = rates.GroupBy(r => NormalizeSymbol(r.Symbol), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.OrderBy(r => r.SettledAt).ToArray(), StringComparer.OrdinalIgnoreCase);
        var matches = new List<(PositionRecord Position, decimal CloseRate)>();
        foreach (var position in positions)
        {
            if (!bySymbol.TryGetValue(NormalizeSymbol(position.Symbol), out var symbolRates)) continue;
            // Select the most recent settlement at or before close. A close exactly at 04:00
            // therefore matches that symbol's 04:00 settlement record.
            var closeRate = symbolRates.LastOrDefault(r => r.SettledAt <= position.ClosedAt);
            if (closeRate is not null) matches.Add((position, closeRate.Rate));
        }

        var buckets = new (string Label, decimal Min, decimal Max)[]
        {
            ("-0.8% ~ -1.0%", -0.01m, -0.008m),
            ("-1.0% ~ -1.1%", -0.011m, -0.01m),
            ("-1.1% ~ -1.3%", -0.013m, -0.011m),
            ("-1.3% ~ -1.5%", -0.015m, -0.013m),
            ("-1.5% ~ -1.9%", -0.019m, -0.015m),
            ("-1.9% ~ -2.0%", -0.02m, -0.019m)
        };
        var summary = matches
            .Select(match => (match.Position, match.CloseRate,
                Bucket: buckets.FirstOrDefault(b => match.CloseRate >= b.Min && match.CloseRate <= b.Max)))
            .Where(x => x.Bucket.Label is not null)
            .GroupBy(x => x.Bucket.Label)
            .Select(group =>
            {
                var all = group.ToArray();
                var complete = all.Where(x => x.Position.NetPnl.HasValue).ToArray();
                return new MarketRatePerformance(group.Key, all.Length, complete.Length,
                    all.Average(x => x.CloseRate * 100m),
                    complete.Length == all.Length && complete.Length > 0 ? complete.Sum(x => x.Position.NetPnl!.Value) : null,
                    complete.Length == 0 ? null : complete.Count(x => x.Position.NetPnl > 0) / (decimal)complete.Length * 100m,
                    all.Average(x => x.Position.HoldingDuration.TotalHours));
            })
            .OrderBy(x => Array.FindIndex(buckets, b => b.Label == x.CloseRateBand))
            .ToArray();
        if (summary.Length == 0 && positions.Count > 0)
            summary = [new MarketRatePerformance("沒有可用的市場費率紀錄", positions.Count, 0, null, null, null, 0)];
        return (summary, summary.Sum(x => x.PositionCount));
    }

    private static string NormalizeSymbol(string symbol) => symbol.Trim().ToUpperInvariant()
        .Replace("_UMCBL", "", StringComparison.Ordinal)
        .Replace("_DMCBL", "", StringComparison.Ordinal)
        .Replace("_CMCBL", "", StringComparison.Ordinal);

    private static string WeekdayName(DayOfWeek day) => day switch
    {
        DayOfWeek.Monday => "星期一", DayOfWeek.Tuesday => "星期二", DayOfWeek.Wednesday => "星期三",
        DayOfWeek.Thursday => "星期四", DayOfWeek.Friday => "星期五", DayOfWeek.Saturday => "星期六",
        _ => "星期日"
    };

    private static string DirectionName(string side) => side.Trim().ToLowerInvariant() switch
    {
        "long" => "Long（做多）",
        "short" => "Short（做空）",
        _ => $"其他（{side}）"
    };

    private static string SessionName(int hour)
    {
        var start = hour / 4 * 4;
        return $"{start:00}:00~~{start + 3:00}:59";
    }

    private static string LeverageBand(decimal leverage) => leverage switch
    {
        <= 2 => "≤ 2x", <= 5 => "> 2x–5x", <= 10 => "> 5x–10x", _ => "> 10x"
    };

    private static string DurationBand(TimeSpan duration) => duration.TotalHours switch
    {
        < 1 => "1 小時內", < 6 => "1–6 小時", < 24 => "6–24 小時", < 72 => "1–3 天", _ => "超過 3 天"
    };

    private static void SetNetPnlChart(CartesianChart chart, IEnumerable<(string Label, decimal? Value)> data,
        string seriesName = "淨損益（USDT）")
    {
        var rows = data.Where(x => x.Value.HasValue).ToArray();
        var labels = rows.Select(x => x.Label).ToArray();
        chart.Series = new ISeries[]
        {
            new ColumnSeries<double>
            {
                Name = seriesName,
                Values = rows.Select(x => (double)x.Value!.Value).ToArray(),
                Fill = new SolidColorPaint(SKColors.RoyalBlue),
                MaxBarWidth = 32
            }
        };
        chart.XAxes = new[] { new Axis { Labels = labels, LabelsRotation = labels.Length > 8 ? 35 : 0 } };
        chart.YAxes = new[] { new Axis { Labeler = value => value.ToString("N0", CultureInfo.CurrentCulture) } };
    }

    private static void SetGroupedChart(CartesianChart chart, IEnumerable<(string Label, decimal? Pnl, int Count)> data)
    {
        var rows = data.ToArray();
        var usePnl = rows.Any(x => x.Pnl.HasValue);
        SetNetPnlChart(chart, rows.Select(x => (x.Label, usePnl ? x.Pnl : x.Count)),
            usePnl ? "淨損益（USDT）" : "倉位數（成本資料不足時顯示）");
    }

    private async void ReloadButton_Click(object sender, RoutedEventArgs e) => await LoadAsync();

}
