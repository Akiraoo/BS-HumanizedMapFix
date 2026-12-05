using System;
using System.Collections.Generic;
using System.Linq;
using BotPlay;
using UnityEngine;

namespace MapFix
{
    /// <summary>一刀: BotPlay 揮刀規劃併成同一刀的方塊 (疊塊 / 滑塊 / 鏈條)</summary>
    sealed class Stroke
    {
        public bool left;
        public List<RawNote> notes = new List<RawNote>();   // 編輯器裡的方塊 (鏈條切片不算)
        public NoteData firstNd, lastNd;
        public Vector3 dirFirst, dirLast;                   // 規劃出來的揮動方向 (2D, 點塊是規劃結果)
        public float t0 => firstNd.time;
        public float t1 => lastNd.time;
        public RawNote first => notes.Count > 0 ? notes[0] : null;
        public List<RawNote> arrows => notes.Where(n => n.d < Dirs.Dot).ToList();
        public string locked => notes.Select(n => n.locked).FirstOrDefault(l => l != null);
    }

    /// <summary>相鄰兩刀之間: BotPlay 的轉換代價 (來回揮 0, 同向要復位, 間隔越短越貴)</summary>
    sealed class Transition
    {
        public Stroke prev, next;
        public float gap, cost, angle;
        public bool reset;
    }

    /// <summary>
    /// 復位: 每一刀怎麼揮完全照 BotPlay 的揮刀規劃 (NoteSwingPlanner.PlanDirections: 點塊方向、併刀規則和遊戲裡生成時一樣),
    /// 相鄰兩刀的代價用規劃器自己的 TransitionCost (來回揮 / 滑塊 / 疊塊 = 0).
    /// 算不算復位看模式:
    ///   Acc: 同方向 (夾角 &lt; 67.5°) 間隔不到 SameGap 都算, 轉 90° 太快 (&lt; TurnGap) 也算 —— 一般譜面的標準
    ///   Tech: 代價超過 "同方向、間隔 0.6 秒" 才算 (轉 90° 代價比較低, 要更快才算)
    /// </summary>
    static class Parity
    {
        public static float Threshold(float resetGap) =>
            NoteSwingPlanner.ResetScale * Mathf.Exp(-resetGap / NoteSwingPlanner.ResetTau) + NoteSwingPlanner.ResetBase;

        static bool IsReset(float cost, float angle, float gap, Options o)
        {
            if (cost <= 0f) return false;
            if (o.Mode == PlayStyle.Tech) return cost >= Threshold(o.TechResetGap) - 1e-4f;
            if (angle < 67.5f) return gap < o.SameGap;
            if (angle < 112.5f) return gap < o.TurnGap;
            return false;
        }

        /// <summary>一隻手在 [from, to] 附近的刀 (用目前記憶體裡的方向重新規劃)</summary>
        public static List<Stroke> Strokes(EditorMap doc, bool left, float from = float.NegativeInfinity, float to = float.PositiveInfinity, float margin = 4f)
        {
            var color = left ? ColorType.ColorA : ColorType.ColorB;
            var hand = doc.map.notes.Where(n => n.colorType == color && n.time >= from - margin && n.time <= to + margin).ToList();
            var res = new List<Stroke>();
            if (hand.Count == 0) return res;
            var bombs = doc.map.bombs.Where(b => b.time >= from - margin - 1f && b.time <= to + margin + 1f).ToList();
            EditorMap.PrepareAngles(doc.map, hand);
            var notes = NoteSwingPlanner.PlanDirections(hand, bombs, left ? BotPlayMath.LeftWristBase : BotPlayMath.RightWristBase, left, false,
                                                         out var dir, out var chained);
            Stroke cur = null;
            for (int i = 0; i < notes.Count; i++)
            {
                if (cur == null || !chained[i])
                {
                    cur = new Stroke { left = left, firstNd = notes[i], dirFirst = dir[i] };
                    res.Add(cur);
                }
                cur.lastNd = notes[i]; cur.dirLast = dir[i];
                if (doc.byNd.TryGetValue(notes[i], out var r)) cur.notes.Add(r);
            }
            return res;
        }

        public static List<Transition> Transitions(List<Stroke> s, Options o)
        {
            var res = new List<Transition>();
            for (int k = 1; k < s.Count; k++)
            {
                var a = s[k - 1]; var b = s[k];
                float gap = b.t0 - a.t1;
                float cost = NoteSwingPlanner.TransitionCost(a.lastNd, b.firstNd, a.dirLast, b.dirFirst, gap);
                res.Add(new Transition { prev = a, next = b, gap = gap, cost = cost, angle = Vector3.Angle(a.dirLast, b.dirFirst) });
                res[res.Count - 1].reset = IsReset(cost, res[res.Count - 1].angle, gap, o);
            }
            return res;
        }

        public static List<Transition> Resets(EditorMap doc, bool left, Options o, float from = float.NegativeInfinity, float to = float.PositiveInfinity) =>
            Transitions(Strokes(doc, left, from, to), o).Where(t => t.reset && t.next.t0 >= from && t.next.t0 <= to).ToList();

        /// <summary>這一段的復位數和總代價 (用來比較改之前 / 改之後)</summary>
        public static (int count, float cost) Score(EditorMap doc, bool left, Options o, float from, float to)
        {
            int c = 0; float sum = 0f;
            foreach (var t in Transitions(Strokes(doc, left, from, to), o))
            {
                if (t.next.t0 < from || t.next.t0 > to) continue;
                sum += t.cost;
                if (t.reset) c++;
            }
            return (c, sum);
        }

        /// <summary>這個方塊目前 (記憶體裡) 的前一刀接過來算不算復位</summary>
        public static bool StillReset(EditorMap doc, RawNote note, Options o)
        {
            var t = Transitions(Strokes(doc, note.left, note.time - 1f, note.time + 1f), o)
                .FirstOrDefault(x => x.next.notes.Contains(note));
            return t != null && t.reset;
        }
    }
}
