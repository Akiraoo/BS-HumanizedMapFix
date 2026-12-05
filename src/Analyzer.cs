using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BotPlay;
using BotPlay.Core;
using Newtonsoft.Json;

namespace MapFix
{
    enum PlayStyle { Acc, Tech }

    sealed class Options
    {
        public PlayStyle Mode = PlayStyle.Acc;
        public float SameGap = 1.2f;       // Acc: 同方向的兩刀間隔不到這麼多秒就算復位 (中間沒有休息)
        public float TurnGap = 0.2f;       // Acc: 轉 90° 間隔不到這麼多秒也算
        public float TechResetGap = 0.6f;  // Tech: 代價超過 "同方向、間隔這麼多秒" 才算 (BotPlay 的 TransitionCost)
        public float StrainMin = 30f;      // 動作要超出 p99 這麼多度才算吃力 (真人 Payphone 每刀中位數 0°, p90 17°)
        public bool Parity = true, Strain = true;
    }

    static class Analyzer
    {
        const float MinGain = 5f;          // 吃力至少要少這麼多度才值得改 (Acc 要 10°)
        const float Rot90Penalty = 5f;
        const int MaxRun = 4;              // 修復位時最多連續反轉幾刀
        const float StrokeChangeCost = 1.5f; // 每多改一刀的代價 (和復位代價同一個尺度)
        const float ResetWeight = 5f;      // 每少一個復位的價值

        /// <summary>分析目前編輯器裡的難度. 模型要先用 LoadModel 載入</summary>
        public static Result Run(EditorMap doc, Options o)
        {
            var r = new Result { doc = doc, modelId = ModelManager.CurrentId };
            var touched = new HashSet<RawNote>();
            try
            {
                if (o.Parity) ParityPass(doc, o, r, touched);
                if (o.Strain) StrainPass(doc, o, r, touched);

                // 全部修正套上之後的復位 (吃力的修正也可能順便解掉復位)
                foreach (bool left in new[] { true, false }) r.resetsAfter += Parity.Resets(doc, left, o).Count;
                foreach (var i in r.issues.Where(i => i.kind == IssueKind.Reset && i.fix == null))
                {
                    if (Parity.StillReset(doc, i.note, o)) continue;
                    i.fix = r.fixes.Where(f => Math.Abs(f.time - i.note.time) < 3f).OrderBy(f => Math.Abs(f.time - i.note.time)).FirstOrDefault();
                    if (i.fix != null) i.note2 = null;
                }
            }
            finally
            {
                foreach (var n in doc.notes) Cur(n, n.d);   // 記憶體裡的生成器方塊還原成原譜
            }
            r.issues = r.issues.OrderBy(i => i.note.time).ToList();
            r.fixes = r.fixes.OrderBy(f => f.time).ToList();
            for (int i = 0; i < r.fixes.Count; i++) r.fixes[i].id = i + 1;
            r.log.Add($"復位 {r.resetsBefore} -> {r.resetsAfter}   吃力的刀 {r.strainBefore} -> {r.strainAfter}   修正 {r.fixes.Count} 組");
            return r;
        }

        static void Cur(RawNote n, int d) => n.nd.cutDirection = (NoteCutDirection)d;
        static int CurD(RawNote n) => (int)n.nd.cutDirection;
        static string Hand(bool left) => left ? "左手" : "右手";

        // ---------------- 復位 ----------------

        static string Describe(Transition t) =>
            $"{Hand(t.next.left)}{(t.angle < 67.5f ? "同方向連揮" : $"轉 {t.angle:F0}° 太急")}, 只隔 {Math.Max(0f, t.gap):F2} 秒";

