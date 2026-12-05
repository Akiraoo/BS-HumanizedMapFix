using System.Collections.Generic;
using System.Linq;

namespace MapFix
{
    enum IssueKind { Reset, Strain, Vision }

    /// <summary>一個偵測到的問題 (修不修得了都列出來)</summary>
    sealed class Issue
    {
        public IssueKind kind;
        public RawNote note;          // 問題所在的方塊 (復位: 第二刀)
        public RawNote prev;          // 復位: 第一刀
        public List<Stroke> strokes;  // 相關的刀 (畫圖示用, 原譜的方向)
        public float value;           // 復位: 間隔秒數; 吃力: 超出 p99 的度數
        public string detail, note2;  // note2: 沒修時的說明
        public Fix fix;               // null = 沒有修正
    }

    /// <summary>一組一起套用的修改 (同一手、時間相近, 拆開套用可能變更糟)</summary>
    sealed class Fix
    {
        public int id;
        public IssueKind kind;
        public List<(RawNote note, int from, int to)> changes = new List<(RawNote, int, int)>();
        public List<(RawNote note, int x, int y)> moves = new List<(RawNote, int, int)>();   // 移到新的位置
        public List<Stroke> strokes = new List<Stroke>();   // 改到的刀 (畫圖示用)
        public string reason;
        public IEnumerable<RawNote> notes => changes.Select(c => c.note).Concat(moves.Select(m => m.note)).Distinct();
        public float time => notes.Min(n => n.time);
        public bool left => notes.First().left;

        /// <summary>套用後這個方塊的位置和方向</summary>
        public (int x, int y, int d) After(RawNote n)
        {
            int d = n.d, x = n.x, y = n.y;
            foreach (var c in changes) if (c.note == n) d = c.to;
            foreach (var m in moves) if (m.note == n) { x = m.x; y = m.y; }
            return (x, y, d);
        }
    }

    sealed class Result
    {
        public EditorMap doc;
        public string modelId;
        public List<string> log = new List<string>();
        public List<Issue> issues = new List<Issue>();
        public List<Fix> fixes = new List<Fix>();
        public int resetsBefore, resetsAfter, strainBefore, strainAfter, visionBefore, visionAfter;
    }
}
