using System;
namespace DwgToPdf.Batch
{
    /// <summary>CPU 自适应并发。
    /// v4.1：并发上限恢复为硬编码默认值（v4.0 实测最优），移除 settings.json 可配置。
    /// v4.0 性能验证：20核/32GB 机器上调高均导致资源竞争反而变慢。
    /// v4.12 修订：并发实测最优值是在"阶段2 走 COM 预处理"的旧架构下测得的；v4.12 起
    /// 出图链路已无 COM，本版新增环境变量钩子便于重新标定（仅测量用，GUI 不受影响）：
    ///   DWGTOPDF_RECOG_WORKERS / DWGTOPDF_PLOT_WORKERS / DWGTOPDF_PREP_WORKERS</summary>
    internal static class SmartConcurrency
    {
        public const int RecognitionMax = 12;
        public const int PrepMax = 4;
        /// <summary>v4.19：出图并发**保持 8 路，不调高**。
        /// 经验库（第 4 章 / 第 10 章 10.3.2）已实测：8 路是最优点，8→12 无差异甚至回退，
        /// 并发过高会卡死、且大图纸（A0/A1 重图）在 12 路下争抢明显反而更慢
        /// （本机全量 171 张实测：12 路 203.0s vs 8 路见 v4.19 报告）。
        /// 仍以 CPU 线程数为上限（Clamp），低核机器不会超配。</summary>
        public const int PlotMax = 8;
        public const int FallbackMax = 4;

        // ---- v4.19 修订版：动态并发（2026-12-05，用户决策）----
        // 用户口径：「小文件尝试大并发，大文件保持目前 8 并发，动态调整并发数」。
        // 实现方式：固定**总槽位**，每张图纸按 DWG 体积申请 1 个或多个槽位。
        //   · 小图纸（< HeavySizeMb）权重 1 → 可占满全部槽位，等于放大并发
        //   · 大图纸（≥ HeavySizeMb）权重 = 总槽位 / 8 → 等效并发恒为 8 路（经验库基线不动）
        // 低核机器上 Clamp 到 CPU 线程数，且 HeavyWeight 会退化为 1（等价旧行为）。
        // 实测依据（全量 171 张，冷缓存）：8 路 84.9s / 12 路 80.2s / 16 路 83.2s；
        // 分层 small 108 张 8→20 路 54.2→50.8s、large 5 张 4 路即饱和 —— 收益 5~8%，
        // 故本机制的默认总槽位取 16（而非 20），把余量留给识别进程与系统。
        /// <summary>总槽位上限（= 小图纸能达到的最大并发）。</summary>
        public const int PlotSlotsMax = 16;
        /// <summary>大图纸的等效并发目标（经验库基线，不调）。</summary>
        public const int HeavyParallel = 8;
        /// <summary>大/小图纸分界（MB）。可用 DWGTOPDF_HEAVY_MB 覆盖。</summary>
        public const double HeavySizeMb = 0.5;

        public static int RecognitionWorkers(int fileCount) => Clamp(fileCount, EnvMax("DWGTOPDF_RECOG_WORKERS", RecognitionMax));
        public static int PrepWorkers(int fileCount) => Clamp(fileCount, EnvMax("DWGTOPDF_PREP_WORKERS", PrepMax));
        public static int PlotWorkers(int fileCount) => Clamp(fileCount, EnvMax("DWGTOPDF_PLOT_WORKERS", PlotMax));

        /// <summary>v4.19 修订版：出图总槽位。DWGTOPDF_PLOT_SLOTS 优先，其次兼容旧的
        /// DWGTOPDF_PLOT_WORKERS（旧钩子当槽位用，便于沿用既有标定脚本）。</summary>
        public static int PlotSlots(int fileCount)
            => Clamp(fileCount, EnvMax("DWGTOPDF_PLOT_SLOTS", EnvMax("DWGTOPDF_PLOT_WORKERS", PlotSlotsMax)));

        /// <summary>大图纸单张占用的槽位数：总槽位 16 → 2（等效 8 路）；总槽位 ≤8 → 1（等价旧行为）。</summary>
        public static int HeavyWeight(int slots)
        {
            if (slots < 1) slots = 1;
            int w = (int)Math.Ceiling(slots / (double)HeavyParallel);
            return w < 1 ? 1 : w;
        }

        /// <summary>按 DWG 体积判定该张占几个槽位。体积读不到时按小图纸处理（不惩罚未知）。</summary>
        public static int SlotWeight(string dwgPath)
            => SlotWeight(dwgPath, HeavyWeight(PlotSlotsMax));

        public static int SlotWeight(string dwgPath, int heavyWeight)
        {
            if (heavyWeight <= 1) return 1;
            try
            {
                if (!string.IsNullOrEmpty(dwgPath) && new System.IO.FileInfo(dwgPath).Length >= HeavyThresholdBytes())
                    return heavyWeight;
            }
            catch { }
            return 1;
        }

        /// <summary>大图纸阈值字节数（DWGTOPDF_HEAVY_MB 可覆盖，便于标定）。</summary>
        public static long HeavyThresholdBytes()
        {
            double mb = HeavySizeMb;
            try
            {
                string s = Environment.GetEnvironmentVariable("DWGTOPDF_HEAVY_MB");
                double v;
                if (!string.IsNullOrWhiteSpace(s) && double.TryParse(s.Trim(), out v) && v > 0) mb = v;
            }
            catch { }
            return (long)(mb * 1048576.0);
        }

        /// <summary>v4.12 修订：并发上限可用环境变量覆盖（用于实测标定；未设置时返回默认值）。</summary>
        private static int EnvMax(string name, int dflt)
        {
            string s = null;
            try { s = Environment.GetEnvironmentVariable(name); } catch { }
            int v;
            if (!string.IsNullOrWhiteSpace(s) && int.TryParse(s.Trim(), out v) && v >= 1 && v <= 64)
                return v;
            return dflt;
        }

        private static int Clamp(int fileCount, int max)
        {
            if (fileCount <= 0) return 1;
            int w = Math.Min(Environment.ProcessorCount, max);
            if (w > fileCount) w = fileCount;
            return Math.Max(w, 1);
        }
    }
}
