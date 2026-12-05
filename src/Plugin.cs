using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Beatmap.Base;
using Beatmap.Enums;
using Beatmap.Helper;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace MapFix
{
    /// <summary>
    /// ChroMapper 插件: 用你的 BotPlay 人體模型檢查目前難度的復位和手腕吃力, 列出問題、跳到位置、一鍵修正 (Ctrl+Z 可還原).
    /// </summary>
    [Plugin("Humanized MapFix")]
    public class HumanizedMapFix
    {
        const int PageSize = 4;
        const int EditorScene = 3;

        static Result result;          // 最近一次分析 (換難度 / 離開編輯器就清掉)
        static int page;
        static Runner runner;
        static PlayStyle mode = PlayerPrefs.GetInt("HumanizedMapFix.Mode", 0) == 1 ? PlayStyle.Tech : PlayStyle.Acc;

        [Init]
        void Init()
        {
            SceneManager.sceneLoaded += (s, m) => { if (s.buildIndex != EditorScene && s.buildIndex != 4) Clear(); };
            LoadedDifficultySelectController.LoadedDifficultyChangedEvent += Clear;
            ExtensionButtons.AddButton(Icon(), "Humanized MapFix: 復位 / 手腕吃力 / 擋視線", Open);
        }

        static void Clear() { result = null; page = 0; ClearIcons(); }

        static void ClearIcons()
        {
            foreach (var t in rowIcons.Values) if (t != null) UnityEngine.Object.Destroy(t);
            rowIcons.Clear();
        }

        // ---------------- 介面 ----------------

        static void Open()
        {
            EnsureFont();
            if (result != null && !StillValid(result)) { result = null; ClearIcons(); Analyze(reopen: true); return; }
            ShowMain();
        }

        static void ShowMain()
        {
            var d = PersistentUI.Instance.CreateNewDialogBox().WithTitle("Humanized MapFix");
            d.AddComponent<ButtonComponent>()
                .WithLabel($"設定: {(mode == PlayStyle.Acc ? "Acc" : "Tech")}　模型: {ModelLabel(modelChoice)} — 點擊更改")
                .OnClick(() => { d.Close(); ShowSettings(); });
            if (result == null)
            {
                d.AddComponent<TextComponent>().WithInitialValue("用 BotPlay 的人體模型檢查這個難度的復位、手腕吃力和擋視線。");
                d.AddComponent<TextComponent>().WithInitialValue("只用身體的部分 (手腕可動範圍、揮刀動作), 個人習慣不算進去。");
                d.AddComponent<TextComponent>().WithInitialValue("分析大約要幾秒, 期間編輯器會暫停。");
                d.AddFooterButton(null, "關閉");
                d.AddFooterButton(() => Analyze(reopen: true), "分析");
                d.Open();
                return;
            }

            var r = result;
            d.AddComponent<TextComponent>().WithInitialValue(
                $"復位 {r.resetsBefore} (修完剩 {r.resetsAfter})　吃力 {r.strainBefore} (剩 {r.strainAfter})　擋視線 {r.visionBefore} (剩 {r.visionAfter})");
            if (r.issues.Count == 0)
                d.AddComponent<TextComponent>().WithInitialValue("沒有找到問題。");

            int pages = Math.Max(1, (r.issues.Count + PageSize - 1) / PageSize);
            page = Math.Max(0, Math.Min(page, pages - 1));
            foreach (var i in r.issues.Skip(page * PageSize).Take(PageSize))
            {
                var issue = i;
                var b = d.AddComponent<ButtonComponent>().WithLabel(Label(issue)).OnClick(() => { d.Close(); ShowIssue(issue); });
                AddIcon(b, RowIcon(issue));
            }

            d.AddComponent<TextComponent>().WithInitialValue((pages > 1 ? $"第 {page + 1} / {pages} 頁　" : "") + "模型: " + r.modelId);
            if (page > 0) d.AddFooterButton(() => { page--; ShowMain(); }, "上一頁");
            d.AddFooterButton(null, "關閉");
            d.AddFooterButton(() => Analyze(reopen: true), "重新分析");
            if (r.fixes.Count > 0) d.AddFooterButton(() => Apply(r.fixes, $"全部修正 ({r.fixes.Count} 組)"), $"全部修正 ({r.fixes.Count})");
            if (page < pages - 1) d.AddFooterButton(() => { page++; ShowMain(); }, "下一頁");
            d.Open();
        }

        // ---------------- 設定 ----------------

        static void ShowSettings()
        {
            var d = PersistentUI.Instance.CreateNewDialogBox().WithTitle("設定");
            d.AddComponent<ButtonComponent>()
                .WithLabel(mode == PlayStyle.Acc ? "模式: Acc — 一般譜, 同方向 1.2 秒內都算復位, 修正偏好上下直揮 (點擊切換)"
                                                 : "模式: Tech — 照模型的代價, 允許快速轉向和斜向 (點擊切換)")
                .OnClick(() =>
                {
                    mode = mode == PlayStyle.Acc ? PlayStyle.Tech : PlayStyle.Acc;
                    PlayerPrefs.SetInt("HumanizedMapFix.Mode", mode == PlayStyle.Tech ? 1 : 0);
                    d.Close(); ShowSettings();
                });
            var choices = new List<string> { "" };
            choices.AddRange(ModelFiles());
            d.AddComponent<ButtonComponent>()
                .WithLabel($"模型: {ModelLabel(modelChoice)} (點擊切換, 共 {choices.Count} 個)")
                .OnClick(() =>
                {
                    int i = choices.IndexOf(modelChoice);
                    modelChoice = choices[(i + 1) % choices.Count];
                    PlayerPrefs.SetString("HumanizedMapFix.Model", modelChoice);
                    d.Close(); ShowSettings();
                });
            d.AddComponent<TextComponent>().WithInitialValue("自己的模型: 用 MfModelTool 從回放訓練出 .mfmodel, 放進");
            d.AddComponent<TextComponent>().WithInitialValue(ModelDir());
            d.AddFooterButton(() =>
            {
                if (result != null) Analyze(reopen: true); else ShowMain();
            }, "完成");
            d.Open();
        }

        static void ShowIssue(Issue i)
        {
            Jump(i);
            var d = PersistentUI.Instance.CreateNewDialogBox().WithTitle(i.kind == IssueKind.Reset ? "復位" : i.kind == IssueKind.Strain ? "手腕吃力" : "擋視線");
            d.AddComponent<TextComponent>().WithInitialValue($"{Time(i.note)}　{i.detail}");
            var doc = result?.doc;
            if (i.fix != null && doc != null)
            {
                d.AddComponent<TextComponent>().WithInitialValue("建議: " + i.fix.reason);
                var strokes = i.strokes.Concat(i.fix.strokes).ToList();
                d.AddComponent<TextComponent>().WithInitialValue("現在");
                AddImage(d, NoteIcons.Draw(doc, strokes, n => (n.x, n.y, n.d)));
                d.AddComponent<TextComponent>().WithInitialValue("修正後");
                AddImage(d, NoteIcons.Draw(doc, strokes, i.fix.After));
            }
            else
            {
                d.AddComponent<TextComponent>().WithInitialValue("不自動修正: " + (i.note2 ?? "沒有更好的方向"));
                if (doc != null) AddImage(d, NoteIcons.Draw(doc, i.strokes, n => (n.x, n.y, n.d)));
            }
            d.AddFooterButton(ShowMain, "返回列表");
            d.AddFooterButton(null, "關閉 (看譜面)");
            if (i.fix != null) d.AddFooterButton(() => Apply(new List<Fix> { i.fix }, $"修正 #{i.fix.id}"), "套用修正");
            d.Open();
        }

        // ---------------- 圖示 ----------------

        const float RowIconHeight = 34f;
        static readonly Dictionary<Issue, Texture2D> rowIcons = new Dictionary<Issue, Texture2D>();
        static readonly System.Reflection.BindingFlags Priv = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;

        static Texture2D RowIcon(Issue i)
        {
            if (!rowIcons.TryGetValue(i, out var t) || t == null) rowIcons[i] = t = NoteIcons.Draw(result.doc, i.strokes, n => (n.x, n.y, n.d));
            return t;
        }

        static Image NewImage(Transform parent, Texture2D tex)
        {
            var go = new GameObject("HumanizedMapFixIcon", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>();
            img.sprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
            img.preserveAspect = true;
            img.raycastTarget = false;
            return img;
        }

        /// <summary>對話框裡單獨一行圖片 (加在目前最後一個元件後面)</summary>
        static void AddImage(DialogBox d, Texture2D tex)
        {
            var body = typeof(DialogBox).GetField("bodyTransform", Priv)?.GetValue(d) as Transform;
            if (body == null) return;
            var img = NewImage(body, tex);
            var le = img.gameObject.AddComponent<LayoutElement>();
            le.minHeight = le.preferredHeight = Mathf.Min(70f, tex.height * 1.3f);
            le.flexibleWidth = 1f;
        }

        /// <summary>列表按鈕左邊放圖示, 文字往右移</summary>
        static void AddIcon(ButtonComponent b, Texture2D tex)
        {
            try
            {
                var le = b.gameObject.GetComponent<LayoutElement>() ?? b.gameObject.AddComponent<LayoutElement>();
                le.minHeight = le.preferredHeight = RowIconHeight + 6f;
                var button = typeof(ButtonComponent).GetField("button", Priv)?.GetValue(b) as Button;
                var host = button != null ? button.transform : b.transform;
                var img = NewImage(host, tex);
                img.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
                var rt = (RectTransform)img.transform;
                float w = RowIconHeight * NoteIcons.Aspect(tex);
                rt.anchorMin = rt.anchorMax = new Vector2(0f, 0.5f);
                rt.pivot = new Vector2(0f, 0.5f);
                rt.anchoredPosition = new Vector2(6f, 0f);
                rt.sizeDelta = new Vector2(w, RowIconHeight);
                var label = typeof(ButtonComponent).GetField("label", Priv)?.GetValue(b) as TextMeshProUGUI;
                if (label != null)
                {
                    label.margin = new Vector4(w + 14f, 0f, 6f, 0f);
                    label.alignment = TextAlignmentOptions.MidlineLeft;
                }
            }
            catch (Exception e) { Debug.LogWarning("[HumanizedMapFix] 圖示加入失敗: " + e.Message); }
        }

        static string Label(Issue i)
        {
            string tag = i.fix != null ? "[可修]" : "[提示]";
            string kind = i.kind == IssueKind.Reset ? "復位" : i.kind == IssueKind.Strain ? "吃力" : "擋視線";
            return $"{tag} {Time(i.note)} {kind}: {i.detail}";
        }

        static string Time(RawNote n)
        {
            float t = Math.Max(0f, n.time);
            return $"{(int)(t / 60)}:{t % 60:00.0} (拍 {n.beat:0.###})";
        }

        // ---------------- 跳轉 / 選取 ----------------

        static void Jump(Issue i)
        {
            var atsc = UnityEngine.Object.FindObjectOfType<AudioTimeSyncController>();
            float beat = i.prev != null ? i.prev.beat : i.note.beat;
            if (atsc != null) atsc.MoveToJsonTime(beat);

            var notes = new List<RawNote> { i.note };
            if (i.prev != null) notes.Add(i.prev);
            if (i.fix != null) notes.AddRange(i.fix.notes);
            var col = BeatmapObjectContainerCollection.GetCollectionForType(ObjectType.Note);
            SelectionController.DeselectAll(false);
            foreach (var n in notes.Distinct())
                if (col.ContainsObject(n.src)) SelectionController.Select(n.src, true, false, false);
            BeatmapObjectContainerCollection.RefreshAllPools(false);
        }

        // ---------------- 套用 (ChroMapper 的動作, Ctrl+Z 還原) ----------------

        static void Apply(List<Fix> fixes, string what)
        {
            var col = BeatmapObjectContainerCollection.GetCollectionForType(ObjectType.Note);
            var notes = fixes.SelectMany(f => f.notes).Distinct().ToList();
            if (notes.Any(n => !col.ContainsObject(n.src) || n.src.CutDirection != n.srcD || n.src.PosX != n.x || n.src.PosY != n.y))
            {
                PersistentUI.Instance.DisplayMessage("譜面在分析之後改過了, 請重新分析", PersistentUI.DisplayMessageType.Bottom);
                result = null; ClearIcons();
                return;
            }

            var original = new List<BaseObject>();
            var edited = new List<BaseObject>();
            foreach (var n in notes)
            {
                var e = BeatmapFactory.Clone(n.src);
                foreach (var f in fixes.Where(f => f.notes.Contains(n)))
                {
                    var (x, y, dd) = f.After(n);
                    e.PosX = x; e.PosY = y; e.CutDirection = dd;
                }
                e.WriteCustom();
                original.Add(n.src);
                edited.Add(e);
            }
            SelectionController.DeselectAll(false);
            BeatmapActionContainer.AddAction(new BeatmapObjectModifiedCollectionAction(edited, original, "Humanized MapFix: " + what), true);

            var atsc = UnityEngine.Object.FindObjectOfType<AudioTimeSyncController>();
            if (atsc != null && fixes.Count == 1) atsc.MoveToJsonTime(notes.Min(n => n.beat));
            result = null; ClearIcons();   // 物件已經換成新的, 下次開啟時重新分析
            PersistentUI.Instance.DisplayMessage($"已{what}, 改了 {edited.Count} 個方塊 (Ctrl+Z 還原)", PersistentUI.DisplayMessageType.Bottom);
        }

        /// <summary>分析結果還對得上目前的譜嗎 (使用者自己改過、或復原/重做過就對不上)</summary>
        static bool StillValid(Result r)
        {
            var col = BeatmapObjectContainerCollection.GetCollectionForType(ObjectType.Note);
            if (col == null) return false;
            var notes = r.issues.SelectMany(i => new[] { i.note, i.prev }).Concat(r.fixes.SelectMany(f => f.notes));
            return notes.Where(n => n != null).All(n => col.ContainsObject(n.src) && n.src.CutDirection == n.srcD && n.src.PosX == n.x && n.src.PosY == n.y);
        }

        // ---------------- 分析 ----------------

        static void Analyze(bool reopen)
        {
            if (runner == null)
            {
                var go = new GameObject("HumanizedMapFix");
                UnityEngine.Object.DontDestroyOnLoad(go);
                runner = go.AddComponent<Runner>();
            }
            PersistentUI.Instance.DisplayMessage("Humanized MapFix: 分析中…", PersistentUI.DisplayMessageType.Bottom);
            runner.StartCoroutine(AnalyzeLater(reopen));
        }

        static IEnumerator AnalyzeLater(bool reopen)
        {
            yield return null;   // 先讓訊息畫出來
            yield return null;
            try
            {
                string err = LoadModel();
                if (err != null) { PersistentUI.Instance.DisplayMessage(err, PersistentUI.DisplayMessageType.Bottom); yield break; }
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var doc = EditorMap.Read();
                ClearIcons();
                result = Analyzer.Run(doc, new Options { Mode = mode });
                page = 0;
                Debug.Log($"[HumanizedMapFix] {doc.map.songName} {doc.map.difficulty}: {string.Join(" | ", result.log)} ({sw.ElapsedMilliseconds} ms)");
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                PersistentUI.Instance.DisplayMessage("Humanized MapFix 分析失敗: " + e.Message, PersistentUI.DisplayMessageType.Bottom);
                yield break;
            }
            if (reopen) ShowMain();
        }

        static string modelChoice = PlayerPrefs.GetString("HumanizedMapFix.Model", "");   // "" = 內建, 否則是模型資料夾裡的檔名
        static string loadedModel;

        /// <summary>自己的模型放這裡: ChroMapper\Plugins\HumanizedMapFix\*.mfmodel</summary>
        static string ModelDir()
        {
            string dir = System.IO.Path.Combine(System.IO.Directory.GetParent(Application.dataPath).FullName, "Plugins", "HumanizedMapFix");
            try { System.IO.Directory.CreateDirectory(dir); } catch { }
            return dir;
        }

        static List<string> ModelFiles()
        {
            try { return System.IO.Directory.GetFiles(ModelDir(), "*" + MfModelFile.Extension).Select(System.IO.Path.GetFileName).OrderBy(x => x).ToList(); }
            catch { return new List<string>(); }
        }

        static string ModelLabel(string choice) => string.IsNullOrEmpty(choice) ? "內建" : System.IO.Path.GetFileNameWithoutExtension(choice);

        /// <summary>載入選擇的人體模型 (內建的或資料夾裡的 .mfmodel, 只有身體的部分). 回傳錯誤訊息或 null</summary>
        static string LoadModel()
        {
            string choice = modelChoice;
            if (!string.IsNullOrEmpty(choice) && !System.IO.File.Exists(System.IO.Path.Combine(ModelDir(), choice))) choice = "";
            if (choice == loadedModel && BotPlay.ModelManager.Current != null) return null;
            byte[] bytes;
            if (string.IsNullOrEmpty(choice))
            {
                using (var st = typeof(HumanizedMapFix).Assembly.GetManifestResourceStream("HumanizedMapFix.default.mfmodel"))
                {
                    if (st == null) return "插件裡找不到內建的人體模型";
                    using (var ms = new System.IO.MemoryStream()) { st.CopyTo(ms); bytes = ms.ToArray(); }
                }
            }
            else bytes = System.IO.File.ReadAllBytes(System.IO.Path.Combine(ModelDir(), choice));
            var m = MfModelFile.Unpack(bytes, out string json);
            Analyzer.UseModel(m, json, ModelLabel(choice));
            loadedModel = choice;
            return null;
        }

        sealed class Runner : MonoBehaviour { }

        // ---------------- 外觀 ----------------

        static bool fontChecked;

        /// <summary>ChroMapper 的字型沒有繁體中文或箭頭時, 借用 Windows 的微軟正黑體當備用字型</summary>
        static void EnsureFont()
        {
            if (fontChecked) return;
            fontChecked = true;
            try
            {
                var main = TMP_Settings.defaultFontAsset;
                if (main == null || "復吃↑↗•".All(ch => main.HasCharacter(ch, true))) return;
                foreach (string name in new[] { "Microsoft JhengHei UI", "Microsoft JhengHei", "Microsoft YaHei UI", "Segoe UI Symbol" })
                {
                    var font = Font.CreateDynamicFontFromOSFont(name, 32);
                    var fa = font != null ? TMP_FontAsset.CreateFontAsset(font) : null;
                    if (fa == null) continue;
                    if (main.fallbackFontAssetTable == null) main.fallbackFontAssetTable = new List<TMP_FontAsset>();
                    main.fallbackFontAssetTable.Add(fa);
                }
            }
            catch (Exception e) { Debug.LogWarning("[HumanizedMapFix] 備用字型載入失敗: " + e.Message); }
        }

        /// <summary>工具列圖示: 一上一下的兩個箭頭 (揮刀的來回)</summary>
        static Sprite Icon()
        {
            const int S = 64;
            var tex = new Texture2D(S, S, TextureFormat.RGBA32, false);
            var px = new Color32[S * S];
            var white = new Color32(255, 255, 255, 255);
            void Tri(int cx, int tipY, int dir)
            {
                for (int k = 0; k < 14; k++)
                    for (int x = cx - k; x <= cx + k; x++) px[(tipY + dir * k) * S + x] = white;
                for (int y = 0; y < 22; y++)
                    for (int x = cx - 4; x <= cx + 4; x++) px[(tipY + dir * (14 + y)) * S + x] = white;
            }
            Tri(20, 58, -1);   // 往上的箭頭 (y 往上)
            Tri(44, 5, 1);     // 往下的箭頭
            tex.SetPixels32(px);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, S, S), new Vector2(0.5f, 0.5f), 100f);
        }
    }
}
