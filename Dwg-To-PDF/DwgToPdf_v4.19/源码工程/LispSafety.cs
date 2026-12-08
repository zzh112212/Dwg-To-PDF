using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Win32;

namespace DwgToPdf.Batch
{
    /// <summary>v4.19 修订十一（2026-12-07，用户现场：「LISP 被复制到 C:\Temp\dwgtopdf_com 再加载，
    /// 该目录不在受信任列表 → 每次弹窗挡住；只有把 SECURELOAD 设 0 才正常」）：
    /// AutoCAD「安全加载」策略的**只读**探测。
    ///
    /// 为什么需要它：
    ///   SECURELOAD=1（AutoCAD 出厂默认）下，从不受信任目录 (load) *.lsp 会弹「安全加载」对话框。
    ///   批量无人值守时该对话框停在 acad 主线程上 → 后续命令与 PlotToFile 排队等它 →
    ///   单张白等超时 → 超时被杀 → 连接变 0x800706BA「RPC 服务器不可用」→ 整批时间异常。
    ///   所以必须在**加载之前**就知道"这个目录能不能 load"，不能靠"弹了再说"。
    ///
    /// 判定口径（宁可内联，不可弹窗）：
    ///   · 目录含非 ASCII → 一律内联（accoreconsole 对非 ASCII 路径不稳，与 SECURELOAD 无关）
    ///   · 读不到任何 profile 策略（首次运行/权限受限）→ 视为 SECURELOAD=1 且无信任路径 → 内联
    ///   · 所有已注册 profile 都满足「SECURELOAD=0 或目录在 TRUSTEDPATHS 内（含子目录）」→ 才允许 load
    ///   · 任一 profile 不满足 → 内联（多付 ~0.4 秒/张，换零弹窗）
    ///
    /// **本模块只读注册表，绝不写**：不改用户的 SECURELOAD、不改 TRUSTEDPATHS。
    ///
    /// v4.19 修订十二（用户要求）：加载方式从"只能自动判断"改为**设置项三档**
    /// （0=自动 / 1=加载文件 / 2=内联执行，见 AppSettings.LispLoadMode）。
    ///   · 自动：下面这套判定逻辑，最稳，默认值；
    ///   · 加载文件：用户明确要求走 (load)；但目录含非 ASCII 时仍强制内联——(load) 在中文路径
    ///     本就不稳，硬走只会失败，属于物理约束而非策略选择；
    ///   · 内联执行：一律不加载外部文件（SECURELOAD=1 环境下的首选）。
    /// 环境变量钩子优先级最高（排障覆盖设置）：DWGTOPDF_LISP_INLINE=1 / DWGTOPDF_LISP_LOAD=1。
    /// </summary>
    internal static class LispSafety
    {
        /// <summary>加载方式（对应 AppSettings.LispLoadMode）：0=自动 1=加载文件 2=内联执行。</summary>
        internal const int ModeAuto = 0;
        internal const int ModeFile = 1;
        internal const int ModeInline = 2;
        /// <summary>一个 AutoCAD 配置（profile）的安全加载策略。SecureLoad 缺失按 1 处理（AutoCAD 默认）。</summary>
        internal sealed class ProfilePolicy
        {
            public string Name = "";
            public int SecureLoad = 1;
            public bool SecureLoadPresent;
            public List<string> TrustedPaths = new List<string>();
        }

        private static readonly object _lock = new object();
        private static List<ProfilePolicy> _profiles;
        private static string _detail = "";
        private static int _mode = ModeAuto;

        // ---------- 对外 ----------

        /// <summary>设置本轮的加载方式（每轮开始时由 ConverterEngine 从设置注入；越界按"自动"处理）。</summary>
        internal static void SetMode(int mode)
        {
            lock (_lock) _mode = (mode >= ModeAuto && mode <= ModeInline) ? mode : ModeAuto;
        }

        /// <summary>当前加载方式（0=自动 1=加载文件 2=内联执行）。</summary>
        internal static int Mode { get { lock (_lock) return _mode; } }

