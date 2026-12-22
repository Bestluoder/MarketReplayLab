# MarketReplayLab

![C#](https://img.shields.io/badge/C%23-512BD4?style=flat-square&logo=dotnet&logoColor=white) ![.NET Framework 4.8](https://img.shields.io/badge/.NET_Framework-4.8-512BD4?style=flat-square) ![WPF / MVVM](https://img.shields.io/badge/WPF-MVVM-0078D4?style=flat-square) ![Tests](https://img.shields.io/badge/MSTest-617_Passing-16A34A?style=flat-square) ![Build](https://img.shields.io/badge/Build-0_Warnings-16A34A?style=flat-square) ![Zero NuGet](https://img.shields.io/badge/NuGet_Dependencies-Zero-0F766E?style=flat-square) ![License](https://img.shields.io/badge/License-MIT-475569?style=flat-square)

以 C#、.NET Framework 4.8 與 WPF / MVVM 實作的**確定性（Deterministic）市場回放與策略實驗室**。從嚴格 CSV Tick 回放與限價單撮合核心出發，延伸為完整的歷史 OHLCV K 線回放、技術指標（SMA／EMA／RSI）、策略訊號與不可變決策依據、帳務損益與權益曲線檢視工具。

> **模擬資料聲明**：本專案內附之行情皆為模擬資料（如 `SIMULATED-BTCUSDT`、`market-replay-demo.csv`），僅用於展示確定性回放與帳務計算，不構成任何投資建議。

## 核心工程設計亮點

- **精確虛擬時鐘與回放模式等價性**：`Core` 完全不讀取系統時鐘（wall clock），時間流逝由外部顯式傳入；倍速縮放以 `10^28` 共同分母的 `BigInteger` 整數比例保存分數進度，消除小數累計誤差。**固定行情與策略設定下，連續播放、變速播放、暫停續播與逐步（Step）執行產出逐欄完全一致的決策與帳戶紀錄**（由 `HistoricalStrategyPlaybackTests`、`HistoricalBarReplayTests` 與 `ReplayEngine` 測試組持續驗證）。
- **不可變決策依據（Immutable Decision Evidence）與防前視偏差**：策略在 Bar Close 決策當下即鎖定並保存規則 ID、參數、指標數值與判斷條件（非事後重算），且固定於下一根 Bar 的 Open 執行成交，避免前視偏差（look-ahead bias）。
- **嚴格分層與零外部套件依賴**：`MarketReplayLab.Core` 零 WPF／零 I/O 相依；整個 Solution **不依賴任何外部 NuGet 套件**，直接以 .NET Framework 4.8 與 Visual Studio 內建工具建置與測試。
- **帳務原子性與失敗證據保留**：手續費、滑價、逐 Bar 權益與最大回撤（MDD）每步可核算；記帳失敗時絕不偽造成交標記，而是保留明確失敗證據。

---

## 實際畫面（Real WPF UI）

### 1. 歷史策略回放、K 線＋指標與權益曲線

以內建模擬 21 根 K 線執行離線 SMA Crossover 策略回放：呈現 K 線、SMA 疊加線、進出場與成交標記、帳戶績效摘要，以及 Performance 分頁的逐 Bar 權益曲線與最大回撤。

![Actual WPF candlestick and performance tabs from one completed simulated SMA crossover run](docs/assets/historical-chart-equity.png)

### 2. 策略決策依據（Decision Evidence）與 K 線精準定位

點選任一策略決策或成交紀錄時，圖表自動定位至對應 K 線並顯示當時保存的不可變決策依據（規則、快慢線數值與前後期關係），且不影響現行回放或帳務狀態。

![Actual WPF decision inspection anchored to a selected candle](docs/assets/decision-evidence.png)

### 3. 確定性 Tick 回放與限價單撮合驗證介面

以已編譯之 `MainViewModel` 驗證介面載入 `samples/market-replay-demo.csv` 的實測輸出：依原始順序推送 3 筆 Tick、撮合 3 筆限價委託並產生不可變成交紀錄。（現行出貨的 `MainWindow` 預設開啟歷史策略工作台；Tick 撮合核心同步作為獨立可測模組與 [TradingPractice](https://github.com/Bestluoder/TradingPractice) 的離線交易環境。）

![Compiled MainViewModel verification view for deterministic tick replay and limit-order matching](docs/assets/tick-replay-matching.png)

---

## 功能模組一覽

| 模組 | 實作能力 |
| :--- | :--- |
| **歷史資料與圖表** | CSV 與歷史 Bar 資料來源、固定時間聚合與重取樣、UTC 日曆 Bar、資料來源摘要雜湊（provenance）；WPF K 線／成交量繪製、時間軸切換、SMA／EMA／RSI 指標。 |
| **策略、依據與帳務** | Buy-and-Hold 與 SMA Crossover 策略；不可變決策依據；Next-Bar-Open 執行；多頭帳務、手續費與滑價模型、權益曲線、報酬率與最大回撤（MDD）。 |
| **Tick 回放與限價撮合核心** | 嚴格 UTF-8 CSV 載入；Core 虛擬 UTC 時鐘（Step / Advance / 變速 / Pause / Resume）；依委託順序共享單筆 Tick 成交量之限價撮合、部分／全額成交與取消。 |
| **結果檢視與匯出** | 回放控制、決策／成交定位對照、多策略比較，以及執行紀錄 ZIP 快照匯出。 |

---

## 架構與雙軌執行流程

本專案包含兩條獨立且語意清楚的確定性核心管線（歷史 Bar 策略路徑直接於下一根 Bar Open 執行並記帳，**不經由** Tick 流動性撮合器）：

```mermaid
flowchart LR
    subgraph Lane1["路徑 A：歷史 Bar 策略與帳務（MainWindow 預設工作台）"]
        H1["CSV / 歷史 Bar 來源"] --> H2["Core 虛擬時鐘<br/>HistoricalBarReplay"]
        H2 --> H3["Strategy + 不可變<br/>Decision Evidence"]
        H3 --> H4["Next-Bar-Open 成交<br/>（無 Bar 成交量限制模型）"]
        H4 --> H5["LongOnlyPortfolio + 費用<br/>權益曲線 / MDD"]
        H3 --> H6["WPF K 線圖與決策檢視"]
        H5 --> H6
    end

    subgraph Lane2["路徑 B：Tick 回放與限價撮合核心（Core / 測試 / TradingPractice 重用）"]
        T1["嚴格 UTF-8 CSV Ticks"] --> T2["Core 虛擬時鐘<br/>ReplayEngine (10^28 整數比例)"]
        T2 --> T3["LimitOrderMatcher<br/>同 Tick 共享成交量"]
        T3 --> T4["不可變成交與委託快照"]
    end
```

相依方向嚴格單向：`MarketReplayLab.Wpf → Core / Infrastructure`、`MarketReplayLab.Infrastructure → Core`，無循環相依。

---

## AI-Agent 協作工程流程

```mermaid
flowchart LR
    S1["1. 規格與不變量<br/>邊界條件 · 確定性契約"] --> S2["2. 測試驅動實作<br/>RED 測試 → 最小 GREEN → scripts\\verify.cmd"] --> S3["3. 審查與雙組態驗證<br/>唯讀 Diff 審查 · Debug/Release 0 Warnings"]
```

---

## 建置與本地驗證

### 環境需求

- Windows + **Visual Studio 2019**（含 `.NET Framework 4.8 Developer Pack` 與 MSTest 元件）
- **零外部 NuGet 相依**：全新 clone 後不需套件還原即可直接建置。

### 啟動與驗證命令

1. **啟動歷史策略工作台（GUI）**：以 Visual Studio 2019 開啟 `MarketReplayLab.sln`，將 `MarketReplayLab.Wpf` 設為啟動專案，建置 `Debug | Any CPU` 並執行；載入內附模擬歷史資料後即可選擇 `SMA Crossover` 開始回放與檢視決策依據。
2. **驗證 Tick 回放與撮合核心**：執行 `scripts\test.cmd`（涵蓋 `samples/market-replay-demo.csv` 端對端驗收測試，流程參考 [DEMO_GUIDE.md](DEMO_GUIDE.md)）。
3. **執行完整一鍵驗證**（Debug 建置、全套 MSTest、`git diff --check`、未忽略建置產物檢查）：

```bat
scripts\build.cmd
scripts\build.cmd Release
scripts\test.cmd
scripts\verify.cmd
```

最新實跑驗證（2026-12-22）：`scripts\verify.cmd` 通過 **`617 / 617 Tests PASS`、0 warnings、0 errors、`FINAL PASS`（exit code 0）**；獨立 Release 建置亦為 0 warnings、0 errors。

---

## English Summary

**MarketReplayLab** is a zero-NuGet-dependency .NET Framework 4.8 WPF / MVVM laboratory for deterministic market replay and strategy verification. Its UI-free `Core` injects explicit virtual UTC time with exact `10^28` `BigInteger` speed scaling so continuous, variable-speed, and step-by-step playback produce identical decisions and portfolio ledgers. It features two cleanly separated deterministic pipelines—a historical OHLCV strategy workbench (SMA/EMA/RSI, immutable decision evidence, next-bar-open execution, portfolio accounting, candlestick & equity charts) and a tick-level limit-order matching engine reused by [TradingPractice](https://github.com/Bestluoder/TradingPractice). Verified at **617 / 617 MSTest passing (0 warnings, `FINAL PASS`)**.

---

**Portfolio Navigation:** [← Bestluoder Profile](https://github.com/Bestluoder) · [← TradingPractice](https://github.com/Bestluoder/TradingPractice) · **MarketReplayLab** · [AgentSessionTracker →](https://github.com/Bestluoder/AgentSessionTracker) · [License (MIT)](LICENSE)
