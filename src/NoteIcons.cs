using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace MapFix
{
    /// <summary>
    /// 小圖示: 和 ChroMapper 左上角的預覽一樣的 4×3 格子, 一刀一格. 這一手的方塊是實色, 同時間另一手的方塊半透明.
    /// </summary>
    static class NoteIcons
    {
        const int Cell = 18, GridW = Cell * 4 + 2, GridH = Cell * 3 + 2, Gap = 10;
        static readonly Color32 Red = new Color32(214, 40, 40, 255), Blue = new Color32(36, 140, 230, 255);
        static readonly Color32 Bg = new Color32(52, 52, 56, 255), Line = new Color32(110, 110, 116, 255), White = new Color32(255, 255, 255, 255);
        static readonly Color32 Clear = new Color32(0, 0, 0, 0), ArrowGap = new Color32(150, 150, 150, 255);

        public static float Aspect(Texture2D t) => (float)t.width / t.height;

        /// <summary>依時間順序畫出幾刀. state: 每個方塊要畫的位置和方向 (改前 / 改後)</summary>
        public static Texture2D Draw(EditorMap doc, IEnumerable<Stroke> strokes, Func<RawNote, (int x, int y, int d)> state)
        {
            var list = strokes.Distinct().OrderBy(s => s.t0).Take(8).ToList();
            int n = Math.Max(1, list.Count);
            int w = n * GridW + (n - 1) * Gap, h = GridH;
            var px = new Color32[w * h];
            for (int i = 0; i < px.Length; i++) px[i] = Clear;

            for (int f = 0; f < list.Count; f++)
            {
                int ox = f * (GridW + Gap);
                var st = list[f];
                // 格子
                for (int y = 0; y < GridH; y++)
                    for (int x = 0; x < GridW; x++)
                        px[y * w + ox + x] = (x % Cell == 0 || y % Cell == 0 || x == GridW - 1 || y == GridH - 1) ? Line : Bg;
                // 另一手同時間的方塊 (半透明), 再畫這一刀
                foreach (var o in doc.notes.Where(o => o.left != st.left && Math.Abs(o.time - st.t0) < 0.03f))
                    Note(px, w, ox, o, state(o), true);
                foreach (var nt in st.notes) Note(px, w, ox, nt, state(nt), false);
                // 兩格之間的小箭頭 (時間順序)
                if (f + 1 < list.Count)
                    for (int k = 0; k < 4; k++)
                        for (int y = GridH / 2 - (3 - k); y <= GridH / 2 + (3 - k); y++)
                            px[y * w + ox + GridW + 3 + k] = ArrowGap;
            }

            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            tex.SetPixels32(px);
            tex.Apply();
            return tex;
        }

        static void Note(Color32[] px, int w, int ox, RawNote n, (int x, int y, int d) s0, bool dim)
        {
            Color32 c = n.left ? Red : Blue;
            if (dim) c = new Color32((byte)(c.r * 0.45f + 52 * 0.55f), (byte)(c.g * 0.45f + 52 * 0.55f), (byte)(c.b * 0.45f + 56 * 0.55f), 255);
            int d = s0.d, x0 = ox + 1 + s0.x * Cell + 2, y0 = 1 + s0.y * Cell + 2, s = Cell - 4;
            for (int y = 0; y < s; y++)
                for (int x = 0; x < s; x++) px[(y0 + y) * w + x0 + x] = c;

            Color32 mark = dim ? new Color32(170, 170, 170, 255) : White;
            float cx = x0 + s / 2f, cy = y0 + s / 2f;
            if (d >= 8 || d < 0)
            {
                for (int y = 0; y < s; y++)
                    for (int x = 0; x < s; x++)
                    {
                        float dx = x0 + x + 0.5f - cx, dy = y0 + y + 0.5f - cy;
                        if (dx * dx + dy * dy <= 6.5f) px[(y0 + y) * w + x0 + x] = mark;
                    }
                return;
            }
            // 箭頭: 指向切的方向的三角形 (角度從正上方順時針; 圖片 y 往上)
            float ang = Dirs.AngleOf(d, n.a) * Mathf.Deg2Rad;
            var u = new Vector2(Mathf.Sin(ang), Mathf.Cos(ang));
            var p = new Vector2(-u.y, u.x);
            var c0 = new Vector2(cx, cy);
            Vector2 A = c0 + u * 6.5f, B = c0 - u * 1f + p * 5.5f, C = c0 - u * 1f - p * 5.5f;
            for (int y = 0; y < s; y++)
                for (int x = 0; x < s; x++)
                    if (Inside(new Vector2(x0 + x + 0.5f, y0 + y + 0.5f), A, B, C)) px[(y0 + y) * w + x0 + x] = mark;
        }

        static bool Inside(Vector2 q, Vector2 a, Vector2 b, Vector2 c)
        {
            float Cross(Vector2 o, Vector2 e, Vector2 r) => (e.x - o.x) * (r.y - o.y) - (e.y - o.y) * (r.x - o.x);
            float d1 = Cross(a, b, q), d2 = Cross(b, c, q), d3 = Cross(c, a, q);
            bool neg = d1 < 0 || d2 < 0 || d3 < 0, pos = d1 > 0 || d2 > 0 || d3 > 0;
            return !(neg && pos);
        }
    }
}