        static void ParityPass(EditorMap doc, Options o, Result r, HashSet<RawNote> touched)
        {
            var issues = new List<Issue>();
            foreach (bool left in new[] { true, false })
                foreach (var t in Parity.Resets(doc, left, o))
                {
                    r.resetsBefore++;
                    if (t.next.first == null || t.prev.first == null) continue;
                    issues.Add(new Issue
                    {
                        kind = IssueKind.Reset, note = t.next.first, prev = t.prev.first, value = t.gap,
                        strokes = new List<Stroke> { t.prev, t.next }, detail = Describe(t),
                    });
                }
            issues = issues.OrderBy(i => i.note.time).ToList();
            r.issues.AddRange(issues);

            foreach (var issue in issues)
            {
                if (issue.fix != null || issue.note2 != null) continue;
                if (!Parity.StillReset(doc, issue.note, o))
                {
                    issue.fix = r.fixes.LastOrDefault();   // 前面的修正已經順便解掉
                    continue;
                }
                // 雙手同時的復位 (對稱的配置): 兩手都改得了才改, 不然只改一手會破壞配置
                var mate = issues.FirstOrDefault(x => x != issue && x.note.left != issue.note.left && x.fix == null &&
                                                      Math.Abs(x.note.time - issue.note.time) < 0.03f && Parity.StillReset(doc, x.note, o));
                var f1 = BestFlip(doc, o, issue.note, touched, out string why1);
                Fix f2 = null; string why2 = null;
                if (mate != null) f2 = BestFlip(doc, o, mate.note, touched, out why2);
                if (f1 == null || (mate != null && f2 == null))
                {
                    if (mate == null) { issue.note2 = why1; continue; }
                    issue.note2 = mate.note2 = "雙手同時的復位, 只改得了一手會破壞配置, 不自動改";
                    continue;
                }
                if (f2 != null)
                {
                    f1.changes.AddRange(f2.changes);
                    f1.strokes.AddRange(f2.strokes);
                    f1.reason += "; " + f2.reason;
                }
                foreach (var c in f1.changes) { Cur(c.note, c.to); touched.Add(c.note); }
                r.fixes.Add(f1);
                issue.fix = f1;
                if (mate != null) mate.fix = f1;
            }
        }

        /// <summary>
        /// 這個復位的最佳修法: 從這一刀往後 (或從上一刀往前) 連續反轉幾刀的箭頭, 用 BotPlay 的規劃重新算整段 (點塊會跟著重新規劃),
        /// 選復位最少、代價最低、改得最少的. 這一段的復位沒有變少就不改.
        /// </summary>
        static Fix BestFlip(EditorMap doc, Options o, RawNote note, HashSet<RawNote> touched, out string why)
        {
            bool left = note.left;
            var S = Parity.Strokes(doc, left, note.time - 10f, note.time + 10f);
            int k = S.FindIndex(s => s.notes.Contains(note));
            why = "反轉前後幾刀都會多出別的復位, 不自動改";
            if (k < 0) return null;
            string lockSeen = null;

            var runs = new List<(int a, int b)>();
            for (int e = k; e < S.Count && e < k + MaxRun; e++) runs.Add((k, e));
            for (int s = k - 1; s >= 0 && s > k - 1 - MaxRun; s--) runs.Add((s, k - 1));

            Fix best = null; float bestValue = 0f;
            foreach (var (a, b) in runs)
            {
                var run = S.GetRange(a, b - a + 1);
                var lk = run.Select(s => s.locked).FirstOrDefault(x => x != null);
                if (lk != null) { lockSeen = lockSeen ?? lk; continue; }
                var arrows = run.SelectMany(s => s.arrows).ToList();
                if (arrows.Count == 0 || arrows.Any(touched.Contains)) continue;

                float from = run[0].t0 - 2.5f, to = run[run.Count - 1].t1 + 2.5f;
                var before = Parity.Score(doc, left, o, from, to);
                var saved = arrows.Select(n => (n, CurD(n))).ToList();
                foreach (var n in arrows) Cur(n, Dirs.Flip(CurD(n)));
                var after = Parity.Score(doc, left, o, from, to);
                bool solved = !Parity.StillReset(doc, note, o);
                foreach (var (n, d) in saved) Cur(n, d);
                if (!solved || after.count >= before.count) continue;

                int changed = run.Count(s => s.arrows.Count > 0);
                float value = ResetWeight * (before.count - after.count) + (before.cost - after.cost) - StrokeChangeCost * changed;
                if (value <= bestValue) continue;
                bestValue = value;
                best = new Fix { kind = IssueKind.Reset, strokes = run.ToList() };
                foreach (var n in arrows) best.changes.Add((n, CurD(n), Dirs.Flip(CurD(n))));
                best.reason = $"{Hand(left)}反轉 {changed} 刀 ({arrows.Count} 個方塊), 這一段的復位 {before.count} -> {after.count}";
            }
            if (best == null && lockSeen != null) why = $"前後有{lockSeen}, 能反轉的都會多出別的復位, 不自動改";
            return best;
        }

        // ---------------- 手腕吃力 ----------------

