using System;
using System.IO;
using System.Text;
using BotPlay.Core;
using Newtonsoft.Json;

namespace MapFix
{
    /// <summary>
    /// .mfmodel: BS-HumanizedMapFix 用的人體模型單檔 (小端):
    ///   "MFMD" | u16 版本 | u32 長度 | gzip(model.json UTF-8)
    /// 內容是 BotPlay 模型的身體部分 (手腕 / 揮刀模板 / 反手扭轉 / 手臂 / 身高);
    /// 個人習慣 (style) 和訓練資料的細節 (meta.training) 一律不存.
    /// </summary>
    static class MfModelFile
    {
        public const string Extension = ".mfmodel";
        static readonly byte[] Magic = { (byte)'M', (byte)'F', (byte)'M', (byte)'D' };
        const ushort Version = 1;

        /// <summary>只留身體的部分 (直接改傳入的模型)</summary>
        public static BotPlayModel Strip(BotPlayModel m)
        {
            m.style = null;
            if (m.meta == null) m.meta = new ModelMeta();
            m.meta.training = null;
            return m;
        }

        public static byte[] Pack(BotPlayModel m)
        {
            string err = m.Validate();
            if (err != null) throw new InvalidDataException(err);
            string json = JsonConvert.SerializeObject(Strip(m), Formatting.None);
            byte[] raw = Encoding.UTF8.GetBytes(json);
            byte[] gz;
            using (var ms = new MemoryStream())
            {
                using (var z = new System.IO.Compression.GZipStream(ms, System.IO.Compression.CompressionLevel.Optimal, true)) z.Write(raw, 0, raw.Length);
                gz = ms.ToArray();
            }
            using (var ms = new MemoryStream())
            using (var w = new BinaryWriter(ms))
            {
                w.Write(Magic);
                w.Write(Version);
                w.Write((uint)gz.Length);
                w.Write(gz);
                w.Flush();
                return ms.ToArray();
            }
        }

        /// <summary>讀出模型 (已經是只有身體的部分)</summary>
        public static BotPlayModel Unpack(byte[] file, out string json)
        {
            using (var ms = new MemoryStream(file))
            using (var r = new BinaryReader(ms))
            {
                byte[] magic = r.ReadBytes(4);
                if (magic.Length != 4 || magic[0] != Magic[0] || magic[1] != Magic[1] || magic[2] != Magic[2] || magic[3] != Magic[3])
                    throw new InvalidDataException("不是 .mfmodel 檔案");
                ushort ver = r.ReadUInt16();
                if (ver > Version) throw new InvalidDataException($".mfmodel 版本 {ver} 比這個插件新, 請更新插件");
                int len = (int)r.ReadUInt32();
                byte[] gz = r.ReadBytes(len);
                if (gz.Length != len) throw new InvalidDataException(".mfmodel 檔案不完整");
                // Unity 的 Mono 解 gzip 不一定可靠, 用 BotPlay 自己的解壓器
                json = Encoding.UTF8.GetString(MiniGzip.Gunzip(gz));
            }
            var m = JsonConvert.DeserializeObject<BotPlayModel>(json);
            string err = m == null ? "模型是空的" : m.Validate();
            if (err != null) throw new InvalidDataException(err);
            return Strip(m);
        }
    }
}
