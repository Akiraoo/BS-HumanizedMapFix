using System;
using System.Collections.Generic;
using System.Linq;
#if !MAPFIX_HARNESS
using Beatmap.Base;
using Beatmap.Enums;
#endif
using BotPlay;

namespace MapFix
{
    /// <summary>編輯器裡的一個方塊 (紅/藍). src 是 ChroMapper 的物件, 修正時複製一份改方向</summary>
    sealed class RawNote
    {
#if !MAPFIX_HARNESS
        public BaseNote src;
#endif
        public float beat;
        public int x, y, c, d;
        public float a;
        public string locked;      // 不能改的原因 (弧線 / 鏈條端點 / 自訂方向); null = 可以改
        public NoteData nd;        // 對應的生成器方塊 (時間用它的, 秒)
        public int srcD;           // 讀取時編輯器裡的方向值 (用來判斷分析結果是否過期)

        public float time => nd.time;
        public bool left => c == 0;
        public float angle => Dirs.AngleOf(d, a);
    }

    /// <summary>生成器要的整張譜 (秒)</summary>
    sealed class LoadedMap
    {
        public string songName = "", difficulty = "";
        public float bpm, njs, offset;
        public List<NoteData> notes = new List<NoteData>();      // 要切的方塊 (含鏈條切片), 按時間排序
        public List<NoteData> bombs = new List<NoteData>();
        public List<ObstacleData> obstacles = new List<ObstacleData>();
        public Dictionary<NoteData, float> baseOffset = new Dictionary<NoteData, float>(RefEq<NoteData>.Instance);
    }

