# BS-HumanizedMapFix

ChroMapper 插件：用你自己的 [BotPlay](https://github.com/Akiraoo/BS-BotPlay-Humanized) 人體模型檢查譜面，找出**復位**、**手腕吃力**和**擋視線**的地方，在編輯器裡直接跳過去看，可以一鍵修正（Ctrl+Z 還原）。

## 檢查什麼

全部照 BotPlay 的模型判斷, 和遊戲裡 BotPlay 生成動作時是同一套程式:

- **復位 (parity reset)**: 用 BotPlay 的揮刀規劃決定每一刀怎麼揮 (點塊往哪揮、哪些方塊併成一刀), 相鄰兩刀的代價超過「同方向、間隔 0.6 秒」就算復位 (轉 90° 比同方向容易, 要更快才算)。修正方式是從這一刀往後、或從上一刀往前連續反轉幾刀, 每個候選都用規劃器重算整段, 只選復位真的變少、改得最少的; 雙手同時的復位要兩手都改得了才改。
- **手腕吃力**: 照模型把譜打一遍, 看每一刀前後劍偏離正前方的角度, 超出手腕在那個方位的極限 30° 以上就標出來。修正方式是把那一刀轉 45° 或 90°, 重算後不能多出復位, 另一手同時的對稱 / 平行刀會一起轉。
- **擋視線**: 中排中間兩格的方塊擋到後面 0.4 秒內來的方塊。只看難、密的段落 (前後 1 秒雙手每秒至少 4 個, 或一次擋到 3 個以上), 簡單稀疏的不管。修正方式是把方塊移開: 照同一手前後各 7 個方塊的排列 (方向相近的方塊平常放哪) 選最合的格子, 再照模型檢查不多出復位、手腕不更吃力。疊塊 / 滑塊只列出來不自動改。

內建模型只有身體的部分 (手腕可動範圍、手臂、揮刀動作、身高, 見 [model/README.md](model/README.md)); 個人習慣 (點塊角度、切的深度、閃牆、躲炸彈) 不算進去, 改用 BotPlay 內建的預設值。

弧線、鏈條的端點, Chroma 自訂方向和 Noodle 自訂座標的方塊只會列出來, 不會自動改。

## 使用

1. 把 `HumanizedMapFix.dll` 放進 ChroMapper 的 `Plugins` 資料夾。
2. 人體模型已經內建在插件裡（[model/default.mfmodel](model/README.md)，只有身體的部分），不需要另外安裝 BotPlay。想用自己的身體數據，見下面的「訓練自己的模型」。
3. 在編輯器右側的插件按鈕點 **Humanized MapFix** → **分析**。最上面的「設定」可以切換模型，以及 **Acc**（一般譜：同方向 1.2 秒內都算復位，修正偏好上下直揮）和 **Tech**（照模型的代價，允許快速轉向和斜向）。列表每一項左邊的小圖是那幾刀的格子 (實色 = 這隻手, 半透明 = 同時間的另一手)。
4. 點列表裡的問題會跳到那個位置並選取相關方塊；**套用修正** / **全部修正** 會建立 ChroMapper 的動作，Ctrl+Z 可以還原。

## 訓練自己的模型

`MfModelTool` 從你的 BeatLeader 回放訓練 `.mfmodel`（用 BotPlay 的訓練器，約半分鐘）：

1. 直接執行 `MfModelTool.exe`，它會自動找 Steam 版 Beat Saber（找不到就輸入遊戲資料夾）。
2. 讀取 `Beat Saber/UserData/BeatLeader/Replays` 裡你的回放（最多 300 份，同一張譜最多 3 份），訓練後只留身體的部分，匯出 `humanized-日期.mfmodel`。
3. 把檔案放進 `ChroMapper/Plugins/HumanizedMapFix/`，在插件的「設定」裡切換過去。

命令列：

```
MfModelTool train [遊戲資料夾] [-o 輸出.mfmodel] [--max 300] [--per-map 3] [--days N]
MfModelTool pack <model.json / .apmodel / BotPlay 模型資料夾> <輸出.mfmodel>
MfModelTool inspect <檔案.mfmodel>
```

## 建置

需要 .NET SDK，以及放在同一層的 `BS-BotPlay-Humanized`（直接編譯它的生成器原始碼，需要有 `NoteSwingPlanner.PlanDirections` 的版本）：

```
dotnet build -c Release -p:ChroMapperDir=D:\chromapper
```

建置完會自動複製到 `ChroMapperDir\Plugins`。訓練工具：`dotnet build tools/MfModelTool -c Release`。

## 授權

GPL-3.0
