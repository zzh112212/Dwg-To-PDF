using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace DwgToPdf.Batch;

/// <summary>首次使用环境自检（v4.17 修订四）：
/// · 先做快速前置检查（accoreconsole / acad.exe / COM 注册 / 必备文件），避免无效等待；
/// · 保留一次真实 COM 启动验证（首次运行或环境指纹变化时执行）；
/// · 仅在 COM 未注册且找到 acad.exe 时尝试 /regserver，避免对已注册环境做无谓修复；
/// · 自检标记带环境指纹，AutoCAD / accoreconsole 或注册状态变化后自动重检。</summary>
internal static class EnvironmentSelfCheck
{
    private static readonly string[] CompanionFiles = { "extframe.lsp", "extframe_company.lsp", "公司图框标准库.json" };

    public static string ReportDir()
    {
        string dir = AppDomain.CurrentDomain.BaseDirectory;
        if (string.IsNullOrEmpty(dir)) dir = Path.GetDirectoryName(Environment.GetCommandLineArgs()[0]);
        string log = Path.Combine(string.IsNullOrEmpty(dir) ? Path.GetTempPath() : dir, "运行日志");
        try { Directory.CreateDirectory(log); } catch { log = Path.GetTempPath(); }
        return log;
    }

    public static string MarkerPath => Path.Combine(ReportDir(), "自检已通过.txt");

    public static string ReportPath => Path.Combine(ReportDir(), "自检失败报告.txt");

    public static string WarningPath => Path.Combine(ReportDir(), "自检警告.txt");

    /// <summary>最近一次自检的详细信息（供 UI/日志展示；Run 结束后有效）。</summary>
    public static string LastDetails { get; private set; } = "";

    public static bool PassedBefore()
    {
        try
        {
            if (Environment.GetEnvironmentVariable("DWGTOPDF_FORCE_SELFCHECK") == "1") return false;
            if (!File.Exists(MarkerPath)) return false;
            string fingerprint = ExtractFingerprint(File.ReadAllText(MarkerPath));
            return !string.IsNullOrEmpty(fingerprint) && fingerprint == CurrentFingerprint();
        }
        catch { return false; }
    }

    public enum Result
    {
        Ok,       // 直接通过
        Repaired, // 定向修复 COM 注册后通过
        Warning,  // 真实 COM 验证通过，但存在可提示项（如缺 accoreconsole/必备文件）
        Failed,   // 无法连接 AutoCAD
    }

