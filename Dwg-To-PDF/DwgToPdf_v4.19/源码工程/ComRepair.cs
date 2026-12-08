using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace DwgToPdf.Batch;

/// <summary>COM 故障分类（由 HRESULT / 异常文案判定，纯函数，供自测断言）。</summary>
internal enum ComFault
{
    None = 0,
    /// <summary>80040154 REGDB_E_CLASSNOTREG：ProgID 在、CLSID 类未注册（注册残缺）。</summary>
    ClassNotRegistered,
    /// <summary>80080005 CO_E_SERVER_EXEC_FAILURE：类注册在，但 acad.exe 起不来（许可/首次启动/中文路径）。</summary>
    ServerExecFailure,
    /// <summary>800706BA / 800706BE / 80010105 / 80010108 / 80010007：实例已死或失去连接（RPC 服务器不可用）。</summary>
    RpcUnavailable,
    Other,
}

/// <summary>一次自愈尝试的结果。</summary>
internal sealed class RepairOutcome
{
    /// <summary>是否已恢复可用通道（true 时调用方应重试一次）。</summary>
    public bool Repaired;
    /// <summary>非空表示已拿到一个可用的 AutoCAD 实例（ROT 附加），调用方直接 Attach，别再 StartNewInstance。</summary>
    public object AttachedApp;
    /// <summary>自愈过程中由本工具新起并登记的 acad 进程（用于可杀/收尾关闭）；null 表示非工具自启。</summary>
    public HashSet<int> OwnedPids;
    /// <summary>逐步骤记录（写后台日志 / 失败原因，便于同事远端排查）。</summary>
    public string Detail = "";
    /// <summary>一行给用户看的原因/结论。</summary>
    public string ShortReason = "";
}

/// <summary>
/// COM 故障自愈（v4.19 修订十）。
/// 背景（2026-12-07 同事现场）：
///   · 同事 A：ProgID `AutoCAD.Application.24.3` 在、CLSID {AA46B8A8-…} 未注册（80040154）；
///     通用 ProgID 的 CLSID {8B4929F8-…} 创建实例 80080005 —— COM 通道整条废掉，
///     而程序此前只在「首次环境自检」且「COM 未注册」时跑过一次 /regserver，
///     运行时失败只给文字建议，一张图白等 30~60 秒后判失败。
///   · 同事 B：出图「单张明显变慢」+「RPC 服务器不可用」 —— 同一根因的另一面：
///     每张图都重试 COM，实例被超时杀掉后调用抛 0x800706BA，再重试 accore，单张烧一分钟。
/// 策略：出错先自愈（/regserver → 启动一次 AutoCAD 并 ROT 附加），每批只做一次；
///       自愈仍不行 → 本批熔断停用 COM，剩余图纸只走 accoreconsole，绝不逐张重演。
/// 安全边界：只操作本工具新起的 acad 进程，绝不结束/关闭用户自己的 AutoCAD（沿用 PRJ-008）。
/// </summary>
internal static class ComRepair
{
    /// <summary>自愈总预算（含 /regserver 与启动 AutoCAD），超过即放弃本次自愈。</summary>
    internal const int RepairBudgetMs = 60000;

    /// <summary>启动 AutoCAD 后等待进程出现的上限（冷启实测 8~12s，留足余量）。</summary>
    internal const int AttachWaitMs = 40000;

    /// <summary>每批允许的自愈次数。1 = 只试一次，避免逐张 60 秒重演（同事 B 的「时间异常」）。</summary>
    internal const int RepairsPerRun = 1;

    private static readonly object _gate = new object();
    private static int _attemptsThisRun;
    private static DateTime _lastAttemptUtc = DateTime.MinValue;

    /// <summary>每批开始时调用：重置自愈预算。</summary>
    public static void ResetRunBudget()
    {
        lock (_gate) { _attemptsThisRun = 0; }
    }

    /// <summary>本批是否还能再自愈一次（纯读，供日志/断言）。</summary>
    public static bool BudgetAvailable
    {
        get { lock (_gate) { return _attemptsThisRun < RepairsPerRun; } }
    }

    // ---------- 故障分类（纯函数）----------

