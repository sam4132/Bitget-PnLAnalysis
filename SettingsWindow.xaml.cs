using System.Windows;
using System.Windows.Controls;
using WpfApp1.Database;
using WpfApp1.Models;
using WpfApp1.Services;

namespace WpfApp1;

public partial class SettingsWindow : Window
{
    public AppSettings Settings { get; private set; }

    public SettingsWindow(AppSettings settings)
    {
        InitializeComponent();
        Settings = settings;
        AccountApiBox.SelectedIndex = settings.AccountApi == BitgetAccountApi.Unified ? 1 : 0;
        ApiKeyBox.Text = settings.ApiKey;
        ApiSecretBox.Password = settings.ApiSecret;
        ApiPassphraseBox.Password = settings.ApiPassphrase;
        SqlConnectionBox.Text = settings.SqlConnectionString;
    }

    private async void TestSqlButton_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(SqlConnectionBox.Text))
        {
            StatusText.Text = "請先輸入 SQL Server 連線字串。";
            return;
        }

        TestSqlButton.IsEnabled = false;
        StatusText.Text = "正在測試資料庫連線…";
        try
        {
            await AnalyticsStoreFactory.Create(SqlConnectionBox.Text.Trim()).TestConnectionAsync();
            StatusText.Text = "資料庫連線成功。";
        }
        catch (Exception ex)
        {
            StatusText.Text = "資料庫連線失敗：" + ex.Message;
        }
        finally
        {
            TestSqlButton.IsEnabled = true;
        }
    }

    private async void TestBitgetButton_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(ApiKeyBox.Text) || string.IsNullOrWhiteSpace(ApiSecretBox.Password) ||
            string.IsNullOrWhiteSpace(ApiPassphraseBox.Password))
        {
            StatusText.Text = "請填入 API Key、Secret 和 Passphrase。";
            return;
        }

        TestBitgetButton.IsEnabled = false;
        StatusText.Text = "正在測試唯讀 API…";
        try
        {
            var api = AccountApiBox.SelectedIndex == 1 ? BitgetAccountApi.Unified : BitgetAccountApi.Classic;
            using var client = new BitgetClient(new BitgetCredentials(ApiKeyBox.Text.Trim(), ApiSecretBox.Password, ApiPassphraseBox.Password));
            await client.TestConnectionAsync(api);
            StatusText.Text = $"Bitget {api} 唯讀 API 驗證成功。";
        }
        catch (Exception ex)
        {
            StatusText.Text = "Bitget API 連線失敗：" + ex.Message;
        }
        finally
        {
            TestBitgetButton.IsEnabled = true;
        }
    }

    private async void InitializeDbButton_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(SqlConnectionBox.Text))
        {
            StatusText.Text = "請先輸入 SQL Server 連線字串。";
            return;
        }

        InitializeDbButton.IsEnabled = false;
        StatusText.Text = "正在檢查連線並建立分析資料表…";
        try
        {
            await AnalyticsStoreFactory.Create(SqlConnectionBox.Text.Trim()).InitializeAsync();
            StatusText.Text = "資料表已建立或已存在。連線字串中的資料庫必須先建立。";
        }
        catch (Exception ex)
        {
            StatusText.Text = "初始化失敗：" + ex.Message;
        }
        finally
        {
            InitializeDbButton.IsEnabled = true;
        }
    }

    private void ManageAccountsButton_Click(object sender, RoutedEventArgs e)
    {
        var editor = new AccountProfilesWindow(Settings.EffectiveAccounts) { Owner = this };
        if (editor.ShowDialog() == true)
        {
            Settings = Settings with { Accounts = editor.Accounts };
            StatusText.Text = $"已設定 {Settings.Accounts.Count} 個帳號；按「加密儲存」套用設定。";
        }
    }

    private void SaveButton_Click(object sender, RoutedEventArgs e)
    {
        var accountApi = AccountApiBox.SelectedIndex == 1 ? BitgetAccountApi.Unified : BitgetAccountApi.Classic;
        Settings = Settings with
        {
            AccountApi = accountApi,
            ApiKey = ApiKeyBox.Text.Trim(),
            ApiSecret = ApiSecretBox.Password,
            ApiPassphrase = ApiPassphraseBox.Password,
            SqlConnectionString = SqlConnectionBox.Text.Trim()
        };
        try
        {
            Settings.Save();
            DialogResult = true;
            Close();
        }
        catch (Exception ex)
        {
            MessageBox.Show("無法加密儲存設定：" + ex.Message, "儲存失敗", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