        static void StrainPass(EditorMap doc, Options o, Result r, HashSet<RawNote> touched)
        {
            var strain = new Strain(doc.map);

            // 吃力先照原譜量 (復位修正暫時拿掉)
            var parityDirs = doc.notes.Select(n => (n, CurD(n))).ToList();
            foreach (var n in doc.notes) Cur(n, n.d);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var before = strain.Measure();
            r.log.Add($"整張譜生成一次 {sw.ElapsedMilliseconds} ms");
            var flagged = before.Where(kv => kv.Value > o.StrainMin && doc.byNd.ContainsKey(kv.Key)).Select(kv => doc.byNd[kv.Key]).ToHashSet();
            r.strainBefore = flagged.Count;
            foreach (var (n, d) in parityDirs) Cur(n, d);

            var S = new Dictionary<bool, List<Stroke>> { [true] = Parity.Strokes(doc, true), [false] = Parity.Strokes(doc, false) };
            foreach (bool left in new[] { true, false })
            {
                foreach (var st in S[left])
                {
                    var bad = st.notes.Where(flagged.Contains).ToList();
                    if (bad.Count == 0) continue;
                    float worst = bad.Max(n => before[n.nd]);
                    var issue = new Issue
                    {
                        kind = IssueKind.Strain, note = bad[0], value = worst, strokes = new List<Stroke> { st },
                        detail = $"{Hand(left)}這一刀要超出你手腕平常的極限 {worst:F0}°",
                    };
                    r.issues.Add(issue);
                    if (st.arrows.Count == 0) { issue.note2 = "點塊, 方向由揮法決定, 不自動改"; continue; }
                    if (st.locked != null) { issue.note2 = $"{st.locked}, 不自動改"; continue; }
                    if (st.notes.Any(touched.Contains))
                    {
                        var done = r.fixes.FirstOrDefault(f => f.changes.Any(c => st.notes.Contains(c.note)));
                        if (done != null && done.kind == IssueKind.Strain) issue.fix = done;   // 對稱的另一手已經一起改了
                        else issue.note2 = "這一刀已在復位修正裡改過";
                        continue;
                    }

                    var fix = TryFix(doc, strain, S, left, st, o, touched, out string why);
                    if (fix == null) { issue.note2 = why; continue; }
                    foreach (var c in fix.changes) touched.Add(c.note);
                    r.fixes.Add(fix);
                    issue.fix = fix;
                }
            }

            // 全部修正都套上之後再量一次
            var after = strain.Measure();
            r.strainAfter = after.Count(kv => kv.Value > o.StrainMin && doc.byNd.ContainsKey(kv.Key));
        }

        static readonly int[] Rotations = { 45, -45, 90, -90 };

        /// <summary>另一手同一時間的那一刀, 方向和這一刀左右鏡像 (sign = -1) 或平行 (sign = +1) 時算一組配置, 要一起改</summary>
        static (Stroke st, int sign) Partner(Dictionary<bool, List<Stroke>> S, bool left, Stroke st)
        {
            var a = st.arrows[0];
            foreach (var o in S[!left])
            {
                if (Math.Abs(o.t0 - st.t0) >= 0.03f || o.arrows.Count == 0) continue;
                if (o.arrows[0].d == a.d) return (o, 1);
                if (o.arrows[0].d == Dirs.Mirror(a.d)) return (o, -1);
            }
            return (null, 0);
        }

