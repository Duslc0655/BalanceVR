# 平衡VR / 重力走私客

零代償潛行（Anti-Compensation Stealth）VR 復健遊戲。

玩家扮演走私客，雙手端著裝滿高敏感液態炸藥的托盤穿過雷射走廊。頭顯會監控軀幹與肩膀的傾斜度：一旦為了省力而聳肩或歪腰，液體就會劇烈晃動並觸發警報。目標是讓骨科復健者在潛行的樂趣中，自然學會用正確的肌群發力，而不是靠代償動作。

## 開發環境

- Unity 6000.3.7f1
- 以 Unity Hub 開啟此資料夾即可（Library 會在首次開啟時自動重建）

## 白模測試版（Assets/GravitySmuggler）

### 產生場景
Unity 選單 **重力走私客 > 建立白模測試場景**，會產生 `Assets/GravitySmuggler/Scenes/GravitySmuggler_Whitebox.unity` 並設為 Build 第一個場景。

### 怎麼玩
1. 站在藍色起點，站直、雙手把手把平端在胸前（像端托盤）。
2. 保持不動 3 秒（或按 A / Enter）完成校正。這一刻的姿勢就是「正確姿勢」基準。
3. 用搖桿或實際走路穿過雷射走廊，托盤和頭、身體都不能碰到雷射。
4. 聳肩、單側聳肩、側彎、前彎都會讓液體劇烈晃動，晃動條滿了就觸發警報並回到檢查點。
5. 抵達綠色終點後會顯示各種代償的秒數。按 B / Backspace 重來。

沒有頭顯時，場景裡的 XR Interaction Simulator 可以用鍵盤滑鼠模擬頭顯與手把；校正後按住 **F1 聳肩、F2 單側聳肩、F3 側彎、F4 前彎** 可以直接模擬代償，測試晃動與警報流程。

### 在 Meta Quest 3S 上跑（Quest Link）

專案已經裝好 OpenXR 與 XR Interaction Toolkit，不需要另外裝 Meta SDK。

1. 電腦裝 **Meta Horizon Link**（舊名 Oculus App），在 設定 > 一般 把 **OpenXR Runtime** 設為 Meta Horizon Link。
2. 頭顯開啟開發者模式，用 USB-C 線（或 Air Link）連上電腦，在頭顯裡進入 Link。
3. Unity：**Edit > Project Settings > XR Plug-in Management**，Windows 分頁勾 **OpenXR**；OpenXR 底下的 Interaction Profiles 要有 **Oculus Touch Controller Profile** 和 **Meta Quest Touch Plus Controller Profile**（3S 手把，已幫你開好）。
4. 先戴上頭顯並進入 Link，再開 `GravitySmuggler_Whitebox` 場景按 Play，畫面會直接進頭顯。場景裡的 XR 模擬器預設是關的，只有沒偵測到頭顯（OpenXR 沒啟動）時才會自動打開；如果它被打開，會蓋掉真的頭顯，畫面不跟頭轉、視角掉到地上。
5. 站直、雙手平端手把在胸前，HUD 會提示還差什麼（手把沒追蹤到、兩手不等高、頭沒擺正）；姿勢正確後不動 3 秒自動校正，或按 A 強制校正。
6. 左搖桿移動、右搖桿轉向。晃動接近警報時手把會震動提醒。

想做成獨立 APK：File > Build Profiles 切到 **Android**，XR Plug-in Management 的 Android 分頁勾 OpenXR 並啟用 **Meta Quest** 功能組（已啟用），接上頭顯後按 Build And Run。

### Quest 3S 怎麼判斷代償

3S 只追蹤頭顯和兩隻手把，沒有軀幹資料，所以 PostureMonitor 用三者的相對位置推估，全部都跟校正時的基準比較：

| 代償 | 判斷方式 |
|---|---|
| 聳肩 | 雙手相對頭部上升（或頭往托盤低下） |
| 單側聳肩 | 左右手高度差改變 |
| 側彎 | 頭相對雙手中點左右偏移，或頭部側傾超過門檻 |
| 前彎 | 頭往前靠近托盤 |

手把被身體擋住、短暫追蹤不到時，會沿用最後姿勢 0.5 秒（`trackingLossGrace`），超過才改成只看頭部。托盤的前後傾以校正時的握把角度為水平，不同握法都不會一開始就晃。追蹤原點會強制設為地板，讓雷射高度依頭離地高度擺放。

### 關卡段落
| 段落 | 內容 | 練習重點 |
|---|---|---|
| 1 | 窄門 | 端穩直走 |
| 2 | 低雷射（頭高 × 0.93） | 用膝蓋蹲，背保持直 |
| 3 | 之字形雷射牆 | 用腳跨步，不是歪身體 |
| 檢查點 | 黃色區域 | |
| 4 | 左右滑動雷射 | 抓時機、穩定移動 |
| 5 | 閃爍雷射牆 | 等待時維持姿勢 |
| 6 | 上下移動雷射 | 等它降到最低再過 |

橫向雷射的高度會依校正時的頭高自動調整，站姿或坐姿都能玩。

### 調整難度
`GravitySmuggler_Player` 上的 **PostureMonitor** 可以調整各代償的門檻（公尺／度），**Tray** 上的 **TrayLiquid** 可以調整液體晃動的靈敏度。

每次完成會把紀錄附加到 `Application.persistentDataPath/gravity_smuggler_sessions.csv`（時間、警報次數、正確姿勢比例、各代償秒數）。
