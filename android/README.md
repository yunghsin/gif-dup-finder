# GIF 重複比對器（Android）

跟 Windows 版同一套判定邏輯，直接在手機上掃資料夾、找出重複的 GIF，勾一勾就能清掉。

**[⬇ 下載 APK](https://github.com/yunghsin/gif-dup-finder/releases/download/android-v1.0.0/gif-dup-finder-android-v1.0.0.apk)** ｜ Android 7.0（API 24）以上，免安裝額外元件。

## 三層比對（跟 Windows 版一致）

| 模式 | 怎麼判斷 | 抓得到什麼 |
|---|---|---|
| **位元完全相同** | 檔案大小 + SHA-256 | 同一檔案複製兩份、`xxx (1).gif` |
| **畫面完全相同** | 每張圖取 8 個時間點渲染，逐像素比對 | 同一張圖被不同網站／工具轉存，位元不同但畫面一樣 |
| **內容近似** | 8×8 灰階指紋，差異小於門檻（1–20 可調） | 裁切一點、換濾鏡、改速度 |

前兩層是精確比對，不會誤判；「內容近似」預設關閉。

只看副檔名 `.gif`。檔案超過 12 MB 只做位元比對，跳過像素比對（避免手機記憶體不足）。

## 使用

1. 開 App → **選擇資料夾**，授權要掃的資料夾（建議整個 `Download` 或 `Pictures`），選完會自動開始掃描。
2. 清單按組列出：每組第一列標 **保留**、其餘標 **重複** 並自動打勾。
3. **點任一列** 會彈出視窗播放該 GIF，確認是不是真的要刪。
4. 底部兩個處理方式：
   - **移到備份資料夾** → 在掃描根目錄建立 `GIF_重複備份_yyyyMMdd-HHmmss\`，可完整復原。
   - **刪除** → 直接刪（Android 沒有資源回收筒，刪了就沒了）。

「密度」滑桿是「內容近似」的門檻，數字越小越嚴格。

## 安全設計

- 預設只勾「重複」項，**保留項不會被勾**，不會整組清空。
- 「移到備份」是 copy → 驗證 → 刪原件，並在記憶體留下 undo 紀錄，按 **復原** 會依反向順序搬回原資料夾、原檔名。
- 備份夾內檔名撞名會自動加 `_2`、`_3`，不會覆蓋既有檔案。
- 壞檔／偽裝成 GIF 的檔案不會中斷掃描，會標在該列的說明文字上。

### 限制

- 「復原」只在**本次 App 執行期間**有效。App 關掉後 undo 紀錄就沒了，得自己進 `GIF_重複備份_…\` 把檔案搬回去。
- 「移到備份」在大檔案上會慢一點（SAF 沒有 rename，只能複製再刪）。

## 權限

只用 Android 文件選擇器（SAF）拿到的授權，**不申請**「所有檔案存取權限」，也不需要網路權限。

## 從原始碼重編

不需要 Gradle、不需要 androidx，用 Android SDK 的 `aapt2 + javac + d8 + zipalign + apksigner` 手工建置：

```bash
# 修改 build.sh 開頭的 JDK / SDK 路徑，然後
bash build.sh
# 產出 gif-dup-finder-android-v1.0.0.apk
```

| 檔案 | 用途 |
|---|---|
| `AndroidManifest.xml` | 清單：minSdk 24 / targetSdk 35 |
| `build.sh` | 手工建置腳本（產出已簽章 APK） |
| `src/com/yunghsin/gifdup/GifInfo.java` | 單一檔案的中繼資料 |
| `src/com/yunghsin/gifdup/Engine.java` | 掃描、SHA-256、畫面雜湊、近似分群 |
| `src/com/yunghsin/gifdup/DupGroup.java` | 一組重複檔案 |
| `src/com/yunghsin/gifdup/ResultAdapter.java` | 清單介面（組標題 + 檔案列） |
| `src/com/yunghsin/gifdup/MovieView.java` | GIF 播放預覽 |
| `src/com/yunghsin/gifdup/MainActivity.java` | 主畫面、SAF 操作、備份／刪除／復原 |
| `res/` | 版面與圖示 |
