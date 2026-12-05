using System;
using System.Collections.Generic;
using System.Linq;
using BotPlay;

using UnityEngine;

namespace MapFix
{
    /// <summary>
    /// 手腕吃力: 用 BotPlay 的揮刀規劃照你的模型把譜打一遍, 看每一刀前後劍偏離正前方的角度,
    /// 和模型裡"這個方位上你 p99 能到的角度"比. 超過的度數 = 吃力程度 (生成器會軟壓縮, 最多超過約 20°).
    /// </summary>
    sealed class Strain
    {
        public const float Before = 0.40f, After = 0.30f;
        readonly LoadedMap map;
        readonly float rt;

        public Strain(LoadedMap map)
        {
            this.map = map;
            rt = MotionGenerator.ReactionTime(map.njs, map.bpm, map.offset, out _);
        }

        static List<NoteData> Playable(IEnumerable<NoteData> notes) =>
            notes.Where(n => n.scoringType != NoteData.ScoringType.Ignore && n.gameplayType != NoteData.GameplayType.Bomb &&
                             (n.colorType == ColorType.ColorA || n.colorType == ColorType.ColorB)).ToList();

        /// <summary>整張譜 (或時間範圍內) 每個方塊的吃力度數</summary>
        public Dictionary<NoteData, float> Measure(float from = float.NegativeInfinity, float to = float.PositiveInfinity, float margin = 3f)
        {
            var all = Playable(map.notes.Where(n => n.time >= from - margin && n.time <= to + margin));
            var bombs = map.bombs.Where(n => n.time >= from - margin && n.time <= to + margin).ToList();
            var walls = map.obstacles.Where(o => o.endTime >= from - margin && o.time <= to + margin).ToList();
            var res = new Dictionary<NoteData, float>(RefEq<NoteData>.Instance);
            if (all.Count == 0) return res;

            // 生成器固定從 0 秒開始產生畫格: 只看一小段時, 先把這段平移到開頭, 不然後半首的每一段都要從頭算
            float shift = float.IsNegativeInfinity(from) ? 0f : Math.Max(0f, from - margin - 1f);
            Shift(all, bombs, walls, -shift);
            EditorMap.PrepareAngles(map, all);
            var quiet = Console.Out;
            Console.SetOut(System.IO.TextWriter.Null);   // BotPlay 的生成器會對沒有炸彈的段落一直印警告
            MotionFrames m;
            try { m = MotionGenerator.Generate(all, bombs, walls, map.njs, rt, false, false); }
            finally { Console.SetOut(quiet); Shift(all, bombs, walls, shift); }

            foreach (var n in all)
            {
                if (n.time < from || n.time > to) continue;
                bool left = n.colorType == ColorType.ColorA;
                float t = n.time - shift;
                res[n] = Wanted(Excess(m, left ? m.leftRot : m.rightRot, left, t - Before, t + After));
            }
            return res;
        }

        static void Shift(List<NoteData> notes, List<NoteData> bombs, List<ObstacleData> walls, float dt)
        {
            if (dt == 0f) return;
            foreach (var n in notes) n.time += dt;
            foreach (var n in bombs) n.time += dt;
            foreach (var w in walls) w.time += dt;
        }

        static float Excess(MotionFrames m, Quaternion[] rot, bool left, float t0, float t1)
        {
            int i0 = Math.Max(0, (int)Math.Floor((t0 - m.t0) / m.dt)), i1 = Math.Min(m.count - 1, (int)Math.Ceiling((t1 - m.t0) / m.dt));
            float worst = float.NegativeInfinity;
            for (int i = i0; i <= i1; i++)
            {
                Vector3 f = rot[i] * Vector3.forward;
                float ang = Mathf.Acos(Mathf.Clamp(f.z, -1f, 1f)) * Mathf.Rad2Deg;
                float az = Mathf.Atan2(f.y, f.x) * Mathf.Rad2Deg;
                worst = Math.Max(worst, ang - Limit(left, az));
            }
            return worst;
        }

        /// <summary>
        /// 生成器的限位是軟壓縮: 想超過 x 度, 實際只到 20·tanh(x/20). 反推回 "動作想超出你平常極限幾度".
        /// </summary>
        public static float Wanted(float excess)
        {
            if (excess <= 0f) return excess;
            float u = Math.Min(excess / HumanModel.LimitOver, 0.995f);
            return HumanModel.LimitOver * 0.5f * (float)Math.Log((1 + u) / (1 - u));
        }

        /// <summary>這個方位上的 p99 指向角度 (和 HumanModel 的限位表同一份, 上限 125°)</summary>
        public static float Limit(bool left, float az)
        {
            var p = ModelManager.Require().Hand(left);
            float u = (az - p.limitFirstCenter) / p.limitStep;
            int n = p.limitDeg.Length, i0 = Mathf.FloorToInt(u);
            float w = u - i0;
            int a = ((i0 % n) + n) % n, b = (a + 1) % n;
            return Math.Min(HumanModel.MaxForwardAngle, Mathf.Lerp(p.limitDeg[a], p.limitDeg[b], w));
        }
    }
}
