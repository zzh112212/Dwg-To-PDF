using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;

namespace DwgToPdf.Batch
{
    /// <summary>图框坐标缓存。键=路径+长度+修改时间+版本。
    ///
    /// v4.19：默认位置从「输出文件夹/frame_cache.json」迁到
    /// **%APPDATA%\DwgToPdf\cache\frame_cache.json 单文件**（跨输出目录、跨轮次共享），
    /// 并加 **5000 条 LRU 上限**（命中/新识别时刷新使用时间，超限按最久未用淘汰）。
    /// 迁移动因（实测）：v4.17 起默认在每轮结束时删除 frame_cache.json，同一批图纸
    /// 第二次转换仍 100% 全量重识别，每张白付 ≈1.9s（识别 1.87s，几乎全是 accore 冷启动）。
    /// 全局缓存让「同一图纸换输出目录再转」也能直接命中。
    ///
    /// 兼容：folder 参数为 null/空 = 全局缓存；显式传目录 = 写该目录（自测隔离用）。</summary>
    internal static class FrameCache
    {
        // v4.6.1：1→2。v4.6.0 及更早版本写入的缓存中，legacy（"图层图框"层）结果未经尺寸校验，
        // 可能是 2.5×2.5 / 277×131 这类误识框；若沿用会让修复后的校验要么误拒（极小框）、
        // 要么放过中尺寸坏框（277×131 能通过 100mm 下限）再次产出错误 PDF。
        // 升版本号使全部旧缓存一次性失效，重新识别一次即可。
        // v4.9：2→3。图框识别引入 RECT4（真实矩形图框）与 RECT4_OUT（疑似离群实体）判定，
        // 旧缓存无该结果，沿用会导致新逻辑完全不生效（重测全部缓存命中），故整体失效重建。
        // v4.10：3→4。RECT4 算法升级为多段边线聚类联合覆盖（双线图框外框可识别），
        // 旧缓存的内框结果沿用会继续裁掉外框，故整体失效重建。
        // v4.15：版本 4 → 5（Entry 新增 img=光栅图片实体数；旧缓存缺该字段会被
        // 误判为"无图片"→ 图片图纸拿不到光栅增强。版本不一致时缓存自然失效，
        // 触发一次全量重识别（约 3 分钟），属预期代价）
        // v4.15：版本 5 → 6（Entry 新增 imgr/imgb=真光栅 IMAGE 数 / 外部图缺失数；
        // 旧缓存缺这两个字段会被误判为"无真光栅图"→ 光栅增强完全不生效，故失效重建）
        // v4.16：版本 6 → 7（Entry 新增 g76=Model 布局"着色打印"组码值；旧缓存缺该字段
        // 会默认为 0 → 8 张 g76=4(渲染) 的"打印发浅"图纸拿不到 COM 出图修复，故失效重建）
        // v4.17：版本 7 → 8。v4.17 默认在转换结束后删除 frame_cache.json，缓存不再跨轮复用；
        // 但置 DWGTOPDF_KEEP_CACHE=1 时仍会保留，故仍需递增版本以隔离 v4.17 前的旧缓存
        // （PageSpec 超大图框兜底已由 A4 改为 4A0 → 选纸结果可能变化，旧缓存会带来错误纸型）。
        // v4.19：版本 8 → 9（Entry 新增 lru=最后使用时间 ticks，用于 5000 条上限的 LRU 淘汰；
        // 同时缓存位置改为 %APPDATA%。旧位置的缓存不做迁移——v4.18 每轮都会删它，内容通常为空）
        public const int Version = 9;
        public const string FileName = "frame_cache.json";

        /// <summary>v4.19：全局缓存目录 %APPDATA%\DwgToPdf\cache</summary>
        public static string GlobalDir => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DwgToPdf", "cache");

        /// <summary>v4.19：全局缓存文件 %APPDATA%\DwgToPdf\cache\frame_cache.json</summary>
        public static string GlobalPath => Path.Combine(GlobalDir, FileName);