    /// <summary>从 HRESULT 数值分类。非 COM 错误返回 Other。</summary>
    internal static ComFault FromHResult(int hr)
    {
        switch ((uint)hr)
        {
            case 0x80040154u: return ComFault.ClassNotRegistered;
            case 0x80080005u: return ComFault.ServerExecFailure;
            case 0x800706BAu:   // RPC_S_SERVER_UNAVAILABLE（"RPC 服务器不可用"）
            case 0x800706BEu:   // RPC_S_CALL_FAILED
            case 0x80010105u:   // RPC_E_SERVERFAULT
            case 0x80010108u:   // RPC_E_DISCONNECTED
            case 0x80010007u:   // RPC_E_SERVER_DIED
                return ComFault.RpcUnavailable;
            default: return ComFault.Other;
        }
    }

    /// <summary>从异常分类：先看 HRESULT（含 InnerException 链），再看文案里的十六进制错误码，最后看关键字。</summary>
    internal static ComFault Classify(Exception ex)
    {
        for (Exception e = ex; e != null; e = e.InnerException)
        {
            try
            {
                int hr = Marshal.GetHRForException(e);
                ComFault f = FromHResult(hr);
                if (f != ComFault.Other) return f;
            }
            catch { }
            ComFault byText = ClassifyText(e.Message);
            if (byText != ComFault.Other) return byText;
        }
        return ex == null ? ComFault.None : ComFault.Other;
    }

    /// <summary>从文本分类：优先认 8 位十六进制错误码（中文系统文案是本地化的，关键字不可靠）。</summary>
    internal static ComFault ClassifyText(string text)
    {
        if (string.IsNullOrEmpty(text)) return ComFault.Other;
        foreach (string token in HexTokens(text))
        {
            uint v;
            if (uint.TryParse(token, System.Globalization.NumberStyles.HexNumber,
                    System.Globalization.CultureInfo.InvariantCulture, out v))
            {
                ComFault f = FromHResult((int)v);
                if (f != ComFault.Other) return f;
            }
        }
        // 兜底关键字（英文/中文系统各一套）
        if (text.IndexOf("RPC 服务器不可用", StringComparison.OrdinalIgnoreCase) >= 0
            || text.IndexOf("RPC server is unavailable", StringComparison.OrdinalIgnoreCase) >= 0)
            return ComFault.RpcUnavailable;
        if (text.IndexOf("REGDB_E_CLASSNOTREG", StringComparison.OrdinalIgnoreCase) >= 0
            || text.IndexOf("没有注册类", StringComparison.Ordinal) >= 0)
            return ComFault.ClassNotRegistered;
        if (text.IndexOf("CO_E_SERVER_EXEC_FAILURE", StringComparison.OrdinalIgnoreCase) >= 0)
            return ComFault.ServerExecFailure;
        return ComFault.Other;
    }

    /// <summary>抽出文本里形如 0x80040154 / 80040154 的 8 位十六进制码（按出现顺序）。</summary>
    internal static IEnumerable<string> HexTokens(string text)
    {
        if (string.IsNullOrEmpty(text)) yield break;
        int i = 0;
        while (i < text.Length)
        {
            int start = -1;
            if (i + 9 < text.Length && text[i] == '0' && (text[i + 1] == 'x' || text[i + 1] == 'X')) start = i + 2;
            else if (i + 8 <= text.Length) start = i;
            if (start < 0) { i++; continue; }
            bool ok = start + 8 <= text.Length;
            for (int k = 0; ok && k < 8; k++)
                if (!Uri.IsHexDigit(text[start + k])) ok = false;
            if (ok && (start + 8 == text.Length || !Uri.IsHexDigit(text[start + 8])))
            {
                string tok = text.Substring(start, 8);
                if (tok.StartsWith("80", StringComparison.Ordinal)) { yield return tok; i = start + 8; continue; }
            }
            i++;
        }
    }

    /// <summary>注册类故障（可用于「修注册」判断）。RPC 类故障只需丢弃实例重建。</summary>
    internal static bool IsRegistrationFault(ComFault f)
        => f == ComFault.ClassNotRegistered || f == ComFault.ServerExecFailure;

    /// <summary>故障的中文短名（日志/界面用）。</summary>
    internal static string Name(ComFault f)
    {
        switch (f)
        {
            case ComFault.ClassNotRegistered: return "COM 类未注册(80040154)";
            case ComFault.ServerExecFailure: return "AutoCAD 服务端无法启动(80080005)";
            case ComFault.RpcUnavailable: return "AutoCAD 实例已失去响应(RPC 服务器不可用)";
            case ComFault.None: return "无故障";
            default: return "其它 COM 错误";
        }
    }

