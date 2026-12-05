# 內建人體模型 (default.mfmodel)

BS-HumanizedMapFix 檢查譜面用的 BotPlay 人體模型, 編譯時嵌進插件 DLL。

- 來源: 作者自己的 BotPlay 模型 (BotPlay-trainer v5, 120 份回放)
- **保留**: 手腕位置與可動範圍、揮刀模板、反手扭轉、手臂、身高
- **移除**: 個人習慣 (點塊角度、切的深度與位置、閃牆、蹲牆、躲炸彈) 和訓練資料的細節 (裝置、日期、譜面統計等)

生成動作時, 移除的習慣部分由 BotPlay 內建的預設值代替。

## .mfmodel 格式

`"MFMD"` | u16 版本 | u32 長度 | gzip(model.json), 小端。內容是 BotPlay 的 model.json, 但沒有 `style` 和 `meta.training`。
用 `MfModelTool inspect 檔案.mfmodel` 可以看內容摘要。
