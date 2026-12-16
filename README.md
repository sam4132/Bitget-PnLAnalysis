# Bitget 交易分析 MVP

目前版本建立了 .NET 8 WPF 分析工作區，以及 Classic USDT 永續合約唯讀 API、損益模型，並支援 SQL Server Express 或 Neon/PostgreSQL 儲存。

## 已完成

- WPF 總覽空狀態介面，沒有用假資料冒充帳戶績效。
- 交易紀錄與績效分析在主畫面內容區切換，不另開分析視窗；左側選單會標示目前頁面。
- 總覽提供每日淨損益柱狀圖與累積淨損益折線圖；績效分析各資料分頁也附有對應的損益或資金費圖表。
- 總覽支援最近一週、最近一個月、全部與自訂日期範圍；摘要數字及損益圖均依所選期間更新。
- 績效分析支援最近一週、最近一個月、全部與自訂日期範圍；倉位依平倉日篩選，帳戶資金費依帳單結算日篩選。
- 交易紀錄頁已可查詢本地資料庫倉位，支援日期、幣種、方向篩選及欄位排序。
- 績效分析頁提供日／週／月倉位損益（毛利潤扣交易手續費，不含資金費）、累積損益圖，以及幣種交易次數、可計算筆數、平均 ROI、勝率、平均盈虧與手續費統計。
- 績效統計以本地時間呈現；缺少必要成本的倉位會標示在資料涵蓋度中，並排除於淨損益圖與勝率，避免把缺失值當成零。
- 績效分析另提供星期、4 小時交易時段、槓桿區間及持倉時間分組；槓桿缺失的倉位會列在「槓桿未提供」資料列。
- 績效分析提供 Long 與 Short 比較，列出各方向筆數、可計算筆數、淨損益、ROI、勝率和平均持倉時間。
- 總覽及績效分析的帳戶資金費明細使用合約帳戶帳單的實際資金費，按帳號列出收入、支出與淨收支；不使用倉位 API 的 totalFunding 欄位。
- 市場費率區間分析依幣種和平倉時間配對最近一次結算費率，並依 -0.8% 至 -2.0% 的六個指定負費率區間比較每組倉位損益與勝率。API 費率以小數儲存；區間之外的倉位不納入這六組。
- `BitgetClient` 使用 `HttpClient`、HMAC-SHA256 + Base64 簽章和 `System.Text.Json`；只包含 GET 請求。
- Classic 合約歷史倉位分頁、成交歷史頁面、帳戶帳單、目前持倉與市場歷史資金費率查詢。
- `PositionCalculator` 及 nullable 欄位。Bitget Classic 歷史倉位未提供歷史槓桿與初始保證金，這些倉位的 ROI 會標示資料不足；只有能取得真實初始保證金的資料才計算 ROI。
- SQL Server 與 PostgreSQL schema：Positions、TradeFills、FundingRates、PositionFunding、PositionSnapshots，含鍵與索引。
- 可輸入 SQL Server 連線字串，或 Neon `postgresql://` URI；PostgreSQL URI 會轉為 Npgsql SSL/channel binding 連線設定。
- 兩種資料庫都支援 schema 初始化，以及倉位、成交、資金費、市場費率的去重匯入。
- 設定視窗可選 Classic/UTA、儲存憑證和 SQL Server 連線字串或 Neon PostgreSQL URI；以 Windows DPAPI CurrentUser 加密後存放於使用者 AppData。
- 支援設定多個 Bitget 帳號，憑證分別使用 DPAPI 加密；同步逐帳號讀取 Classic 帳戶資料並合併寫入同一資料庫，總覽和分析依所有已同步帳號合計。
- 多帳號資料匯入時會在倉位、成交與帳戶資金費識別碼加上帳號前綴，避免各帳號交易所 ID 相同時被去重誤刪。
- 資料庫連線測試與分析資料表初始化按鈕。
- Bitget API 唯讀連線測試：依選擇呼叫 Classic 持倉讀取端點或 UTA 資產讀取端點。
- Bitget HMAC 簽章使用原始 query string；無查詢參數時不附加空白 `?`，憑證前後空白會移除。
- Classic 最近 89 天同步已平倉倉位、成交、帳戶實際資金費、各交易幣種的歷史市場費率與目前持倉快照，並儲存至所選資料庫。
- 同步時會開啟可複製的記錄視窗，顯示歷史倉位頁次、成交 7 天區間頁次、資金費 30 天區間頁次、各幣種費率頁次與耗時。
- 倉位依 PositionId、成交依交易 ID、帳戶資金費依 billId、費率依幣種與結算時間去重；總覽以資料庫倉位計算淨損益、勝率與成本。
- 若任一倉位缺少毛利、手續費或資金費，總淨損益會標示「資料不足」；不把缺失費用當作 0。

## 尚待完成

- Bitget 帳戶 API 類型仍需由使用者選擇；歷史交易同步目前只支援 Classic，UTA 目前只有唯讀連線測試。
- API Key/Secret 可安全儲存；同步目前僅支援 Classic USDT 永續合約。
- API 歷史倉位及市場費率最多查最近約 90 天；Classic 歷史成交每次查詢最多 7 天，舊資料需從 Bitget 網站匯出後匯入。市場資金費率與實際帳戶資金費是不同資料，不能互相替代。
- CSV 匯入及自動排程尚未完成。

## 已知建置警告

LiveCharts WPF 套件相依項目目前會出現 NU1701 相容性警告（OpenTK 與 SkiaSharp WPF 元件以 .NET Framework 資產還原）；目前 `dotnet build` 可成功，圖表載入仍應在 Windows WPF 執行環境確認。

## 建置

```powershell
dotnet restore
dotnet build
```

不要把 API 憑證寫進原始碼、設定檔或版本控制。Bitget API key 應只授予讀取權限，並關閉提幣與交易權限。