        static Fix TryFix(EditorMap doc, Strain strain, Dictionary<bool, List<Stroke>> S, bool left, Stroke st, Options o, HashSet<RawNote> touched, out string why)
        {
            var (partner, sign) = Partner(S, left, st);
            if (partner != null && (partner.locked != null || partner.notes.Any(touched.Contains)))
            { why = "另一手同時有一刀 (對稱或平行的配置) 但不能改, 只改一手會破壞配置"; return null; }

            float from = st.t0 - 1f, to = st.t1 + 1f;
            float Score()
            {
                var m = strain.Measure(from, to);
                float w = float.NegativeInfinity;
                foreach (var kv in m)
                    if (partner != null || (kv.Key.colorType == ColorType.ColorA) == left) w = Math.Max(w, kv.Value);
                return w;
            }
            // 改了之後不能多出復位 (照 BotPlay 的規劃重算這一段, 另一手一起改的話也要檢查)
            float pf = st.t0 - 2.5f, pt = st.t1 + 2.5f;
            var parityBase = new[] { true, false }.ToDictionary(h => h, h => Parity.Score(doc, h, o, pf, pt));
            bool ParityOk() => new[] { true, false }.All(h =>
            {
                if (h != left && partner == null) return true;
                var s = Parity.Score(doc, h, o, pf, pt);
                return s.count <= parityBase[h].count && s.cost <= parityBase[h].cost + 0.3f;
            });

            var arrows = st.arrows;
            var pArrows = partner?.arrows ?? new List<RawNote>();
            void Set(int rot)
            {
                foreach (var n in arrows) Cur(n, Dirs.Rotate(n.d, rot));
                foreach (var n in pArrows) Cur(n, Dirs.Rotate(n.d, sign * rot));
            }

            // Acc: 偏好上下直揮, 斜的、橫的方向要明顯更順才選 (Tech 不限)
            float Style(int rot) => o.Mode != PlayStyle.Acc ? 0f
                : arrows.Concat(pArrows).Average(n => AccPenalty(Dirs.Rotate(n.d, pArrows.Contains(n) ? sign * rot : rot)));
            float baseScore = Score();
            int bestRot = 0; float best = baseScore, bestTotal = baseScore + Style(0); int tried = 0;
            foreach (int rot in Rotations)
            {
                Set(rot);
                bool ok = ParityOk();
                float sc = ok ? Score() : float.PositiveInfinity;
                Set(0);
                if (!ok) continue;
                tried++;
                float total = sc + (Math.Abs(rot) > 45 ? Rot90Penalty : 0f) + Style(rot);   // 改動越小越好: 轉 90° 要明顯更好才選
                if (total < bestTotal - 1e-3f) { bestTotal = total; best = sc; bestRot = rot; }
            }
            if (tried == 0) { why = "換方向都會造成復位"; return null; }
            if (bestRot == 0 || baseScore - best < (o.Mode == PlayStyle.Acc ? 2f * MinGain : MinGain)) { why = o.Mode == PlayStyle.Acc ? "換方向也沒有比較順 (或要改成彆扭的斜向)" : "換方向也沒有比較順"; return null; }

            var f = new Fix { kind = IssueKind.Strain, strokes = new List<Stroke> { st } };
            if (partner != null) f.strokes.Add(partner);
            foreach (var n in arrows) f.changes.Add((n, n.d, Dirs.Rotate(n.d, bestRot)));
            foreach (var n in pArrows) f.changes.Add((n, n.d, Dirs.Rotate(n.d, sign * bestRot)));
            Set(bestRot);
            string turn = $"{(bestRot > 0 ? "順" : "逆")}時針 {Math.Abs(bestRot)}°";
            f.reason = partner == null
                ? $"{Hand(left)}方向轉{turn}, 這一段最吃力的地方 {Fmt(baseScore)} -> {Fmt(best)}"
                : $"{Hand(left)}方向轉{turn}, 另一手{(sign < 0 ? "鏡像" : "平行")}地一起轉, 這一段最吃力的地方 {Fmt(baseScore)} -> {Fmt(best)}";
            why = null;
            return f;
        }

        /// <summary>Acc 模式的方向偏好 (度, 加在吃力上比較): 上下 0, 斜向 8, 橫向 15</summary>
        static float AccPenalty(int d) => d <= 1 ? 0f : d <= 3 ? 15f : 8f;

        static string Fmt(float excess) => excess > 0 ? $"超出 {excess:F0}°" : $"還差 {-excess:F0}° 到極限";

        // ---------------- 模型 ----------------

        /// <summary>
        /// 載入模型, 只留身體的部分 (手腕可動範圍、手臂、揮刀動作、身高).
        /// 個人習慣 (style: 點塊角度、切的深度和位置、閃牆、躲炸彈) 拿掉, 改用 BotPlay 內建的預設值,
        /// 檢查結果才不會因為某個人的打法而偏掉.
        /// </summary>
        public static void LoadModel(string path)
        {
            if (Directory.Exists(path)) path = Path.Combine(path, "model.json");
            string json = path.EndsWith(ApModelFile.Extension, StringComparison.OrdinalIgnoreCase)
                ? ApModelFile.Unpack(File.ReadAllBytes(path), out _) : File.ReadAllText(path);
            LoadModelJson(json, Path.GetFileName(path) == "model.json" ? Path.GetFileName(Path.GetDirectoryName(Path.GetFullPath(path))) : Path.GetFileName(path));
        }

        public static void LoadModelJson(string json, string id)
        {
            var m = JsonConvert.DeserializeObject<BotPlayModel>(json);
            string err = m == null ? "模型文件是空的" : m.Validate();
            if (err != null) throw new InvalidDataException(err);
            UseModel(m, json, id);
        }

        public static void UseModel(BotPlayModel m, string json, string id)
        {
            m.style = null;
            ModelManager.Current = m;
            ModelManager.CurrentTrust = ModelTrust.Unpacked;
            ModelManager.CurrentFingerprint = ApModelFile.Fingerprint(json);
            ModelManager.CurrentId = id;
        }
    }
}