        /// <summary>该目录能否安全地 (load) 外部 LISP（不会触发「安全加载」对话框）。</summary>
        internal static bool CanLoadFrom(string dir)
        {
            if (string.IsNullOrWhiteSpace(dir)) { SetDetail("目录为空 → 内联"); return false; }

            // 排障钩子优先级最高（覆盖设置，见类注释）
            string forced = Env("DWGTOPDF_LISP_INLINE");
            if (forced == "1") { SetDetail("诊断钩子 DWGTOPDF_LISP_INLINE=1 → 内联"); return false; }
            if (Env("DWGTOPDF_LISP_LOAD") == "1") { SetDetail("诊断钩子 DWGTOPDF_LISP_LOAD=1 → 强制 load"); return true; }

            // 设置项：内联执行 / 加载文件
            int mode = Mode;
            if (mode == ModeInline)
            {
                SetDetail("设置项「加载方式=内联执行」→ 内联：" + dir);
                return false;
            }
            if (mode == ModeFile)
            {
                if (!IsAsciiPath(dir))
                {
                    // 中文路径下 (load) 本就不稳（属物理约束，不是策略）→ 仍内联，避免硬走必然失败
                    SetDetail("设置项「加载方式=加载文件」，但目录含非 ASCII（(load) 不稳）→ 内联：" + dir);
                    return false;
                }
                SetDetail("设置项「加载方式=加载文件」→ 强制 load：" + dir);
                return true;
            }

            if (!IsAsciiPath(dir))
            {
                SetDetail("目录含中文等非 ASCII 字符（accoreconsole/(load) 不稳）→ 内联：" + dir);
                return false;
            }

            var profiles = Profiles();
            if (profiles.Count == 0)
            {
                SetDetail("未读到任何 AutoCAD 配置的安全加载策略（按出厂默认 SECURELOAD=1 处理）→ 内联");
                return false;
            }

            foreach (var p in profiles)
            {
                if (!AllowedFor(p.SecureLoad, p.TrustedPaths, dir))
                {
                    SetDetail("SECURELOAD=" + p.SecureLoad + "（" + p.Name + "）且目录不在 TRUSTEDPATHS → 内联：" + dir);
                    return false;
                }
            }

            int zero = 0;
            foreach (var p in profiles) if (p.SecureLoad == 0) zero++;
            SetDetail(zero > 0
                ? "SECURELOAD=0 → 允许 load：" + dir
                : "目录在 TRUSTEDPATHS 内 → 允许 load：" + dir);
            return true;
        }

        /// <summary>最近一次判定的一行说明（写日志/自检报告用）。</summary>
        internal static string Detail { get { lock (_lock) return _detail; } }

        /// <summary>当前加载方式的中性说明（自检报告/用户日志用：不出现 SECURELOAD 等术语）。
        /// 判定细节见 DescribeDetail()，只写诊断日志。</summary>
        internal static string Describe()
        {
            int mode = Mode;
            if (mode == ModeInline) return "内联执行（不加载外部脚本文件）";
            if (mode == ModeFile) return "加载文件（非受信任目录可能提示安全加载）";
            return "自动（按 AutoCAD 安全设置判断）";
        }

        /// <summary>判定细节（写诊断日志用：包含各 profile 的 SECURELOAD/信任路径）。
        /// v4.19 修订十二：用户可见日志不再出现这些术语，故与 Describe() 拆开。</summary>
        internal static string DescribeDetail()
        {
            var profiles = Profiles();
            if (profiles.Count == 0)
                return "未读到 AutoCAD 配置（按出厂默认 SECURELOAD=1）→ 非受信任目录的脚本一律内联";
            var parts = new List<string>();
            int inlineOnly = 0;
            foreach (var p in profiles)
            {
                if (p.SecureLoad == 0) parts.Add(p.Name + "=0");
                else { parts.Add(p.Name + "=" + p.SecureLoad + "/信任 " + p.TrustedPaths.Count + " 项"); inlineOnly++; }
            }
            string joined = string.Join("；", parts.ToArray());
            if (joined.Length > 300) joined = joined.Substring(0, 300) + "…";
            return "SECURELOAD: " + joined
                + (inlineOnly > 0 ? " → 非受信任目录的脚本内联" : " → 可按受信任路径加载文件");
        }

        /// <summary>供自测重置缓存（连同加载方式一起归零，避免上一条用例的强制模式串到下一条）。</summary>
        internal static void ResetCache()
        {
            lock (_lock) { _profiles = null; _detail = ""; _mode = ModeAuto; }
        }

        // ---------- 纯函数（可单测） ----------

        /// <summary>单条策略是否允许从 dir 加载：SECURELOAD=0 直接允许；1/2 需命中 TRUSTEDPATHS。</summary>
        internal static bool AllowedFor(int secureLoad, IList<string> trustedPaths, string dir)
        {
            if (secureLoad == 0) return true;
            if (trustedPaths == null || trustedPaths.Count == 0 || string.IsNullOrWhiteSpace(dir)) return false;
            foreach (var t in trustedPaths)
                if (PathMatches(dir, t)) return true;
            return false;
        }

