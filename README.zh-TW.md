# 硬體監控小工具

[English](README.md) | **繁體中文**

顯示 CPU、RAM、GPU、溫度、風扇、網路與電池的 Windows 桌面面板，筆電和桌機都能用。
用 C# / WPF 寫成單一執行檔，不需要安裝 .NET SDK 或任何驅動程式。

| 筆電 | 桌機 |
| --- | --- |
| <img src="docs/zh-TW.png" width="312" alt="筆電畫面"> | <img src="docs/desktop.png" width="312" alt="桌機畫面"> |

（截圖使用範例資料）

## 取得程式

到[最新版本頁面](https://github.com/ldn970110/hw-monitor-widget/releases/latest)下載 `HwMonitor.exe`，放進一個單獨的資料夾（設定會存在旁邊）再執行。需要 64 位元的 Windows 10 或 11。

檔案沒有數位簽章，Windows SmartScreen 可能會提示發行者不明。不放心的話可以自己編譯：下載原始碼後，在資料夾裡執行下面這行，就會產生 `HwMonitor.exe`。使用的是 Windows 內建的編譯器：

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

## 使用

雙擊 `HwMonitor.exe`。

- **移動**：按住面板任意處拖曳，位置會記住
- **右鍵**：永遠在最上層、顯示硬體型號、大小、語言（繁中、英、日、韓）、開機時自動啟動、開機時以系統管理員啟動（Acer 機種）、匯出診斷資訊、隱藏到系統匣、結束
- **系統匣圖示**：左鍵顯示或隱藏

拿到另一台電腦時，把 `HwMonitor.exe` 複製過去即可（64 位元 Windows 10 / 11）。

## 依硬體自動調整

| 情況 | 顯示方式 |
| --- | --- |
| 沒有電池 | 隱藏電池區塊 |
| 沒有 Wi-Fi 連線 | 改顯示有線網路 |
| CPU 不分 P/E 核心 | 合併成一欄，標示核心數與執行緒數 |
| 讀不到溫度、風扇或功率 | 隱藏該項目（GPU 溫度讀不到時仍會顯示名稱） |
| 只有內顯 | 顯示使用率，不顯示記憶體用量（內顯使用系統的 RAM） |

## 已知限制

- **測試範圍**：在兩台 Windows 11 電腦上實際執行過：Acer Nitro AN515-58 筆電，以及 Ryzen 7 9800X3D 搭配 RTX 5080 的桌機（搭配 LibreHardwareMonitor）。Acer 風扇轉速與「開機時以系統管理員啟動」尚未完整驗證。
- **CPU 溫度**來自主機板的 ACPI 溫度區，不是核心溫度。有些桌機不提供，或回報固定不變的數字，請看下一節。
- **GPU 使用率**：NVIDIA 由驅動提供；其他廠牌取最忙的引擎，與工作管理員的算法相同，但還沒在 AMD 或 Intel 顯示卡上實測過。
- **溫度顏色**：CPU 和 GPU 都是 80°C 變黃；CPU 90°C、GPU 85°C 變紅。要調整的話改 `src/Panel.cs` 的 `WarmAt`、`CpuHotAt`、`GpuHotAt`。
- **風扇轉速**沒有通用的讀取方式。Acer Nitro / Predator 要在右鍵選單選「以系統管理員重新啟動」；其他電腦只會在顯示卡驅動有回報時顯示顯卡風扇。
- **開機時自動啟動**是一般權限，看不到 Acer 的風扇轉速。要看的話改勾「開機時以系統管理員啟動」。
- **開機時以系統管理員啟動**會把程式複製到 `C:\Program Files\HwMonitor`，並在工作排程器建立 `HwMonitorWidget`。取消勾選會移除排程；如果當時執行的就是那一份，`C:\Program Files\HwMonitor` 資料夾會留著，可以自行刪除。更新程式後，要結束舊的、開啟新版，再取消並重新勾選一次，開機才會用新版。
- **網速**：標題右邊的 Gbps 是和基地台的連線速率（理論上限）；IP 下方的 DOWN / UP 才是即時流量，每秒更新，單位是 bit（8 Mbps = 1 MB/s）。
- **讀不到數值時**：按右鍵選「匯出診斷資訊」，會在程式旁邊產生 `diagnostics.<電腦名稱>.txt`，列出每個感測器的結果，不含網路名稱和 IP。
- **VPN**：連線時才會顯示。綠色代表全部流量走 VPN，黃色代表只有部分流量。只看得到會建立網路介面的 VPN；瀏覽器外掛型 VPN 和系統 Proxy 偵測不到。網速是實體網路卡的流量，已包含 VPN。
- **POWER** 是 CPU 和 GPU 的耗電，插電時也看得到，但不含螢幕、主機板等。整台的耗電只有用電池時才知道，顯示在電池區塊。CPU 功率需要 Windows 11，GPU 功率目前只支援 NVIDIA。
- **Wi-Fi 名稱**是 Windows 記錄的網路名稱，可能多出「 2」之類的尾碼。
- 內顯與獨顯同時啟用的筆電，使用電池時不讀 GPU，避免喚醒獨立顯卡而耗電。設為「僅獨立顯卡」時不受影響。

## 桌機的 CPU 溫度與 CPU 風扇

Windows 沒有通用的讀取方式，要靠核心驅動，而本程式不含驅動。可以改從 [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) 讀取：

1. 執行 LibreHardwareMonitor，出現提示時同意安裝 PawnIO 驅動。
2. 開啟 **Options > Remote Web Server > Run**。連接埠維持預設的 8085，不要開啟密碼驗證。
3. 想跟著 Windows 啟動的話，再勾選 **Run On Windows Startup**、**Start Minimized**、**Minimize To Tray**。

大約 15 秒內會出現數值，溫度來源標示為 `LHM`。只會抓名稱以「CPU」開頭的風扇；如果你的顯示為「Fan #1」，在 LibreHardwareMonitor 裡把它改名為「CPU Fan」即可。如果防火牆允許，區域網路內的其他裝置也連得到這個網頁伺服器。

## 修改程式

原始碼在 `src/`：`Sensors.cs` 讀取即時數值、`Hardware.cs` 讀取型號、`Panel.cs` 畫面、`Gpu.cs` 顯示卡、`LibreHwMonitor.cs` 桌機的 CPU 溫度與風扇、`Vpn.cs` VPN 偵測、`Diagnostics.cs` 診斷資訊、`Lang.cs` 各語言文字、`App.cs` 視窗與選單、`AdminStartup.cs` 管理員開機啟動。
修改後先結束執行中的程式，再執行一次 `build.ps1`。

設定存在 `settings.<電腦名稱>.ini`，每台電腦各一份。

## 致謝

介面版面參考自社群平台上看到的一張截圖，當時找不到原作者或公開的專案。程式碼是獨立撰寫的。如果你是原作者，歡迎開 issue 告訴我，我會補上出處，或依你的意願調整。

## 授權

[MIT](LICENSE)