        /// <summary>v4.19：条目上限（超出按最久未用淘汰）。</summary>
        public const int MaxEntries = 5000;

        [DataContract]
        public sealed class Entry
        {
#pragma warning disable CS0649 // 字段由 DataContractJsonSerializer 反射赋值，编译器静态分析无法识别
            [DataMember(Name = "path")] public string Path;
            [DataMember(Name = "len")] public long Length;
            [DataMember(Name = "mt")] public long MtimeUtc;
            [DataMember(Name = "minx")] public double MinX;
            [DataMember(Name = "miny")] public double MinY;
            [DataMember(Name = "maxx")] public double MaxX;
            [DataMember(Name = "maxy")] public double MaxY;
            [DataMember(Name = "src")] public string Source;
        /// <summary>v4.15：图片/嵌入对象/参考底图实体总数（0=无）。</summary>
        [DataMember(Name = "img")] public int ImageCount;
        /// <summary>v4.15：真光栅 IMAGE 实体数（0=无真光栅图）。</summary>
        [DataMember(Name = "imgr")] public int RasterCount;
        /// <summary>v4.15：真光栅 IMAGE 中"外部图文件缺失"的个数（&gt;0 → 不启用光栅增强）。</summary>
        [DataMember(Name = "imgb")] public int RasterMissingCount;
        /// <summary>v4.16：Model 布局"着色打印"组码 76 值（lsp G76|n；0/1=按显示，4=渲染…）。</summary>
        [DataMember(Name = "g76")] public int G76;
        /// <summary>v4.19：最后使用时间（UTC ticks）。命中或刚识别时刷新；用于 5000 条上限的 LRU 淘汰。</summary>
        [DataMember(Name = "lru")] public long LastUsedUtc;
#pragma warning restore CS0649
        }

        [DataContract]
        private sealed class CacheFile
        {
            [DataMember(Name = "version")] public int Version = FrameCache.Version;
            [DataMember(Name = "entries")] public List<Entry> Entries = new List<Entry>();
        }

        /// <summary>缓存文件路径：folder 为空 → 全局缓存；否则该目录下的 frame_cache.json（自测隔离用）。</summary>
        public static string CachePath(string folder)
        {
            return string.IsNullOrEmpty(folder) ? GlobalPath : Path.Combine(folder, FileName);
        }

        /// <summary>命中返回 true 且 out entry 有效；文件失配/缓存缺失/损坏返回 false（不抛异常）。
        /// 缓存文件定位在 dwg 文件所在目录（保持 v2.3 语义，供既有调用/自测使用）。</summary>
        public static bool TryGet(string dwgPath, out Entry entry)
        {
            entry = null;
            try
            {
                var fi = new FileInfo(dwgPath);
                if (!fi.Exists) return false;
                return TryGet(dwgPath, fi.DirectoryName, out entry);
            }
            catch { return false; }
        }

        /// <summary>按指定缓存目录读取（folder 为空 → 全局缓存 %APPDATA%\DwgToPdf\cache）。</summary>
        public static bool TryGet(string dwgPath, string cacheFolder, out Entry entry)
        {
            entry = null;
            try
            {
                var fi = new FileInfo(dwgPath);
                if (!fi.Exists) return false;
                Load(cacheFolder, out CacheFile cache);
                if (cache == null) return false;
                foreach (var e in cache.Entries)
                {
                    if (string.Equals(e.Path, dwgPath, System.StringComparison.OrdinalIgnoreCase)
                        && e.Length == fi.Length
                        && e.MtimeUtc == fi.LastWriteTimeUtc.Ticks)
                    {
                        entry = e;
                        return true;
                    }
                }
            }
            catch { }
            return false;
        }

