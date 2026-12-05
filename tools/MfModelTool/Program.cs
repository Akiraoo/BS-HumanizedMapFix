using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using BotPlay.Core;
using Newtonsoft.Json;

namespace MapFix
{
    /// <summary>
    /// 精簡版訓練工具: 選 Beat Saber 資料夾 -> 讀 BeatLeader 回放 -> 用 BotPlay 的訓練器訓練 -> 只留身體的部分 -> 匯出 .mfmodel
    ///   MfModelTool                                    互動模式 (自動找遊戲資料夾, 直接按兩下也能用)
    ///   MfModelTool train [遊戲資料夾] [-o 輸出.mfmodel] [--max 300] [--per-map 3] [--days N]
    ///   MfModelTool pack &lt;model.json / .apmodel / 模型資料夾&gt; &lt;輸出.mfmodel&gt;   把現有的 BotPlay 模型轉成 .mfmodel
    ///   MfModelTool inspect &lt;檔案.mfmodel&gt;
    /// </summary>
    static class Program
    {
        static int Main(string[] args)
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
            bool interactive = args.Length == 0;
            try
            {
                if (interactive) return Train(new[] { "train" }, true);
                switch (args[0])
                {
                    case "train": return Train(args, false);
                    case "pack": return Pack(args);
                    case "inspect": return Inspect(args);
                    default: Usage(); return 1;
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine("錯誤: " + ex.Message);
                return 2;
            }
            finally
            {
                if (interactive) { Console.WriteLine("\n按 Enter 結束"); Console.ReadLine(); }
            }
        }

        static void Usage()
        {
            Console.WriteLine("MfModelTool                                   互動模式");
            Console.WriteLine("MfModelTool train [遊戲資料夾] [-o 輸出.mfmodel] [--max 300] [--per-map 3] [--days N]");
            Console.WriteLine("MfModelTool pack <model.json / .apmodel / 模型資料夾> <輸出.mfmodel>");
            Console.WriteLine("MfModelTool inspect <檔案.mfmodel>");
        }

        static string Opt(string[] a, string name, string def = null)
        {
            int i = Array.IndexOf(a, name);
            return i >= 0 && i + 1 < a.Length ? a[i + 1] : def;
        }

        static int Train(string[] a, bool interactive)
        {
            string game = a.Length > 1 && !a[1].StartsWith("-") ? a[1] : null;
            if (game == null)
            {
                game = FindGame();
                if (interactive)
                {
                    Console.WriteLine(game != null ? $"找到 Beat Saber: {game}\n直接按 Enter 使用, 或輸入別的資料夾:" : "找不到 Beat Saber, 請輸入遊戲資料夾 (有 Beat Saber.exe 的那個):");
                    string s = Console.ReadLine()?.Trim().Trim('"');
                    if (!string.IsNullOrEmpty(s)) game = s;
                }
                if (game == null) throw new ArgumentException("找不到 Beat Saber, 請指定遊戲資料夾");
            }
            string replays = Path.Combine(game, "UserData", "BeatLeader", "Replays");
            if (!Directory.Exists(replays)) throw new DirectoryNotFoundException("找不到 BeatLeader 回放資料夾: " + replays + " (需要安裝 BeatLeader 模組並打過幾首歌)");

            string output = Opt(a, "-o") ?? Path.Combine(AppContext.BaseDirectory, $"humanized-{DateTime.Now:yyyyMMdd}{MfModelFile.Extension}");
            var sel = new SelectionOptions
            {
                replaysDir = replays,
                perMapCap = int.Parse(Opt(a, "--per-map", "3")),
                maxReplays = int.Parse(Opt(a, "--max", "300")),
            };
            string days = Opt(a, "--days");
            if (days != null) sel.fromUtc = DateTime.UtcNow.Date.AddDays(-int.Parse(days));

            var o = new TrainOptions
            {
                selection = sel,
                gameDir = game,
                modelName = "humanized-" + DateTime.Now.ToString("yyyyMMdd"),
                modVersion = "MfModelTool",
                stars = null,
                network = false,
                progress = s =>
                {
                    if (s.StartsWith("   ")) return;
                    if (s.StartsWith("[")) { Console.Write("\r" + s.PadRight(60)); return; }
                    Console.WriteLine("\r" + s.PadRight(60));
                },
            };
            Console.WriteLine($"讀取回放: {replays}");
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var model = ModelTrainer.Train(o, out _);
            Console.WriteLine();
            byte[] bytes = MfModelFile.Pack(model);
            File.WriteAllBytes(output, bytes);
            Console.WriteLine($"\n已匯出 {output} ({bytes.Length / 1024} KB, {sw.Elapsed.TotalSeconds:F0} 秒)");
            Console.WriteLine($"回放 {model.meta.replayCount} 份, 揮刀 {model.meta.swingCount} 次 (個人習慣已移除, 只留身體的部分)");
            Console.WriteLine(@"放進 ChroMapper\Plugins\HumanizedMapFix\ 資料夾, 在插件的「設定」裡選它");
            return 0;
        }

        static int Pack(string[] a)
        {
            string path = a[1];
            if (Directory.Exists(path)) path = Path.Combine(path, "model.json");
            string json = path.EndsWith(ApModelFile.Extension, StringComparison.OrdinalIgnoreCase)
                ? ApModelFile.Unpack(File.ReadAllBytes(path), out _) : File.ReadAllText(path);
            var m = JsonConvert.DeserializeObject<BotPlayModel>(json);
            if (a.Length > 3 && a[3] == "--name") m.meta.name = a[4];
            byte[] bytes = MfModelFile.Pack(m);
            File.WriteAllBytes(a[2], bytes);
            Console.WriteLine($"已匯出 {a[2]} ({bytes.Length / 1024} KB, 個人習慣已移除)");
            return 0;
        }

        static int Inspect(string[] a)
        {
            var m = MfModelFile.Unpack(File.ReadAllBytes(a[1]), out string json);
            Console.WriteLine($"名稱 {m.meta?.name}  建立 {m.meta?.createdUtc}  訓練器 {m.meta?.trainer}");
            Console.WriteLine($"回放 {m.meta?.replayCount} 份  揮刀 {m.meta?.swingCount} 次  模板 {m.templates.groups.Count} 組  手臂 {m.arm?.groups.Count ?? 0} 組");
            if (m.body != null) Console.WriteLine($"身高設定 {m.body.height:F2} m  頭高 {m.body.headHeight:F2} m");
            Console.WriteLine($"JSON {json.Length / 1024} KB  檢查: {m.Validate() ?? "OK"}");
            return 0;
        }

        /// <summary>Steam 的遊戲庫裡找 Beat Saber</summary>
        static string FindGame()
        {
            var libs = new List<string>();
            try
            {
                if (OperatingSystem.IsWindows())
                {
                    string steam = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
                    if (steam != null)
                    {
                        libs.Add(steam);
                        string vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
                        if (File.Exists(vdf))
                            foreach (Match mt in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                                libs.Add(mt.Groups[1].Value.Replace(@"\\", @"\"));
                    }
                }
            }
            catch { }
            foreach (var d in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed))
            {
                libs.Add(Path.Combine(d.Name, "Steam"));
                libs.Add(Path.Combine(d.Name, "SteamLibrary"));
                libs.Add(Path.Combine(d.Name, "Program Files (x86)", "Steam"));
            }
            foreach (var lib in libs.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                string g = Path.Combine(lib, "steamapps", "common", "Beat Saber");
                if (File.Exists(Path.Combine(g, "Beat Saber.exe"))) return g;
            }
            return null;
        }
    }
}
