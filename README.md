# Bitget 合約交易分析系統

以 C#、.NET 8 與 WPF 開發的個人加密貨幣合約交易分析桌面程式。透過唯讀 Bitget API 同步多個帳戶的歷史倉位、成交、合約帳戶資金費帳單與市場資金費率，儲存至 SQL Server 或 PostgreSQL，並以圖表與統計頁面檢視合併績效。

## 畫面預覽

![Bitget 合約交易分析系統介面截圖](Snipaste_2026-12-17_08-40-30.png)

## 功能

- **多帳戶同步**：可設定主帳號與子帳號等多組 Bitget API 憑證；同步時逐一讀取並合併資料。倉位、成交及資金費帳單會加上帳號識別前綴，避免不同帳戶的交易 ID 撞號。
- **唯讀 API**：使用 `HttpClient`、HMAC-SHA256 簽章與 `System.Text.Json`；不包含下單、交易或提幣 API。
- **帳戶資金費**：採用合約帳戶帳單中的 `contract_settle_fee` 實際金額，不使用歷史倉位 API 的 `totalFunding` 作為帳戶收支。
- **損益分析**：查看每日損益柱狀圖、累積損益折線圖，以及幣種、多空、星期、4 小時交易時段、槓桿、持倉時間與市場資金費區間分析。
- **資金費明細**：按帳戶統計實際收到、支付與淨收支；總覽依帳單結算日期將資金費納入所選期間的損益。
- **期間篩選**：總覽及績效分析支援最近一週、最近一個月、全部與自訂日期範圍。
- **交易紀錄**：依日期、幣種及方向篩選，並可排序欄位。
- **同步進度**：記錄各帳號、API 分頁、資料區間及資料庫匯入進度，支援複製記錄。
- **資料庫選擇**：支援 SQL Server Express 與 PostgreSQL／Neon，包含 schema 初始化及匯入去重。

## 技術

| 領域 | 技術 |
| --- | --- |
| 語言與桌面程式 | C#、.NET 8、WPF |
| 圖表 | LiveCharts2 |
| API | Bitget REST API、`HttpClient`、HMAC-SHA256、`System.Text.Json` |
| 資料庫 | SQL Server、PostgreSQL／Neon |
| 資料存取 | Microsoft.Data.SqlClient、Npgsql |
| 憑證保護 | Windows DPAPI（CurrentUser） |

## 專案結構

```text
WpfApp1/
├─ Views/       # WPF 視窗與頁面（XAML、code-behind）
├─ Models/      # 資料模型與設定
├─ Services/    # Bitget API、資料存取與分析服務
├─ Database/    # SQL Server 與 PostgreSQL Schema
├─ App.xaml     # WPF 應用程式入口與全域資源
└─ WpfApp1.csproj
```

## 執行需求

- Windows
- .NET 8 SDK 與 .NET 8 Desktop Runtime
- SQL Server Express 或 PostgreSQL 資料庫
- Bitget Classic 帳戶的唯讀 API Key；每個欲同步的主／子帳戶都需各自設定憑證

## 開始使用

1. 複製專案並還原 NuGet 套件：

   ```powershell
   git clone <repository-url>
   cd WpfApp1
   dotnet restore
   ```

2. 建置並執行：

   ```powershell
   dotnet build
   dotnet run
   ```

3. 在「API 與資料庫設定」輸入資料庫連線資訊，測試連線並建立分析資料表。
4. 開啟「管理多個 Bitget 帳號」，新增每個帳號的唯讀 API Key、Secret、Passphrase，再回設定頁加密儲存。
5. 回到總覽按「同步最近 89 天」，完成後可在總覽與績效分析檢視合計資料。

憑證使用目前 Windows 使用者的 DPAPI 加密，儲存在使用者 AppData。請勿將 API 憑證、資料庫密碼或設定檔提交至版本控制。

### PostgreSQL／Neon

資料庫欄位可輸入 PostgreSQL 連線 URI，例如 `postgresql://user:password@host/database?sslmode=require`。請使用自己的連線資訊，不要把真實密碼放進 README 或提交至 GitHub。

## 損益與資金費計算

- **倉位損益**：毛利潤扣除交易手續費。由於帳戶帳單資金費未必能準確指派到單一倉位，因此不使用倉位 API 回傳的資金費計算單筆倉位損益。
- **帳戶資金費**：直接加總合約帳戶帳單實際資金費；正數為收入，負數為支出。總覽依資金費結算時間套用日期範圍。
- **ROI**：只有初始保證金資料存在時才計算。歷史槓桿或保證金缺失時會保留空值，不推測補值。
- **市場資金費率**：以幣種和倉位平倉時間配對最近一筆已結算費率，依指定負費率區間分組。市場費率用於分類，不等同帳戶實際資金費。

## 目前支援範圍與限制

- 歷史交易同步目前支援 **Bitget Classic USDT 永續合約**；UTA 帳戶歷史同步尚未接入。
- 歷史倉位、資金費帳單與市場歷史費率受 Bitget API 可查詢範圍限制，程式目前同步最近 89 天。更早資料需由 Bitget 匯出後另行匯入；CSV 匯入尚未實作。
- 歷史倉位 API 未提供完整的歷史槓桿與初始保證金，因此部分 ROI 與槓桿分析會顯示資料不足。
- 各帳戶資金費帳單依帳戶和結算時間呈現，不會強行分攤到單筆倉位。
- LiveCharts 相依套件目前可能產生 NU1701 相容性警告；建置可完成，仍建議在 Windows 桌面環境實際確認圖表顯示。

## 資料庫 Schema

Schema 位於 `Database/`：

- `schema.sql`：SQL Server
- `schema.postgres.sql`：PostgreSQL

程式可透過設定頁初始化資料表。同步使用唯一識別碼避免重複匯入。

## 安全提醒

Bitget API Key 僅授予讀取權限，並停用交易與提幣權限。不要將 API Key、Secret、Passphrase、Neon URI 或資料庫密碼寫入原始碼、README、Issue 或 GitHub 儲存庫。