    public static Result Run()
    {
        LastDetails = "";
        var sw = Stopwatch.StartNew();
        var sb = new StringBuilder();
        var warnings = new List<string>();

        string accore = SafeFindAccore();
        string acad = SafeLocateAcad();
        string progId = SafeFindProgId();
        bool comRegistered = !string.IsNullOrEmpty(progId);

        sb.AppendLine("检查时间: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
        sb.AppendLine("AutoCAD Core Console: " + (string.IsNullOrEmpty(accore) ? "未找到（批量出图将回退 COM）" : accore));
        sb.AppendLine("acad.exe: " + (string.IsNullOrEmpty(acad) ? "未找到" : acad));
        sb.AppendLine("COM ProgID: " + (comRegistered ? progId : "未注册"));

        List<string> missing = MissingCompanionFiles();
        sb.AppendLine("必备文件: " + (missing.Count == 0 ? "齐全" : "缺少 " + string.Join("、", missing)));
        if (missing.Count > 0)
            warnings.Add("缺少发布文件：" + string.Join("、", missing) + "（请使用完整发布包，勿只复制 exe）");
        if (string.IsNullOrEmpty(accore))
            warnings.Add("未找到 accoreconsole.exe：批量出图将整批回退 COM，速度会明显变慢；建议修复或重装 AutoCAD。");

        // 既没有 COM 注册也没有 acad.exe：直接失败，避免无谓的启动/等待。
        if (!comRegistered && string.IsNullOrEmpty(acad))
        {
            warnings.Add("未检测到可用的 AutoCAD（COM 未注册且找不到 acad.exe）。");
            return Fail(sb, warnings, acad, false, sw);
        }

        // 已知限制（GEN-WIN-021）：宿主 exe 路径含中文时，交互式 AutoCAD 无法初始化临时目录，
        // 会弹"临时文件目录不存在/只读"并白等几十秒。此场景不启动 AutoCAD / 不跑 /regserver，
        // 只要 accoreconsole 主通道可用就降级为警告；移到纯英文路径后可完整验证 COM。
        if (HasNonAsciiPath())
        {
            if (!string.IsNullOrEmpty(accore))
            {
                warnings.Add("当前程序路径含中文，已跳过真实 COM 启动验证"
                    + "（AutoCAD 会报临时文件目录不可用，见 GEN-WIN-021）。");
                warnings.Add("accoreconsole 主通道可用，批量出图仍可继续；"
                    + "COM 兜底及依赖 COM 的着色打印(g76≥3)/含图片高清出图可能失败。"
                    + "如需完整 COM 兜底，请将工具移到纯英文路径。");
                sb.AppendLine("真实 COM 验证: 已跳过（程序路径含中文，GEN-WIN-021）");
                sb.AppendLine("总耗时: " + sw.Elapsed.TotalSeconds.ToString("0.0") + " 秒");
                foreach (var w in warnings) sb.AppendLine("警告: " + w);
                LastDetails = sb.ToString().TrimEnd();
                WriteWarning(LastDetails);
                WriteMarker(CurrentFingerprint(accore, acad, progId));
                return Result.Warning;
            }
            warnings.Add("当前程序路径含中文，AutoCAD COM 无法可靠启动（GEN-WIN-021），"
                + "且未找到 accoreconsole.exe；请将工具移到纯英文路径并修复 AutoCAD。");
            return Fail(sb, warnings, acad, false, sw);
        }

        // 仅在 COM 未注册且找到 acad.exe 时做定向修复，避免"已注册但许可证/忙"场景白等 30 秒。
        bool repairAttempted = false;
        if (!comRegistered && !string.IsNullOrEmpty(acad))
        {
            repairAttempted = true;
            sb.AppendLine("COM 未注册，尝试: \"" + acad + "\" /regserver");
            bool repairOk = TryRunRegserver(acad, sb);
            progId = SafeFindProgId();
            comRegistered = !string.IsNullOrEmpty(progId);
            sb.AppendLine("修复后 COM ProgID: " + (comRegistered ? progId : "仍未注册"));
            if (!repairOk || !comRegistered)
                warnings.Add("COM 注册修复未成功（可尝试以管理员身份运行 acad.exe /regserver）。");
        }

        // 保留真实 COM 启动验证：这是首次检查的核心，无法用注册表检查替代。
        // 但 COM 调用可能因 AutoCAD 忙/许可证/中文路径而长时间阻塞，必须加硬超时，
        // 否则首次启动会一直卡在自检对话框。
        bool liveOk = false;
        string comWhy = "";
        var liveSw = Stopwatch.StartNew();
        var acadBefore = ComStarter.AcadProcessIds();
        var comTask = System.Threading.Tasks.Task.Run(delegate
        {
            string why;
            bool ok = ComStarter.TryConnectAndQuit(out why);
            comWhy = why;
            return ok;
        });
        try
        {
            if (!comTask.Wait(TimeSpan.FromSeconds(60)))
            {
                comWhy = "COM 验证超时（60 秒），已终止本次检查启动的 AutoCAD 进程";
                KillNewAcadProcesses(acadBefore);
                liveOk = false;
            }
            else
            {
                liveOk = comTask.Result;
            }
        }
        catch (Exception ex)
        {
            comWhy = (ex.InnerException != null ? ex.InnerException.Message : ex.Message);
            liveOk = false;
        }
        liveSw.Stop();
        sb.AppendLine("真实 COM 验证: " + (liveOk ? "通过" : "失败")
            + "（" + liveSw.Elapsed.TotalSeconds.ToString("0.0") + " 秒）");
        if (!liveOk && !string.IsNullOrEmpty(comWhy))
            sb.AppendLine("COM 失败详情: " + comWhy);

        if (!liveOk)
        {
            // accoreconsole 是主通道；COM 只是兜底/特殊图纸通道。
            // COM 失败但 accore 可用时降级为警告，避免首次使用被完全阻断。
            if (!string.IsNullOrEmpty(accore))
            {
                warnings.Add("accoreconsole 主通道可用，但 AutoCAD COM 验证失败：批量出图仍可继续；"
                    + "COM 兜底及依赖 COM 的着色打印(g76≥3)/含图片高清出图可能失败。");
                warnings.Add("请先手动打开一次 AutoCAD 完成许可证确认，并检查 COM 注册/权限。");

                sb.AppendLine("总耗时: " + sw.Elapsed.TotalSeconds.ToString("0.0") + " 秒");
                foreach (var w in warnings) sb.AppendLine("警告: " + w);
                LastDetails = sb.ToString().TrimEnd();
                WriteWarning(LastDetails);
                WriteMarker(CurrentFingerprint(accore, acad, progId));
                return Result.Warning;
            }

            warnings.Add("无法连接本地 AutoCAD，且未找到 accoreconsole.exe；工具无法出图。");
            return Fail(sb, warnings, acad, repairAttempted, sw);
        }

        sb.AppendLine("总耗时: " + sw.Elapsed.TotalSeconds.ToString("0.0") + " 秒");
        if (warnings.Count > 0)
        {
            foreach (var w in warnings) sb.AppendLine("警告: " + w);
            LastDetails = sb.ToString().TrimEnd();
            WriteWarning(LastDetails);
            WriteMarker(CurrentFingerprint(accore, acad, progId));
            return Result.Warning;
        }

        LastDetails = sb.ToString().TrimEnd();
        WriteMarker(CurrentFingerprint(accore, acad, progId));
        return repairAttempted ? Result.Repaired : Result.Ok;
    }

    private static Result Fail(StringBuilder sb, List<string> warnings, string acad, bool repairAttempted, Stopwatch sw)
    {
        foreach (var w in warnings) sb.AppendLine("失败/警告: " + w);
        sb.AppendLine("总耗时: " + sw.Elapsed.TotalSeconds.ToString("0.0") + " 秒");
        LastDetails = sb.ToString().TrimEnd();
        WriteReport(LastDetails, acad, repairAttempted);
        return Result.Failed;
    }

    private static string SafeFindAccore()
    {
        try { return CoreConsoleLocator.FindAccoreConsole(); } catch { return null; }
    }

    private static string SafeLocateAcad()
    {
        try { return ComStarter.LocateAcadExe(); } catch { return null; }
    }

    private static string SafeFindProgId()
    {
        try { return ComStarter.FindRegisteredProgId(); } catch { return null; }
    }

    private static List<string> MissingCompanionFiles()
    {
        var missing = new List<string>();
        try
        {
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            foreach (var name in CompanionFiles)
                if (!File.Exists(Path.Combine(dir, name))) missing.Add(name);
        }
        catch { }
        return missing;
    }

    /// <summary>宿主 exe 路径含非 ASCII 时，交互式 AutoCAD COM 可能拒绝初始化（GEN-WIN-021）。</summary>
    private static bool HasNonAsciiPath()
    {
        try
        {
            foreach (char c in AppDomain.CurrentDomain.BaseDirectory)
                if (c > 127) return true;
        }
        catch { }
        return false;
    }

    /// <summary>只结束本次自检新起的 acad 进程；自检前已存在的用户实例绝不动。</summary>
    private static void KillNewAcadProcesses(HashSet<int> before)
    {
        try
        {
            foreach (var p in Process.GetProcessesByName("acad"))
            {
                try
                {
                    if (before != null && before.Contains(p.Id)) continue;
                    p.Kill();
                }
                catch { }
            }
        }
        catch { }
    }

    private static bool TryRunRegserver(string acad, StringBuilder log)
    {
        try
        {
            var psi = new ProcessStartInfo(acad, "/regserver")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            using (var p = Process.Start(psi))
            {
                if (!p.WaitForExit(30000))
                {
                    try { p.Kill(); } catch { }
                    log.AppendLine("acad /regserver 超时（30 秒），已终止进程");
                    return false;
                }
                log.AppendLine("acad /regserver 退出码: " + p.ExitCode);
                return p.ExitCode == 0;
            }
        }
        catch (Exception ex)
        {
            log.AppendLine("acad /regserver 失败: " + ex.Message);
            return false;
        }
    }

    private static void WriteMarker(string fingerprint)
    {
        if (Environment.GetEnvironmentVariable("DWGTOPDF_SELFCHECK_NO_MARKER") == "1") return;
        try
        {
            string text = "time=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\r\n"
                + "fingerprint=" + fingerprint + "\r\n";
            File.WriteAllText(MarkerPath, text, new UTF8Encoding(false));
        }
        catch { }
    }

    private static void WriteWarning(string details)
    {
        try
        {
            var sb = new StringBuilder();
            sb.AppendLine("========== DwgToPdf 环境自检警告 ==========");
            sb.AppendLine(details);
            sb.AppendLine();
            sb.AppendLine("自检已通过（有警告）。按提示处理后，可删除 自检已通过.txt "
                + "或设置 DWGTOPDF_FORCE_SELFCHECK=1 重新检测。");
            File.WriteAllText(WarningPath, sb.ToString(), new UTF8Encoding(false));
        }
        catch { }
    }

    private static void WriteReport(string details, string acadPath, bool repairAttempted)
    {
        var sb = new StringBuilder();
        sb.AppendLine("========== DwgToPdf 环境自检失败报告 ==========");
        sb.AppendLine(details);
        sb.AppendLine();
        sb.AppendLine("【人工修复方法】");
        sb.AppendLine(" 1) 先手动正常打开一次 AutoCAD，完成许可证确认后再关闭；");
        sb.AppendLine(" 2) 若仍失败，请以管理员身份运行：");
        sb.AppendLine("        " + (string.IsNullOrEmpty(acadPath) ? "\"C:\\Program Files\\Autodesk\\AutoCAD 20XX\\acad.exe\"" : "\"" + acadPath + "\"") + " /regserver");
        sb.AppendLine(" 3) 确认 accoreconsole.exe 存在（与 acad.exe 同目录），否则批量出图会回退 COM；");
        sb.AppendLine(" 4) 重新打开本工具即可自动再次自检；");
        sb.AppendLine(" 5) 若需强制重检，删除本目录的 自检已通过.txt 或设置 DWGTOPDF_FORCE_SELFCHECK=1。");
        if (repairAttempted) sb.AppendLine();
        if (repairAttempted) sb.AppendLine("（本次已自动尝试过 /regserver，仍未恢复连接。）");
        try { File.WriteAllText(ReportPath, sb.ToString(), new UTF8Encoding(false)); } catch { }
    }

    private static string CurrentFingerprint()
    {
        return CurrentFingerprint(SafeFindAccore(), SafeLocateAcad(), SafeFindProgId());
    }

    private static string CurrentFingerprint(string accore, string acad, string progId)
    {
        var sb = new StringBuilder();
        sb.Append(Environment.OSVersion.VersionString).Append('|').Append(Environment.Is64BitOperatingSystem);
        AppendFileIdentity(sb, accore);
        AppendFileIdentity(sb, acad);
        sb.Append('|').Append(progId ?? "none");
        return Sha1Hex(sb.ToString());
    }

    private static void AppendFileIdentity(StringBuilder sb, string path)
    {
        sb.Append('|').Append(path ?? "none");
        try
        {
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
            {
                var fi = new FileInfo(path);
                sb.Append('|').Append(fi.Length).Append('|').Append(fi.LastWriteTimeUtc.Ticks);
            }
        }
        catch { }
    }

    /// <summary>纯函数：用于自测验证指纹稳定/变化。环境指纹实际还会混入文件大小与时间。</summary>
    internal static string FingerprintFromParts(string osKey, string accore, string acad, string progId)
    {
        var sb = new StringBuilder();
        sb.Append(osKey ?? "").Append('|').Append(accore ?? "none").Append('|')
            .Append(acad ?? "none").Append('|').Append(progId ?? "none");
        return Sha1Hex(sb.ToString());
    }

    /// <summary>纯函数：从标记文件中提取 fingerprint；旧格式/损坏返回 null（触发重检）。</summary>
    internal static string ExtractFingerprint(string markerText)
    {
        if (string.IsNullOrEmpty(markerText)) return null;
        foreach (var line in markerText.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.StartsWith("fingerprint=", StringComparison.OrdinalIgnoreCase))
                return line.Substring("fingerprint=".Length).Trim();
        }
        return null;
    }

    private static string Sha1Hex(string text)
    {
        using (var sha = SHA1.Create())
        {
            byte[] hash = sha.ComputeHash(Encoding.UTF8.GetBytes(text ?? ""));
            var sb = new StringBuilder(hash.Length * 2);
            foreach (byte b in hash) sb.Append(b.ToString("x2"));
            return sb.ToString();
        }
    }
}
