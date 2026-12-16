using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Shapes;
using System.Globalization;
using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using SkiaSharp;
using WpfApp1.Database;
using WpfApp1.Models;
using WpfApp1.Services;

namespace WpfApp1
{
    /// <summary>
    /// Interaction logic for MainWindow.xaml
    /// </summary>
    public partial class MainWindow : Window
    {
        private SyncLogWindow? _syncLogWindow;
        private IReadOnlyList<PositionRecord> _dashboardPositions = [];
        private IReadOnlyList<PositionFunding> _dashboardFunding = [];
        public MainWindow()
        {
            InitializeComponent();
            try
            {
                var settings = AppSettings.Load();
                ConnectionStatusText.Text = settings.EffectiveAccounts.Count == 0
                    ? "尚未設定" : "已設定 " + settings.EffectiveAccounts.Count + " 個帳號";
            }
            catch
            {
                ConnectionStatusText.Text = "設定需重新輸入";
            }
        }

        private void SettingsButton_Click(object sender, RoutedEventArgs e)
        {
            AppSettings current;
            try { current = AppSettings.Load(); }
            catch { current = AppSettings.Empty; }
            var dialog = new SettingsWindow(current) { Owner = this };
            if (dialog.ShowDialog() == true)
                ConnectionStatusText.Text = dialog.Settings.EffectiveAccounts.Count == 0
                    ? "尚未設定" : "已設定 " + dialog.Settings.EffectiveAccounts.Count + " 個帳號";
        }