        /// <summary>保存（临时文件+原子替换）。folder 为空 → 全局缓存。
        /// v4.19：先与既有缓存**合并**（同路径新值覆盖旧值，本次写入的条目刷新 LRU），
        /// 再按 LRU 淘汰到 MaxEntries 条 —— 全局缓存不能因为跑一批新目录就把别处的记录清空。</summary>
        public static void Save(string folder, List<Entry> entries)
        {
            try
            {
                string path = CachePath(folder);
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                long now = DateTime.UtcNow.Ticks;
                var merged = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
                Load(folder, out CacheFile existing);
                if (existing?.Entries != null)
                {
                    foreach (var e in existing.Entries)
                    {
                        if (e != null && !string.IsNullOrEmpty(e.Path)) merged[e.Path] = e;
                    }
                }
                if (entries != null)
                {
                    foreach (var e in entries)
                    {
                        if (e == null || string.IsNullOrEmpty(e.Path)) continue;
                        e.LastUsedUtc = now;      // 本次参与写入 = 刚被使用过
                        merged[e.Path] = e;
                    }
                }
                var list = new List<Entry>(merged.Values);
                if (list.Count > MaxEntries)
                {
                    list.Sort((a, b) => b.LastUsedUtc.CompareTo(a.LastUsedUtc));
                    list.RemoveRange(MaxEntries, list.Count - MaxEntries);
                }
                var file = new CacheFile { Entries = list };
                var ser = new DataContractJsonSerializer(typeof(CacheFile));
                string tmp = path + ".tmp";
                using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
                    ser.WriteObject(fs, file);
                try { System.IO.File.Copy(tmp, path, true); }
                finally { try { System.IO.File.Delete(tmp); } catch { } }
            }
            catch { }
        }

        /// <summary>读取缓存文件内容（损坏/缺失→空列表）。folder 为空 → 全局缓存。</summary>
        public static List<Entry> LoadEntries(string folder)
        {
            Load(folder, out CacheFile cache);
            return cache?.Entries ?? new List<Entry>();
        }

        /// <summary>v4.4：一次性把缓存加载进内存（键=路径，忽略大小写）。
        /// 单轮转换内对每文件查询 2 次（阶段1 统计 + 阶段3 出图），
        /// 原实现每次 TryGet 都重读磁盘并解析 JSON（40 张 ≈ 80 次读盘），
        /// 快照后整轮只需 1~2 次读盘（v4.0 优化清单第 1 条落地）。
        /// v4.19：folder 为空 → 全局缓存。</summary>
        public static Dictionary<string, Entry> Snapshot(string folder)
        {
            var dict = new Dictionary<string, Entry>(StringComparer.OrdinalIgnoreCase);
            try
            {
                foreach (var e in LoadEntries(folder))
                {
                    if (!string.IsNullOrEmpty(e.Path) && !dict.ContainsKey(e.Path))
                        dict[e.Path] = e;
                }
            }
            catch { }
            return dict;
        }

        /// <summary>v4.4：从内存快照查询，命中语义与 TryGet(dwgPath, cacheFolder) 完全一致
        /// （文件存在 + 长度一致 + 修改时间一致）。快照缺失/失配返回 false，不抛异常。</summary>
        public static bool TryGetFrom(Dictionary<string, Entry> snapshot, string dwgPath, out Entry entry)
        {
            entry = null;
            try
            {
                if (snapshot == null || snapshot.Count == 0) return false;
                var fi = new FileInfo(dwgPath);
                if (!fi.Exists) return false;
                if (snapshot.TryGetValue(dwgPath, out var e)
                    && e != null
                    && e.Length == fi.Length
                    && e.MtimeUtc == fi.LastWriteTimeUtc.Ticks)
                {
                    entry = e;
                    return true;
                }
            }
            catch { }
            return false;
        }

        private static void Load(string folder, out CacheFile cache)
        {
            try
            {
                string path = CachePath(folder);
                if (!System.IO.File.Exists(path)) { cache = null; return; }
                var ser = new DataContractJsonSerializer(typeof(CacheFile));
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read))
                {
                    var f = (CacheFile)ser.ReadObject(fs);
                    cache = (f != null && f.Version == Version) ? f : null;
                }
            }
            catch { cache = null; }
        }
    }
}
