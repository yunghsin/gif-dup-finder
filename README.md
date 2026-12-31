# GIF 重複比對器（Windows）

掃描資料夾裡所有 GIF，找出**同一個檔案存了兩次**、**重新壓縮／轉存過但畫面一模一樣**、
以及**看起來幾乎一樣**的檔案，一鍵搬到備份資料夾或丟資源回收筒。

**[⬇ 下載 Windows 版（zip）](https://github.com/yunghsin/gif-dup-finder/releases/latest)** ｜ Windows 7 以上，內建 .NET Framework，免安裝．
解壓後執行 `install.ps1` 就會裝好並加入資料夾右鍵。

**📱 也有 Android 版**：[⬇ 下載 APK](https://github.com/yunghsin/gif-dup-finder/releases/download/android-v1.0.0/gif-dup-finder-android-v1.0.0.apk) ｜ Android 7.0 以上
（原始碼在 [`android/`](android/)，說明見 [`android/README.md`](android/README.md)）

![介面](preview.png)

## 三層比對

| 模式 | 怎麼判斷 | 抓得到什麼 |
|---|---|---|
| **位元完全相同** | 檔案大小 + SHA-256 | 同一檔案複製兩份、`xxx (1).gif` 這種 |
| **畫面完全相同** | 逐幀解碼成像素，比對每幀的像素雜湊（尺寸＋幀數＋每幀內容） | 同一張圖存過不同網站／不同工具轉存，位元不同但畫面一樣 |
| **內容近似** | 8×8 灰階縮圖（所有幀平均）比對，差異小於容許值 | 同一個 GIF 被裁切一點、換過濾鏡、改過速度 |

前兩層是精確比對，不會誤判；「內容近似」預設關閉，勾選後可調嚴格度（數字越小越嚴格）。

只看副檔名 `.gif`，影片、圖片其他格式不會被誤掃。

## 安裝

```powershell
powershell -ExecutionPolicy Bypass -File install.ps1
```

會做三件事：

1. 複製到 `%LOCALAPPDATA%\Programs\GifDupFinder\`
2. 資料夾右鍵加入 **尋找重複 GIF(&D)**（HKCU，不需管理員權限）
3. 桌面建立捷徑

移除：`powershell -ExecutionPolicy Bypass -File uninstall.ps1`

> Windows 11 的精簡右鍵選單裡看不到，請點「顯示更多選項」或按 `Shift + F10`。

## 使用

1. 對資料夾按右鍵 → **尋找重複 GIF**（或開程式按「瀏覽…」選資料夾，也可以直接把資料夾拖進視窗）。
   帶資料夾參數啟動時會**自動開始掃描**。
2. 清單按「組」列出：每組第一列標 **保留**、其餘標 **重複** 並自動打勾。
3. 點任一列，右側會播放該 GIF 的預覽，方便確認是不是真的要刪。
4. 底部決定處理方式：
   - **移到備份資料夾** → 在掃描的資料夾下建立 `GIF_重複備份_yyyyMMdd-HHmmss\`，可完整復原。
   - **刪除到資源回收筒** → 走 Windows 回收筒，救得回來，但無法用「復原上一次」。

處理前都會跳確認框，顯示數量與可省空間。

## 安全設計

- 預設只勾選「重複」項，**保留項不會被勾**，不會整組清空。
- 搬移會寫紀錄到 `%LOCALAPPDATA%\GifDupFinder\undo-*.tsv`，按 **復原上一次** 依反向順序搬回原位並保留原資料夾結構；復原後紀錄改名為 `.done`，不會重複套用。
- 備份夾內檔名撞名會自動加 `_2`、`_3`，不會覆蓋既有檔案。
- 解碼失敗（壞檔／偽裝成 GIF 的檔案）不會中斷掃描，會單獨計入「讀取失敗」。

## 實測結果

- 內建自我測試 11 項全過（`GifDupFinder.exe --selftest out.txt`）：
  位元同樣的 SHA 判定、同畫面不同編碼的像素 key 相同、不同畫面不會誤判、尺寸幀數讀取、
  分組數量、近似門檻、搬移與搬回、檔名唯一化。
- 規模測試：70 個 GIF（15 組位元重複 + 15 組重編碼重複 + 10 個獨立檔），
  結果正好 **30 組 / 30 個多餘檔案 / 可省 160.6 KB**，10 個獨立檔沒有被誤判。
- 端到端（自動跑整個流程，不用人手點）：
  `70 → 搬移 30 → 主資料夾剩 40、備份夾 30 → 復原 → 70、備份夾 0 → OK`。

## 檔案

| 檔案 | 用途 |
|---|---|
| `GifDupFinder.exe` | 主程式（.NET Framework 4.x，Win7 以上免安裝） |
| `GifDupFinder.cs` | 完整原始碼 |
| `icon.ico` | 程式圖示 |
| `install.ps1` / `uninstall.ps1` | 安裝／移除（含資料夾右鍵、桌面捷徑） |
| `preview.png` | 介面截圖 |

## 命令列

| 參數 | 說明 |
|---|---|
| `GifDupFinder.exe "D:\圖"` | 開啟並自動掃描該資料夾 |
| `--selftest <out.txt>` | 跑 11 項自我測試 |
| `--shot <png> [資料夾]` | 產生介面截圖（可指定掃描資料夾） |
| `--e2e <資料夾> <out.txt>` | 自動跑「掃描→搬移→復原」並輸出結果 |

## 從原始碼重編

```
C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe /target:winexe /optimize+ ^
  /out:GifDupFinder.exe /win32icon:icon.ico ^
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll ^
  /r:Microsoft.VisualBasic.dll GifDupFinder.cs
```

（`Microsoft.VisualBasic.dll` 只用來呼叫資源回收筒的 API。）