        private void TradeRecordsButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var settings = AppSettings.Load();
                if (string.IsNullOrWhiteSpace(settings.SqlConnectionString))
                {
                    SyncMessageText.Text = "請先在設定視窗輸入資料庫連線資訊。";
                    return;
                }
                PageHost.Content = new TradesView(AnalyticsStoreFactory.Create(settings.SqlConnectionString));
                PageHost.Visibility = Visibility.Visible;
                DashboardView.Visibility = Visibility.Collapsed;
                SetNavigationSelection(TradeRecordsButton);
            }
            catch (Exception ex)
            {
                SyncMessageText.Text = "無法開啟交易紀錄：" + ex.Message;
            }
        }

        private void PerformanceButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var settings = AppSettings.Load();
                if (string.IsNullOrWhiteSpace(settings.SqlConnectionString))
                {
                    SyncMessageText.Text = "請先在設定視窗輸入資料庫連線資訊。";
                    return;
                }
                PageHost.Content = new PerformanceView(AnalyticsStoreFactory.Create(settings.SqlConnectionString));
                PageHost.Visibility = Visibility.Visible;
                DashboardView.Visibility = Visibility.Collapsed;
                SetNavigationSelection(PerformanceButton);
            }
            catch (Exception ex)
            {
                SyncMessageText.Text = "無法開啟績效分析：" + ex.Message;
            }
        }

        private void DashboardButton_Click(object sender, RoutedEventArgs e)
        {
            PageHost.Content = null;
            PageHost.Visibility = Visibility.Collapsed;
            DashboardView.Visibility = Visibility.Visible;
            SetNavigationSelection(DashboardButton);
        }

        private void SetNavigationSelection(Button selected)
        {
            foreach (var button in new[] { DashboardButton, TradeRecordsButton, PerformanceButton })
            {
                var isSelected = ReferenceEquals(button, selected);
                button.Background = new System.Windows.Media.SolidColorBrush(
                    (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(isSelected ? "#26344A" : "Transparent"));
                button.Foreground = new System.Windows.Media.SolidColorBrush(
                    (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(isSelected ? "#FFFFFF" : "#C4CDDA"));
            }
        }

        private void SyncLogButton_Click(object sender, RoutedEventArgs e)
        {
            if (_syncLogWindow is null || !_syncLogWindow.IsLoaded)
            {
                _syncLogWindow = new SyncLogWindow { Owner = this };
                _syncLogWindow.Closed += (_, _) => _syncLogWindow = null;
            }
            _syncLogWindow.Show();
            _syncLogWindow.Activate();
        }

        private async void Window_Loaded(object sender, RoutedEventArgs e)
        {
            try
            {
                var settings = AppSettings.Load();
                if (!string.IsNullOrWhiteSpace(settings.SqlConnectionString))
                    await LoadDashboardAsync(AnalyticsStoreFactory.Create(settings.SqlConnectionString));
            }
            catch
            {
                // First launch or an uninitialized database: keep the empty dashboard visible.
            }
        }

        private async void SyncButton_Click(object sender, RoutedEventArgs e)
        {
            AppSettings settings;
            try { settings = AppSettings.Load(); }
            catch (Exception ex)
            {
                SyncMessageText.Text = "無法讀取加密設定，請重新儲存連線設定：" + ex.Message;
                return;
            }

            var accounts = settings.EffectiveAccounts;
            if (accounts.Count == 0)
            {
                SyncMessageText.Text = "請先在設定中新增至少一個 Bitget 帳號。";
                return;
            }
            if (string.IsNullOrWhiteSpace(settings.SqlConnectionString))
            {
                SyncMessageText.Text = "請先設定 Bitget API 憑證與 SQL Server 連線字串。";
                return;
            }

            SyncButton.IsEnabled = false;
            SyncLogButton_Click(this, new RoutedEventArgs());
            void Log(string message)
            {
                _syncLogWindow?.AddEntry(message);
                SyncMessageText.Text = message;
            }
            var progress = new Progress<string>(Log);
            var timer = System.Diagnostics.Stopwatch.StartNew();
            Log("開始同步 " + accounts.Count + " 個 Bitget 帳號的最近 89 天資料。");
            try
            {
                var end = DateTimeOffset.UtcNow;
                var start = end.AddDays(-89);
                var positions = new List<PositionRecord>();
                var fills = new List<TradeFill>();
                var funding = new List<PositionFunding>();
                var snapshots = new List<PositionSnapshot>();
                for (var accountIndex = 0; accountIndex < accounts.Count; accountIndex++)
                {
                    var account = accounts[accountIndex];
                    if (account.AccountApi != BitgetAccountApi.Classic)
                        throw new InvalidOperationException("帳號「" + account.Name + "」使用 UTA；歷史同步目前只支援 Classic。");
                    Log("帳號 " + (accountIndex + 1) + "/" + accounts.Count + "：" + account.Name + "，讀取倉位…");
                    using var client = new BitgetClient(account.Credentials);
                    var accountPositions = await client.GetHistoryPositionsAsync(start, end, progress: progress);
                    positions.AddRange(accountPositions.Select(p => p with { PositionId = account.Id + "_" + p.PositionId }));
                    Log(account.Name + " 倉位 " + accountPositions.Count + " 筆，讀取成交…");
                    var accountFills = await client.GetFillHistoryAsync(start, end, progress: progress);
                    fills.AddRange(accountFills.Select(f => f with { FillId = account.Id + "_" + f.FillId, OrderId = account.Id + "_" + f.OrderId }));
                    Log(account.Name + " 成交 " + accountFills.Count + " 筆，讀取實際資金費…");
                    var accountFunding = await client.GetFundingHistoryAsync(start, end, progress: progress);
                    funding.AddRange(accountFunding.Select(f => f with { RecordId = account.Id + "_" + f.RecordId }));
                    snapshots.AddRange(await client.GetCurrentPositionSnapshotsAsync(DateTimeOffset.UtcNow));
                    Log(account.Name + " 資金費 " + accountFunding.Count + " 筆、持倉快照完成。");
                }
                Log("所有帳號 API 讀取完成。");
                var symbols = positions.Select(p => p.Symbol).Concat(fills.Select(f => f.Symbol))
                    .Where(s => !string.IsNullOrWhiteSpace(s)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                var rates = new List<FundingRate>();
                for (var i = 0; i < symbols.Length; i++)
                {
                    var symbol = symbols[i];
                    Log($"讀取市場資金費率 {i + 1}/{symbols.Length}：{symbol}…");
                    using var marketClient = new BitgetClient(accounts[0].Credentials);
                    var symbolRates = await marketClient.GetMarketFundingRatesAsync(symbol, start, progress: progress);
                    rates.AddRange(symbolRates);
                    Log($"{symbol} 完成，取得 {symbolRates.Count:N0} 筆費率；累計耗時 {timer.Elapsed:mm\\:ss}。");
                }
                Log($"目前持倉快照 {snapshots.Count:N0} 筆。開始寫入資料庫…");
                var store = AnalyticsStoreFactory.Create(settings.SqlConnectionString);
                Log("確認／更新資料庫結構…");
                await store.InitializeAsync();
                Log($"開始寫入倉位 {positions.Count:N0} 筆…");
                var inserted = await store.ImportPositionsAsync(positions);
                Log($"倉位寫入完成，新增 {inserted:N0} 筆。開始分批寫入成交 {fills.Count:N0} 筆…");
                var insertedFills = await store.ImportFillsAsync(fills, progress: progress);
                Log($"成交寫入完成，新增 {insertedFills:N0} 筆。開始寫入實際資金費 {funding.Count:N0} 筆…");
                var insertedFunding = await store.ImportFundingAsync(funding);
                Log($"實際資金費寫入完成，新增 {insertedFunding:N0} 筆。開始寫入市場費率 {rates.Count:N0} 筆…");
                var insertedRates = await store.ImportFundingRatesAsync(rates, progress: progress);
                Log($"市場費率寫入完成，新增 {insertedRates:N0} 筆。開始寫入持倉快照 {snapshots.Count:N0} 筆…");
                var insertedSnapshots = await store.ImportSnapshotsAsync(snapshots);
                Log("資料庫匯入完成，正在更新總覽…");
                await LoadDashboardAsync(store);
                Log($"同步完成，耗時 {timer.Elapsed:mm\\:ss}。新增倉位 {inserted:N0}、成交 {insertedFills:N0}、實際資金費 {insertedFunding:N0}、市場費率 {insertedRates:N0}、持倉快照 {insertedSnapshots:N0} 筆；重複資料已略過。");
            }
            catch (Exception ex)
            {
                Log($"同步失敗（耗時 {timer.Elapsed:mm\\:ss}）：{ex}");
            }
            finally
            {
                SyncButton.IsEnabled = true;
            }
        }

        private async Task LoadDashboardAsync(IAnalyticsStore store)
        {
            _dashboardPositions = (await store.GetPositionsAsync()).Select(p => p with
            {
                OpenedAt = p.OpenedAt.ToLocalTime(),
                ClosedAt = p.ClosedAt.ToLocalTime()
            }).ToArray();
            _dashboardFunding = await store.GetFundingAsync();
            RefreshDashboard();
        }

        private void RefreshDashboard()
        {
            var today = DateTime.Today;
            var preset = (DashboardPeriodBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "all";
            DateTime? from = preset switch
            {
                "week" => today.AddDays(-6),
                "month" => today.AddMonths(-1),
                "custom" => DashboardFromDate.SelectedDate?.Date,
                _ => null
            };
            DateTime? to = preset switch
            {
                "custom" => DashboardToDate.SelectedDate?.Date,
                "all" => null,
                _ => today
            };
            var selected = _dashboardPositions.Where(p =>
                (!from.HasValue || p.ClosedAt.Date >= from.Value) &&
                (!to.HasValue || p.ClosedAt.Date <= to.Value)).ToArray();
            var fundingSelected = _dashboardFunding.Where(f =>
                (!from.HasValue || f.SettledAt.ToLocalTime().Date >= from.Value) &&
                (!to.HasValue || f.SettledAt.ToLocalTime().Date <= to.Value)).ToArray();
            var complete = selected.Where(p => p.NetPnl.HasValue).ToArray();
            PositionCountValue.Text = selected.Length.ToString("N0", CultureInfo.CurrentCulture);
            DataCompletenessText.Text = $"{complete.Length:N0}/{selected.Length:N0} 筆成本資料完整";
            var actualFunding = fundingSelected.Sum(f => f.Amount);
            var basePnl = complete.Sum(p => p.NetPnl!.Value);
            NetPnlValue.Text = selected.Length == 0 && fundingSelected.Length == 0 ? "—" :
                complete.Length == selected.Length ? $"{basePnl + actualFunding:N2} USDT" :
                complete.Length == 0 ? "資料不足" : $"部分 {basePnl + actualFunding:N2}";
            WinRateValue.Text = complete.Length == 0 ? (selected.Length == 0 ? "—" : "資料不足") :
                $"{complete.Count(p => p.NetPnl > 0) / (decimal)complete.Length:P1}";
            var feesKnown = selected.All(p => p.TradingFee.HasValue);
            CostValue.Text = selected.Length == 0
                ? (fundingSelected.Length == 0 ? "— / —" : "— / " + actualFunding.ToString("N2", CultureInfo.CurrentCulture)) :
                feesKnown
                    ? $"{selected.Sum(p => p.TradingFee!.Value):N2} / {actualFunding:N2}"
                    : "資料不足";
            DashboardRangeText.Text = selected.Length == 0 ? "此期間沒有倉位" :
                (from?.ToString("yyyy-MM-dd") ?? "最早") + " 至 " + (to?.ToString("yyyy-MM-dd") ?? "今天");
            EmptyStatePanel.Visibility = selected.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            DashboardChartsGrid.Visibility = selected.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            var dailyPnls = new SortedDictionary<DateTime, decimal>();
            foreach (var position in complete)
            {
                var day = position.ClosedAt.Date;
                dailyPnls[day] = dailyPnls.GetValueOrDefault(day) + position.NetPnl!.Value;
            }
            foreach (var bill in fundingSelected)
            {
                var day = bill.SettledAt.ToLocalTime().Date;
                dailyPnls[day] = dailyPnls.GetValueOrDefault(day) + bill.Amount;
            }
            var labels = dailyPnls.Keys.Select(d => d.ToString("MM-dd", CultureInfo.CurrentCulture)).ToArray();
            var values = dailyPnls.Values.Select(v => (double)v).ToArray();
            DailyPnlChart.Series = new ISeries[]
            {
                new ColumnSeries<double> { Name = "每日淨損益", Values = values, Fill = new SolidColorPaint(SKColors.RoyalBlue), MaxBarWidth = 28 }
            };
            DailyPnlChart.XAxes = new[] { new Axis { Labels = labels, LabelsRotation = labels.Length > 14 ? 45 : 0 } };
            DailyPnlChart.YAxes = new[] { new Axis { Labeler = value => value.ToString("N0", CultureInfo.CurrentCulture) } };

            var cumulative = new double[values.Length];
            var running = 0d;
            for (var i = 0; i < values.Length; i++) cumulative[i] = running += values[i];
            DashboardCumulativeChart.Series = new ISeries[]
            {
                new LineSeries<double> { Name = "累積淨損益", Values = cumulative, GeometrySize = 4, Fill = null, Stroke = new SolidColorPaint(SKColors.SeaGreen, 3) }
            };
            DashboardCumulativeChart.XAxes = new[] { new Axis { Labels = labels, LabelsRotation = labels.Length > 14 ? 45 : 0 } };
            DashboardCumulativeChart.YAxes = new[] { new Axis { Labeler = value => value.ToString("N0", CultureInfo.CurrentCulture) } };
        }

        private void DashboardPeriodBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (DashboardFromDate is null || DashboardToDate is null) return;
            var custom = (DashboardPeriodBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() == "custom";
            DashboardFromDate.IsEnabled = custom;
            DashboardToDate.IsEnabled = custom;
            if (_dashboardPositions.Count > 0 && !custom) RefreshDashboard();
        }

        private void ApplyDashboardPeriodButton_Click(object sender, RoutedEventArgs e)
        {
            if ((DashboardPeriodBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() == "custom")
            {
                if (!DashboardFromDate.SelectedDate.HasValue || !DashboardToDate.SelectedDate.HasValue)
                {
                    DashboardRangeText.Text = "請選擇起始日與結束日";
                    return;
                }
                if (DashboardFromDate.SelectedDate.Value.Date > DashboardToDate.SelectedDate.Value.Date)
                {
                    DashboardRangeText.Text = "起始日不能晚於結束日";
                    return;
                }
            }
            RefreshDashboard();
        }
    }
}