        /// <summary>dir 是否等于/位于受信任项之下（大小写不敏感，忽略末尾斜杠，展开环境变量）。</summary>
        internal static bool PathMatches(string dir, string trusted)
        {
            if (string.IsNullOrWhiteSpace(dir) || string.IsNullOrWhiteSpace(trusted)) return false;
            string t = Expand(trusted);
            if (t.Length == 0) return false;
            // 相对路径（含 ".\"、"./"、"..\"）是相对"当前图形目录"，本地无法预判 → 保守不匹配
            if (!Path.IsPathRooted(t)) return false;
            string d = Norm(dir), tn = Norm(t);
            if (d.Length == 0 || tn.Length == 0) return false;
            if (string.Equals(d, tn, StringComparison.OrdinalIgnoreCase)) return true;
            return d.StartsWith(tn + "\\", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>解析 TRUSTEDPATHS 原始串（分号分隔，去空白与成对引号）。</summary>
        internal static List<string> SplitPaths(string raw)
        {
            var list = new List<string>();
            if (string.IsNullOrWhiteSpace(raw)) return list;
            foreach (var piece in raw.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string s = piece.Trim();
                if (s.Length >= 2 && s[0] == '"' && s[s.Length - 1] == '"') s = s.Substring(1, s.Length - 2).Trim();
                if (s.Length > 0) list.Add(s);
            }
            return list;
        }

        /// <summary>路径是否全 ASCII（accoreconsole /s 与 AutoLISP (load)/(open) 的硬约束）。</summary>
        internal static bool IsAsciiPath(string s)
        {
            if (s == null) return false;
            foreach (char c in s) if (c > 127) return false;
            return true;
        }

        // ---------- 内部 ----------

        private static string Expand(string p)
        {
            try { return Environment.ExpandEnvironmentVariables(p).Trim().Trim('"'); }
            catch { return p; }
        }

        private static string Norm(string p)
        {
            string s = p.Trim().Trim('"').Replace('/', '\\');
            while (s.Length > 3 && (s.EndsWith("\\", StringComparison.Ordinal))) s = s.Substring(0, s.Length - 1);
            if (s.Length == 2 && s[1] == ':') s += "\\";
            try { s = Path.GetFullPath(s); } catch { }
            while (s.Length > 3 && s.EndsWith("\\", StringComparison.Ordinal)) s = s.Substring(0, s.Length - 1);
            return s;
        }

        private static void SetDetail(string d) { lock (_lock) _detail = d; }

        private static string Env(string name)
        {
            try { return Environment.GetEnvironmentVariable(name) ?? ""; } catch { return ""; }
        }

        private static List<ProfilePolicy> Profiles()
        {
            lock (_lock)
            {
                if (_profiles != null) return _profiles;
                var list = new List<ProfilePolicy>();
                ReadInto(list, RegistryView.Registry64);
                ReadInto(list, RegistryView.Registry32);
                // 同 profile 在 32/64 两个视图各读到一份时，取更严格的一份（防"看起来能 load"误判）
                var merged = new List<ProfilePolicy>();
                var seen = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                foreach (var p in list)
                {
                    int at;
                    if (seen.TryGetValue(p.Name, out at))
                    {
                        if (p.SecureLoad != 0 && merged[at].SecureLoad == 0) merged[at] = p;
                    }
                    else { seen[p.Name] = merged.Count; merged.Add(p); }
                }
                _profiles = merged;
                return _profiles;
            }
        }

        private static void ReadInto(List<ProfilePolicy> list, RegistryView view)
        {
            try
            {
                using (var baseKey = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, view))
                using (var root = baseKey.OpenSubKey(@"Software\Autodesk\AutoCAD"))
                {
                    if (root == null) return;
                    foreach (var ver in root.GetSubKeyNames())
                    {
                        if (ver.Length == 0 || (ver[0] != 'R' && ver[0] != 'r')) continue;
                        using (var vk = root.OpenSubKey(ver))
                        {
                            if (vk == null) continue;
                            foreach (var prod in vk.GetSubKeyNames())
                            {
                                if (prod.IndexOf("ACAD-", StringComparison.OrdinalIgnoreCase) != 0) continue;
                                using (var pk = vk.OpenSubKey(prod + @"\Profiles"))
                                {
                                    if (pk == null) continue;
                                    foreach (var prof in pk.GetSubKeyNames())
                                    {
                                        using (var vars = pk.OpenSubKey(prof + @"\Variables"))
                                        {
                                            if (vars == null) continue;
                                            var pol = new ProfilePolicy { Name = ver + "/" + prod + "/" + prof };
                                            object sl = null;
                                            try { sl = vars.GetValue("SECURELOAD"); } catch { }
                                            if (sl != null)
                                            {
                                                pol.SecureLoadPresent = true;
                                                try { pol.SecureLoad = Convert.ToInt32(sl); }
                                                catch { pol.SecureLoad = 1; }
                                            }
                                            string tp = null;
                                            try { tp = vars.GetValue("TRUSTEDPATHS") as string; } catch { }
                                            pol.TrustedPaths = SplitPaths(tp);
                                            list.Add(pol);
                                        }
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch { }
        }
    }
}
