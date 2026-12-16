using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using WpfApp1.Models;
using WpfApp1.Services;

namespace WpfApp1;

public sealed record AccountProfileRow(string Id, string Name, BitgetAccountApi AccountApi, string KeyHint,
    string ApiKey, string ApiSecret, string Passphrase)
{
    public BitgetAccountProfile ToProfile() => new(Id, Name, AccountApi, ApiKey, ApiSecret, Passphrase);
}

public partial class AccountProfilesWindow : Window
{
    private readonly ObservableCollection<AccountProfileRow> _rows;
    public IReadOnlyList<BitgetAccountProfile> Accounts { get; private set; } = [];
    private string? _selectedId;

    public AccountProfilesWindow(IReadOnlyList<BitgetAccountProfile> accounts)
    {
        InitializeComponent();
        _rows = new ObservableCollection<AccountProfileRow>(accounts.Select(a => new AccountProfileRow(
            a.Id, a.Name, a.AccountApi, a.ApiKey.Length <= 4 ? a.ApiKey : a.ApiKey[^4..],
            a.ApiKey, a.ApiSecret, a.Passphrase)));
        AccountsGrid.ItemsSource = _rows;
    }

    private void AccountsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (AccountsGrid.SelectedItem is not AccountProfileRow row) return;
        _selectedId = row.Id;
        NameBox.Text = row.Name;
        ApiBox.SelectedIndex = row.AccountApi == BitgetAccountApi.Unified ? 1 : 0;
        KeyBox.Text = row.ApiKey;
        SecretBox.Password = row.ApiSecret;
        PassphraseBox.Password = row.Passphrase;
    }

    private AccountProfileRow ReadEditor(string? id = null)
    {
        var name = NameBox.Text.Trim();
        var key = KeyBox.Text.Trim();
        var secret = SecretBox.Password;
        var passphrase = PassphraseBox.Password;
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(key) ||
            string.IsNullOrWhiteSpace(secret) || string.IsNullOrWhiteSpace(passphrase))
            throw new InvalidOperationException("帳號名稱、API Key、Secret 和 Passphrase 都必須填寫。");
        return new AccountProfileRow(id ?? Guid.NewGuid().ToString("N"), name,
            ApiBox.SelectedIndex == 1 ? BitgetAccountApi.Unified : BitgetAccountApi.Classic,
            key.Length <= 4 ? key : key[^4..], key, secret, passphrase);
    }

    private void AddButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var row = ReadEditor();
            if (_rows.Any(x => string.Equals(x.Name, row.Name, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("帳號名稱不可重複。");
            _rows.Add(row);
            StatusText.Text = $"已新增「{row.Name}」，記得回上一頁加密儲存。";
        }
        catch (Exception ex) { StatusText.Text = ex.Message; }
    }

    private void UpdateButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (_selectedId is null) throw new InvalidOperationException("請先選取要更新的帳號。");
            var index = _rows.ToList().FindIndex(x => x.Id == _selectedId);
            var row = ReadEditor(_selectedId);
            if (_rows.Where((_, i) => i != index).Any(x => string.Equals(x.Name, row.Name, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("帳號名稱不可重複。");
            _rows[index] = row;
            AccountsGrid.SelectedItem = row;
            StatusText.Text = $"「{row.Name}」已更新，記得回上一頁加密儲存。";
        }
        catch (Exception ex) { StatusText.Text = ex.Message; }
    }

    private void RemoveButton_Click(object sender, RoutedEventArgs e)
    {
        if (AccountsGrid.SelectedItem is not AccountProfileRow row) { StatusText.Text = "請先選取要移除的帳號。"; return; }
        _rows.Remove(row);
        _selectedId = null;
        NameBox.Clear(); KeyBox.Clear(); SecretBox.Clear(); PassphraseBox.Clear();
        StatusText.Text = $"已移除「{row.Name}」設定；資料庫中既有交易紀錄不會刪除。";
    }

    private void DoneButton_Click(object sender, RoutedEventArgs e)
    {
        if (_rows.Count == 0) { StatusText.Text = "至少要保留一個帳號。"; return; }
        Accounts = _rows.Select(x => x.ToProfile()).ToArray();
        DialogResult = true;
    }
}
