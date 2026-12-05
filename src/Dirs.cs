using System;

namespace MapFix
{
    /// <summary>切割方向 0..8 (上 下 左 右 左上 右上 左下 右下 點). 角度 = 從正上方順時針.</summary>
    static class Dirs
    {
        public const int Dot = 8;
        static readonly int[] Angle = { 0, 180, 270, 90, 315, 45, 225, 135 };
        static readonly string[] Arrow = { "↑", "↓", "←", "→", "↖", "↗", "↙", "↘", "•" };

        public static string Name(int d) => d >= 0 && d <= 8 ? Arrow[d] : "?";

        /// <summary>方向角度 (度, 順時針); 遊戲的角度偏移是逆時針為正</summary>
        public static float AngleOf(int d, float offset) => d >= 0 && d < 8 ? Angle[d] - offset : float.NaN;

        public static int FromAngle(int deg)
        {
            deg = ((deg % 360) + 360) % 360;
            for (int i = 0; i < 8; i++) if (Angle[i] == deg) return i;
            throw new ArgumentException("不是 45 的倍數: " + deg);
        }

        public static int Rotate(int d, int deg) => d >= 8 ? d : FromAngle(Angle[d] + deg);
        public static int Flip(int d) => Rotate(d, 180);

        /// <summary>左右鏡像 (另一手的對稱方塊)</summary>
        public static int Mirror(int d) => d switch { 2 => 3, 3 => 2, 4 => 5, 5 => 4, 6 => 7, 7 => 6, _ => d };

        /// <summary>兩個方向的夾角 (0..180)</summary>
        public static float Between(float a, float b)
        {
            float x = Math.Abs(((a - b) % 360f + 360f) % 360f);
            return x > 180f ? 360f - x : x;
        }
    }
}
