using System.Windows;
using System.Windows.Controls;
using WpfApp1.Database;
using WpfApp1.Models;

namespace WpfApp1;

public partial class TradesView : UserControl
{
    private readonly IAnalyticsStore _store;
    private IReadOnlyList<PositionRecord> _positions = [];

    public TradesView(IAnalyticsStore store)
    {
        InitializeComponent();
        _store = store;
        ToDatePicker.SelectedDate = DateTime.Today;
        FromDatePicker.SelectedDate = DateTime.Today.AddDays(-89);
        Loaded += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        ReloadButton.IsEnabled = false;
        StatusText.Text = "正在讀取交易紀錄…";
        try
        {
            _positions = (await _store.GetPositionsAsync()).Select(p => p with
            {
                OpenedAt = p.OpenedAt.ToLocalTime(),
                ClosedAt = p.ClosedAt.ToLocalTime()
            }).ToArray();
            ApplyFilters();
        }
        catch (Exception ex)
        {
            StatusText.Text = "讀取失敗：" + ex.Message;
        }
        finally
        {
            ReloadButton.IsEnabled = true;
        }
    }

    private void ApplyFilters()
    {
        var from = FromDatePicker.SelectedDate?.Date;
        var to = ToDatePicker.SelectedDate?.Date;
        var symbol = SymbolFilterBox.Text.Trim();
        var side = (SideFilterBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "";
        var rows = _positions.Where(p =>
            (!from.HasValue || p.ClosedAt.Date >= from.Value) &&
            (!to.HasValue || p.ClosedAt.Date <= to.Value) &&
            (symbol.Length == 0 || p.Symbol.Contains(symbol, StringComparison.OrdinalIgnoreCase)) &&
            (side.Length == 0 || string.Equals(p.Side, side, StringComparison.OrdinalIgnoreCase)))
            .ToArray();
        TradesGrid.ItemsSource = rows;
        StatusText.Text = $"顯示 {rows.Length:N0} / { _positions.Count:N0} 筆倉位。金額單位為 USDT；ROI 僅在初始保證金資料可用時顯示。";
    }

    private async void ReloadButton_Click(object sender, RoutedEventArgs e) => await LoadAsync();

    private void ApplyFilterButton_Click(object sender, RoutedEventArgs e) => ApplyFilters();
}