    /// <summary>宿主 exe 所在路径含非 ASCII 时，交互式 AutoCAD 拒绝初始化临时目录（GEN-WIN-021），
    /// 此时「启动 AutoCAD 再附加」这一招必败，只保留 /regserver。</summary>
    internal static bool HostPathIsAscii
    {
        get
        {
            try
            {
                foreach (char c in AppDomain.CurrentDomain.BaseDirectory)
                    if (c > 127) return false;
            }
            catch { }
            return true;
        }
    }

    // ---------- 诊断（注册表现状，直接进失败原因，同事远端可读）----------

    /// <summary>列出候选 ProgID 的真实注册状态：ProgID 是否存在、CLSID、LocalServer32 指向、acad.exe 是否在。</summary>
    internal static string Diagnose()
    {
        var sb = new StringBuilder();
        string acad = null;
        try { acad = ComStarter.LocateAcadExe(); } catch { }
        sb.AppendLine("acad.exe: " + (string.IsNullOrEmpty(acad) ? "未找到" : acad));
        sb.AppendLine("程序路径: " + AppDomain.CurrentDomain.BaseDirectory
            + (HostPathIsAscii ? "（纯英文）" : "（含中文 —— COM 启动会被 AutoCAD 拒绝，见 GEN-WIN-021）"));
        foreach (string progId in ComStarter.Candidates)
        {
            string clsid = ReadDefaultValue(Registry.CurrentUser, @"Software\Classes\" + progId + @"\CLSID")
                ?? ReadDefaultValue(Registry.ClassesRoot, progId + @"\CLSID");
            if (string.IsNullOrEmpty(clsid)) { sb.AppendLine("  " + progId + "：未注册"); continue; }
            string server = ReadDefaultValue(Registry.ClassesRoot, @"CLSID\" + clsid + @"\LocalServer32")
                ?? ReadDefaultValue(Registry.CurrentUser, @"Software\Classes\CLSID\" + clsid + @"\LocalServer32");
            sb.AppendLine("  " + progId + "：CLSID " + clsid
                + (string.IsNullOrEmpty(server) ? " → LocalServer32 缺失（类无法创建）" : " → " + server));
        }
        return sb.ToString().TrimEnd();
    }

    /// <summary>ProgID 是否「类可创建」：ProgID→CLSID→LocalServer32 链条完整且 exe 存在。</summary>
    internal static bool HasUsableRegistration(string progId)
    {
        if (string.IsNullOrEmpty(progId)) return false;
        string clsid = ReadDefaultValue(Registry.CurrentUser, @"Software\Classes\" + progId + @"\CLSID")
            ?? ReadDefaultValue(Registry.ClassesRoot, progId + @"\CLSID");
        if (string.IsNullOrEmpty(clsid)) return false;
        string server = ReadDefaultValue(Registry.ClassesRoot, @"CLSID\" + clsid + @"\LocalServer32")
            ?? ReadDefaultValue(Registry.CurrentUser, @"Software\Classes\CLSID\" + clsid + @"\LocalServer32");
        if (string.IsNullOrEmpty(server)) return false;
        string exe = ExeFromCommand(server);
        return string.IsNullOrEmpty(exe) || File.Exists(exe);
    }

    /// <summary>从 LocalServer32 的命令行取 exe 路径（含引号与参数的情况都覆盖）。</summary>
    internal static string ExeFromCommand(string command)
    {
        if (string.IsNullOrEmpty(command)) return "";
        string s = command.Trim();
        if (s.StartsWith("\"", StringComparison.Ordinal))
        {
            int end = s.IndexOf('"', 1);
            return end > 1 ? s.Substring(1, end - 1) : s.Trim('"');
        }
        int idx = s.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return idx > 0 ? s.Substring(0, idx + 4) : s;
    }

    private static string ReadDefaultValue(RegistryKey root, string path)
    {
        try
        {
            using (RegistryKey k = root.OpenSubKey(path))
                return k == null ? null : (k.GetValue(null) as string);
        }
        catch { return null; }
    }

    // ---------- 自愈主流程 ----------

    /// <summary>按故障类型尝试自愈。每批最多 RepairsPerRun 次，总预算 RepairBudgetMs。
    /// fault=RpcUnavailable 时只需丢弃实例重建（不算修复注册），仍消耗一次预算，避免逐张重演。</summary>
    public static RepairOutcome TryRepair(ComFault fault, Action<string> log)
    {
        var outcome = new RepairOutcome();
        var detail = new StringBuilder();
        var sw = Stopwatch.StartNew();

        lock (_gate)
        {
            if (_attemptsThisRun >= RepairsPerRun)
            {
                outcome.ShortReason = "本批已尝试过一次自愈，不再重复（避免每张白等）";
                outcome.Detail = outcome.ShortReason;
                return outcome;
            }
            _attemptsThisRun++;
            _lastAttemptUtc = DateTime.UtcNow;
        }

        if (fault == ComFault.RpcUnavailable)
        {
            outcome.Repaired = true;   // 实例已死：调用方丢弃重建即可，注册层不必动
            outcome.ShortReason = "已丢弃失去响应的 AutoCAD 实例，准备重建";
            outcome.Detail = outcome.ShortReason;
            Emit(log, "[自愈] " + outcome.ShortReason);
            return outcome;
        }

        if (!IsRegistrationFault(fault))
        {
            outcome.ShortReason = "非注册类 COM 故障（" + Name(fault) + "），不执行注册修复";
            outcome.Detail = outcome.ShortReason;
            return outcome;
        }

        string acad = null;
        try { acad = ComStarter.LocateAcadExe(); } catch { }
        if (string.IsNullOrEmpty(acad))
        {
            outcome.ShortReason = "找不到 acad.exe，无法自动修复 COM 注册";
            outcome.Detail = outcome.ShortReason;
            Emit(log, "[自愈] " + outcome.ShortReason);
            return outcome;
        }

        // 步骤 1：只有「类未注册(80040154)」才值得先跑 /regserver。
        // 「服务端起不来(80080005)」跑 /regserver 基本白等（本机实测：acad /regserver 不退出，30 秒后被 kill），
        // 直接启动一次 AutoCAD 更有效 —— 首次启动本身就会补注册并完成许可确认。
        if (fault == ComFault.ClassNotRegistered)
        {
            Emit(log, "[自愈] 检出 " + Name(fault) + "，先修复注册：\"" + acad + "\" /regserver");
            RunRegServer(acad, detail, log, sw);
        }
        else
        {
            Emit(log, "[自愈] 检出 " + Name(fault) + "（类已注册但起不来），跳过 /regserver，直接启动 AutoCAD 验证");
            detail.AppendLine("  跳过 /regserver：80080005 要靠「启动一次 AutoCAD」补注册/完成许可确认");
        }

        // 注：路径含中文时 AutoCAD 可能拒绝初始化临时目录（GEN-WIN-021），但仍然实测过能成功
        //（本机自测目录就含"自测试工程"），所以只提示、不跳过 —— 不尝试等于永远修不好。
        if (!HostPathIsAscii)
            detail.AppendLine("  提示：程序路径含中文，AutoCAD 可能拒绝初始化临时目录（GEN-WIN-021）；仍尝试一次。");

        // 步骤 2：真实创建一次。这是「到底能不能用」的唯一硬证据 ——
        // 只看注册表（ProgID→CLSID→LocalServer32 齐全）会把「类可创建」误判成「已修好」（本机实测踩过：
        // /regserver 超时被杀，注册表本来就齐全，于是被错判为修复成功）。创建成功就直接交出这个实例。
        var beforeCreate = ComStarter.AcadProcessIds();
        object app = TryCreateOnce(20000, log, detail);
        if (app != null)
        {
            outcome.OwnedPids = SafeRegisterNew(beforeCreate, 3000);
            outcome.Repaired = true;
            outcome.AttachedApp = app;
            outcome.ShortReason = "已能创建 AutoCAD 实例"
                + (outcome.OwnedPids != null ? "（自启 " + outcome.OwnedPids.Count + " 个进程）" : "");
            outcome.Detail = detail.ToString() + outcome.ShortReason;
            Emit(log, "[自愈] " + outcome.ShortReason + "，继续出图");
            return outcome;
        }

        // 步骤 3：创建仍失败 → 启动一次 AutoCAD，再用 ROT 附加已运行实例（绕过类工厂）。
        if (sw.ElapsedMilliseconds > RepairBudgetMs)
        {
            outcome.ShortReason = "自愈预算（" + RepairBudgetMs + "ms）已用完";
            outcome.Detail = detail.ToString() + outcome.ShortReason;
            Emit(log, "[自愈] " + outcome.ShortReason);
            return outcome;
        }

        Emit(log, "[自愈] 创建仍失败，改为启动一次 AutoCAD 并附加已运行实例…");
        var before = ComStarter.AcadProcessIds();
        if (!StartAcad(acad, detail, log))
        {
            string lastLine = detail.ToString().TrimEnd();
            int cut = lastLine.LastIndexOf('\n');
            if (cut >= 0) lastLine = lastLine.Substring(cut + 1);
            outcome.ShortReason = "启动 AutoCAD 失败（" + lastLine.Trim() + "）";
            outcome.Detail = detail.ToString();
            return outcome;
        }

        // 启动成功但慢（冷启 8~12s）；轮询 ROT，拿到实例即视为自愈成功
        var wait = Stopwatch.StartNew();
        while (wait.ElapsedMilliseconds < AttachWaitMs)
        {
            if (ComStarter.TryGetRunningInstance(out app) && app != null) break;
            app = null;
            System.Threading.Thread.Sleep(700);
        }
        if (app == null)
        {
            // 起得来但 COM 附加不上 → 把本次启动的 acad 关掉，避免留一个无主实例
            try { ComStarter.KillNewAcadSince(before); } catch { }
            outcome.ShortReason = "AutoCAD 能启动但 COM 附加失败（" + AttachWaitMs + "ms 内未进 ROT）";
            outcome.Detail = detail.ToString() + outcome.ShortReason;
            Emit(log, "[自愈] " + outcome.ShortReason);
            return outcome;
        }

        outcome.OwnedPids = SafeRegisterNew(before, 3000);
        if (outcome.OwnedPids != null)
            detail.AppendLine("  已登记自启 acad 进程: " + string.Join(",", outcome.OwnedPids));

        outcome.Repaired = true;
        outcome.AttachedApp = app;
        outcome.ShortReason = "已启动一次 AutoCAD 并附加成功（绕过类工厂）";
        outcome.Detail = detail.ToString() + outcome.ShortReason;
        Emit(log, "[自愈] " + outcome.ShortReason + "，准备重试出图");
        return outcome;
    }

    /// <summary>在限时内真实创建一次 AutoCAD 实例（按候选 ProgID 逐个试）。成功返回实例，失败返回 null。</summary>
    private static object TryCreateOnce(int timeoutMs, Action<string> log, StringBuilder detail)
    {
        // 诊断钩子：DWGTOPDF_COM_FORCE_FAULT=2 时连"创建探测"也强制失败，
        // 用于验证自愈第 3 步（启动一次 AutoCAD 并 ROT 附加）这条兜底通道。
        if (Environment.GetEnvironmentVariable("DWGTOPDF_COM_FORCE_FAULT") == "2")
        {
            detail.AppendLine("  创建探测被诊断钩子强制失败（DWGTOPDF_COM_FORCE_FAULT=2）");
            return null;
        }
        for (int i = 0; i < ComStarter.Candidates.Count; i++)
        {
            string progId = ComStarter.Candidates[i];
            Type t = null;
            try { t = Type.GetTypeFromProgID(progId, throwOnError: false); } catch { }
            if (t == null) continue;
            object created = null;
            Exception err = null;
            var timed = Stopwatch.StartNew();
            var task = System.Threading.Tasks.Task.Run(delegate
            {
                try { created = Activator.CreateInstance(t); }
                catch (Exception e) { err = e; }
            });
            if (!task.Wait(timeoutMs))
            {
                detail.AppendLine("  创建探测超时（" + timeoutMs + "ms）: " + progId);
                Emit(log, "[自愈] 创建探测超时（" + timeoutMs + "ms）: " + progId);
                return null;
            }
            if (created != null)
            {
                detail.AppendLine("  创建探测成功: " + progId + "（" + timed.ElapsedMilliseconds + "ms）");
                return created;
            }
            detail.AppendLine("  创建探测失败: " + progId + " -> "
                + (err == null ? "未知原因" : err.Message));
        }
        Emit(log, "[自愈] 所有候选 ProgID 均创建失败");
        return null;
    }

    /// <summary>把「创建/启动过程中新出现的 acad 进程」登记为工具自启（可杀/可收尾关闭）；无新增返回 null。</summary>
    private static HashSet<int> SafeRegisterNew(HashSet<int> before, int waitMs)
    {
        try
        {
            var pids = ComStarter.AcquireAndRegisterNewAcadPids(before, waitMs);
            return pids != null && pids.Count > 0 ? pids : null;
        }
        catch { return null; }
    }

    private static void Emit(Action<string> log, string line)
    {
        try { log?.Invoke(line); } catch { }
        try { BgLogger.Warn(line); } catch { }
    }

    private static bool RunRegServer(string acad, StringBuilder detail, Action<string> log, Stopwatch budget)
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
                int waitMs = Math.Max(8000, RepairBudgetMs / 3);
                if (!p.WaitForExit(waitMs))
                {
                    try { p.Kill(); } catch { }
                    detail.AppendLine("  acad /regserver 超时（" + waitMs + "ms），已终止");
                    Emit(log, "[自愈] acad /regserver 超时（" + waitMs + "ms）");
                    return false;
                }
                detail.AppendLine("  acad /regserver 退出码: " + p.ExitCode
                    + "，耗时 " + budget.ElapsedMilliseconds + "ms");
                return p.ExitCode == 0;
            }
        }
        catch (Exception ex)
        {
            detail.AppendLine("  acad /regserver 失败: " + ex.Message);
            Emit(log, "[自愈] acad /regserver 失败: " + ex.Message);
            return false;
        }
    }

    /// <summary>给不持有 CadConverter 的通道（贴边/副本预处理的 PageSetupPreprocessor）用：
    /// 启动失败先自愈，成功返回可直接使用的实例（可能来自 ROT 附加）。
    /// ownedPids 非空表示该实例由本工具新起，附加后仍可结束/收尾关闭。</summary>
    public static object StartWithRepair(Action<string> log, out HashSet<int> ownedPids, out string failReason)
    {
        ownedPids = null;
        failReason = "";
        try { return ComStarter.StartNewInstance(); }
        catch (Exception ex)
        {
            ComFault fault = Classify(ex);
            Emit(log, "[自愈] AutoCAD COM 启动失败（" + Name(fault) + "），先尝试自动修复…");
            RepairOutcome outcome = TryRepair(fault, log);
            if (outcome.Repaired)
            {
                try
                {
                    if (outcome.AttachedApp != null)
                    {
                        ownedPids = outcome.OwnedPids;
                        return outcome.AttachedApp;
                    }
                    return ComStarter.StartNewInstance();
                }
                catch (Exception ex2)
                {
                    failReason = "自动修复后仍无法创建 AutoCAD 实例：" + ex2.Message
                        + "（自愈记录：" + outcome.ShortReason + "）";
                }
            }
            else
            {
                failReason = "AutoCAD 启动失败，自动修复未成功：" + outcome.ShortReason;
            }
            if (string.IsNullOrEmpty(failReason)) failReason = ex.Message;
            try { failReason += "\n注册表现状：\n" + Diagnose(); } catch { }
            return null;
        }
    }

    private static bool StartAcad(string acad, StringBuilder detail, Action<string> log)
    {
        try
        {
            var psi = new ProcessStartInfo(acad, "")
            {
                UseShellExecute = false,
                CreateNoWindow = false,
                WindowStyle = ProcessWindowStyle.Hidden,
            };
            using (var p = Process.Start(psi))
            {
                detail.AppendLine("  已启动 acad.exe（PID " + (p == null ? "?" : p.Id.ToString()) + "）");
            }
            return true;
        }
        catch (Exception ex)
        {
            detail.AppendLine("  启动 acad.exe 失败: " + ex.Message);
            Emit(log, "[自愈] 启动 acad.exe 失败: " + ex.Message);
            return false;
        }
    }
}

/// <summary>
/// COM 兜底熔断器（v4.19 修订十）。
/// 为什么必须有：COM 启动失败时单张要白等 30~60 秒（创建实例 + 自启进程捕获窗口 + accore 重试），
/// 同事现场「单张明显变慢」就是这么来的；熔断后本批剩余图纸只走 accoreconsole，一次代价换整批正常。
/// </summary>
internal sealed class ComCircuit
{
    /// <summary>连续失败达到该次数即熔断（纯常量，供自测断言）。</summary>
    internal const int DisableThreshold = 2;

    private int _consecutive;

    /// <summary>本批是否已停用 COM 兜底。</summary>
    public bool Disabled { get; private set; }

    public int ConsecutiveFailures => _consecutive;

    /// <summary>纯函数：给定连续失败次数，是否应熔断。</summary>
    internal static bool ShouldDisable(int consecutiveFailures) => consecutiveFailures >= DisableThreshold;

    /// <summary>返回本次是否「刚触发熔断」（调用方据此只打一次日志）。</summary>
    public bool RecordFailure()
    {
        _consecutive++;
        if (!Disabled && ShouldDisable(_consecutive))
        {
            Disabled = true;
            return true;
        }
        return false;
    }

    public void RecordSuccess() { _consecutive = 0; }

    public void Reset()
    {
        _consecutive = 0;
        Disabled = false;
    }
}