    sealed class RefEq<T> : IEqualityComparer<T> where T : class
    {
        public static readonly RefEq<T> Instance = new RefEq<T>();
        public bool Equals(T a, T b) => ReferenceEquals(a, b);
        public int GetHashCode(T o) => System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o);
    }

    /// <summary>從 ChroMapper 目前開著的難度讀出方塊 / 炸彈 / 牆 / 弧線 / 鏈條 (包含還沒存檔的修改)</summary>
    sealed class EditorMap
    {
        public List<RawNote> notes = new List<RawNote>();
        public LoadedMap map = new LoadedMap();
        public Dictionary<NoteData, RawNote> byNd = new Dictionary<NoteData, RawNote>(RefEq<NoteData>.Instance);

#if !MAPFIX_HARNESS
        static List<T> Loaded<T>(ObjectType type) where T : BaseObject =>
            BeatmapObjectContainerCollection.GetCollectionForType(type)?.LoadedObjects.OfType<T>().ToList() ?? new List<T>();

        public static EditorMap Read()
        {
            var song = BeatSaberSongContainer.Instance;
            var doc = new EditorMap();
            var m = doc.map;
            m.bpm = song.Info.BeatsPerMinute;
            m.songName = song.Info.SongName ?? "";
            m.difficulty = song.MapDifficultyInfo?.Difficulty ?? "";
            m.njs = song.MapDifficultyInfo?.NoteJumpSpeed ?? 0f;
            m.offset = song.MapDifficultyInfo?.NoteStartBeatOffset ?? 0f;
            if (m.njs <= 0f) m.njs = MotionGenerator.DefaultNjs(m.difficulty);
            float Sec(float songBpmBeat) => songBpmBeat * 60f / m.bpm;

            foreach (var n in Loaded<BaseNote>(ObjectType.Note))
            {
                int x = Math.Max(0, Math.Min(3, n.PosX)), y = Math.Max(0, Math.Min(2, n.PosY));
                var nd = new NoteData
                {
                    beat = n.JsonTime, time = Sec(n.SongBpmTime), lineIndex = x, noteLineLayer = (NoteLineLayer)y,
                };
                if (n.Type == 3)
                {
                    nd.colorType = ColorType.None; nd.cutDirection = NoteCutDirection.None;
                    nd.gameplayType = NoteData.GameplayType.Bomb; nd.scoringType = NoteData.ScoringType.NoScore;
                    m.bombs.Add(nd);
                    continue;
                }
                if (n.Type != 0 && n.Type != 1 && n.Color != 0 && n.Color != 1) continue;
                int c = n.Color == 1 ? 1 : 0, d = n.CutDirection;
                nd.colorType = c == 0 ? ColorType.ColorA : ColorType.ColorB;
                nd.cutDirection = (NoteCutDirection)(d >= 0 && d <= 8 ? d : 8);
                nd.cutDirectionAngleOffset = n.AngleOffset;
                m.notes.Add(nd);
                var r = new RawNote { src = n, beat = n.JsonTime, x = x, y = y, c = c, d = d >= 0 && d <= 8 ? d : 8, a = n.AngleOffset, nd = nd, srcD = d };
                if (d < 0 || d > 8 || x != n.PosX || y != n.PosY) r.locked = "Mapping Extensions 方塊";
                else if (n.CustomDirection != null) r.locked = "自訂方向 (Chroma)";
                else if (n.CustomCoordinate != null) r.locked = "自訂座標 (Noodle)";
                doc.notes.Add(r);
            }

            RawNote Find(float beat, int x, int y, int c) =>
                doc.notes.FirstOrDefault(r => Math.Abs(r.beat - beat) < 1e-3f && r.x == x && r.y == y && r.c == c);

            // 鏈條: 頭方塊變成 ChainHead, 切片和 BotPlay 的 MapLoader 一樣產生
            foreach (var ch in Loaded<BaseChain>(ObjectType.Chain))
            {
                var head = Find(ch.JsonTime, ch.PosX, ch.PosY, ch.Color);
                if (head != null)
                {
                    head.nd.gameplayType = NoteData.GameplayType.BurstSliderHead;
                    head.nd.scoringType = NoteData.ScoringType.ChainHead;
                    head.locked = head.locked ?? "鏈條";
                }
                float t0 = Sec(ch.SongBpmTime), t1 = Sec(ch.TailSongBpmTime);
                int sc = Math.Max(2, ch.SliceCount);
                for (int i = 1; i < sc; i++)
                    m.notes.Add(new NoteData
                    {
                        beat = ch.JsonTime, time = t0 + (t1 - t0) * i / (sc - 1),
                        lineIndex = Math.Max(0, Math.Min(3, i < sc - 1 ? ch.PosX : ch.TailPosX)),
                        noteLineLayer = (NoteLineLayer)Math.Max(0, Math.Min(2, i < sc - 1 ? ch.PosY : ch.TailPosY)),
                        colorType = ch.Color == 0 ? ColorType.ColorA : ColorType.ColorB, cutDirection = NoteCutDirection.Any,
                        gameplayType = NoteData.GameplayType.BurstSliderElement, scoringType = NoteData.ScoringType.ChainLink,
                    });
            }

            // 弧線: 頭尾方塊的方向和弧線綁在一起, 不改
            foreach (var a in Loaded<BaseArc>(ObjectType.Arc))
            {
                var head = Find(a.JsonTime, a.PosX, a.PosY, a.Color);
                var tail = a.TailJsonTime <= a.JsonTime + 1e-3f ? null : Find(a.TailJsonTime, a.TailPosX, a.TailPosY, a.Color);
                if (head != null)
                {
                    head.locked = head.locked ?? "弧線起點";
                    var s = head.nd.scoringType;
                    head.nd.scoringType = s == NoteData.ScoringType.Normal ? NoteData.ScoringType.ArcHead
                                        : s == NoteData.ScoringType.ArcTail ? NoteData.ScoringType.ArcHeadArcTail : s;
                }
                if (tail != null)
                {
                    tail.locked = tail.locked ?? "弧線終點";
                    var s = tail.nd.scoringType;
                    tail.nd.scoringType = s == NoteData.ScoringType.Normal ? NoteData.ScoringType.ArcTail
                                        : s == NoteData.ScoringType.ArcHead ? NoteData.ScoringType.ArcHeadArcTail
                                        : s == NoteData.ScoringType.ChainHead ? NoteData.ScoringType.ChainHeadArcTail : s;
                }
            }

            foreach (var o in Loaded<BaseObstacle>(ObjectType.Obstacle))
            {
                float t0 = Sec(o.SongBpmTime);
                m.obstacles.Add(new ObstacleData
                {
                    time = t0, duration = Sec(o.SongBpmTime + o.DurationSongBpm) - t0,
                    lineIndex = o.PosX, width = o.Width, lineLayer = (NoteLineLayer)Math.Max(0, Math.Min(2, o.PosY)), height = o.Height,
                });
            }

            m.notes.Sort((p, q) => p.time.CompareTo(q.time));
            m.bombs.Sort((p, q) => p.time.CompareTo(q.time));
            m.obstacles.Sort((p, q) => p.time.CompareTo(q.time));
            foreach (var nd in m.notes) m.baseOffset[nd] = nd.cutDirectionAngleOffset;
            doc.notes = doc.notes.OrderBy(n => n.time).ThenBy(n => n.c).ToList();
            foreach (var r in doc.notes) doc.byNd[r.nd] = r;
            return doc;
        }
#endif

        /// <summary>
        /// 生成前重新整理角度偏移: 還原譜面原本的偏移, 再做一次遊戲的"同排方塊"對齊 (方向改過的話對齊結果會變).
        /// 和 BotPlay 的 MapLoader.SnapStackAngles 相同.
        /// </summary>
        public static void PrepareAngles(LoadedMap map, List<NoteData> notes)
        {
            foreach (var n in notes) n.cutDirectionAngleOffset = map.baseOffset.TryGetValue(n, out float a) ? a : 0f;
            for (int i = 0; i < notes.Count;)
            {
                int e = i;
                while (e + 1 < notes.Count && Math.Abs(notes[e + 1].time - notes[i].time) < 1e-4f) e++;
                foreach (var color in new[] { ColorType.ColorA, ColorType.ColorB })
                {
                    var row = new List<NoteData>();
                    for (int k = i; k <= e; k++)
                        if (notes[k].colorType == color && notes[k].gameplayType != NoteData.GameplayType.BurstSliderElement) row.Add(notes[k]);
                    if (row.Count != 2) continue;
                    var a = row[0]; var b = row[1];
                    if (a.cutDirection != b.cutDirection || a.cutDirection == NoteCutDirection.Any || a.cutDirection == NoteCutDirection.None) continue;
                    float dx = b.lineIndex - a.lineIndex, dy = (int)b.noteLineLayer - (int)a.noteLineLayer;
                    float cut = BotPlayMath.GetCutAngle(a) + a.cutDirectionAngleOffset;
                    float line = (float)(Math.Atan2(dx, dy) * 180.0 / Math.PI);
                    float d = DeltaDeg(cut, line);
                    if (Math.Abs(d) > 90f) d = DeltaDeg(cut, line + 180f);
                    if (Math.Abs(d) > 40f) continue;
                    a.cutDirectionAngleOffset = -d;
                    b.cutDirectionAngleOffset = -d;
                }
                i = e + 1;
            }
        }

        static float DeltaDeg(float from, float to)
        {
            float d = (to - from) % 360f;
            if (d > 180f) d -= 360f;
            if (d < -180f) d += 360f;
            return d;
        }
    }
}
