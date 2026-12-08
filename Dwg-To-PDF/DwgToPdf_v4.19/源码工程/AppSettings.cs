using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace DwgToPdf.Batch;

/// <summary>v4.6 用户设置（持久化到 %APPDATA%\DwgToPdf\settings.json）。
/// 自定义项：质量审查最小文件大小、识别块图框用户自定义块名、图片高清出图、PDF 输出结构。
/// v4.6 新增界面状态记忆：输出文件夹、主界面选项、窗口大小/位置（启动自动恢复上次状态）。
/// 首次启动若文件不存在则自动创建默认值；保存失败不抛异常（写日志 + 用内存值）。
/// 注：手写 JSON 序列化（少量字段）以避免 .NET 4.8 缺少 System.Text.Json。</summary>
public class AppSettings
{
    /// <summary>默认：质量审查判定"PDF 过小"的下限（字节）。
    /// v4.18 修订六（用户要求）：10KB → 5KB —— 5KB 以下直接判不合格。</summary>
    public int QualityMinFileSizeBytes { get; set; } = 5 * 1024;

    /// <summary>默认：用户自定义 INSERT 块名（额外补充模式——默认识别所有 INSERT 块；这里只追加）。
    /// 例：["EQWE", "MY_FRAME"]，逗号或换行分隔。</summary>
    public List<string> ExtraBlockNames { get; set; } = new List<string>();

    /// <summary>v4.15：含真光栅 IMAGE（且外部图完整）图纸的高清出图 dpi（= AutoCAD 的「光栅图像质量」）。
    /// 0=关闭；1200/2400/4800=该类图纸改走 COM + DwgToPdf_Quality&lt;dpi&gt;.pc3（更慢但清晰）。
    /// v4.18 修订六（用户要求）：默认由 2400 改为 0（关闭，按原方式出图）——需要图片清晰时再自行开启。</summary>
    public int RasterImageDpi { get; set; } = 0;

    /// <summary>v4.18：矢量质量(E) dpi。对应 AutoCAD「PDF 选项 → 质量 → 矢量质量(E)」，
    /// 仅在高清出图（含图片图纸走 COM）路径生效；常规 accoreconsole -EXPORT 路径不认该设置。
    /// 1200/2400/4800 三档；v4.18 修订六（用户要求）：默认由 2400 改为 1200。
    /// AutoCAD 约束「光栅质量不能超过矢量质量」由
    /// PrintQuality.ResolveVectorDpi 在生成 pc3 时兜底（矢量不得低于光栅）。</summary>
    public int VectorQualityDpi { get; set; } = 1200;

    /// <summary>v4.5：PDF 输出结构。false=按原文件夹结构（默认，PDF 随源目录层级存放）；
    /// true=全部放在输出文件夹\PDF文件\ 根下（不同子目录同名图纸工作名=子目录前缀，互不覆盖）。</summary>
    public bool PdfFlatOutput { get; set; } = false;

    /// <summary>v4.8：dwg 大于该字节数时本轮不转换。0=不限制（默认）。
    /// v4.12：改为"退回待转换"——不判失败，保留在「待处理」栏，可在其他图纸完成后继续转换。</summary>
    public long MaxDwgSizeBytes { get; set; } = 0;

    // v4.12：删除 "长时转换提醒"（原 v4.8 SlowFileRemindSeconds 设置项）——用户反馈该提醒无价值。
    // 旧 settings.json 里残留的该键读取时会被忽略（ReadXxx 按名查找，未识别的键不参与）。

    /// <summary>v4.12：单张转换超时秒数（0=不限制）。超时则中止该张并退回「待处理」栏。
    /// 新键（不复用 SlowFileRemindSeconds），默认 0 避免旧配置 30 秒直接导致大量中止。
    /// v4.18 修订六（用户要求）：默认 0 → 15 秒（accore 单张实测 2~3 秒，15 秒足够；超时即硬停该张）。
    /// v4.19 修订十一（用户插播要求，2026-12-07）：初始默认 15 → **30 秒**（大图/高清/COM 兜底更从容，
    /// 真卡死时仍能硬停）。老配置里仍是旧默认 15 的迁移成 30；用户手动改过的值保留。</summary>
    public int ConvertTimeoutSeconds { get; set; } = 30;

    // === v4.6：界面状态记忆（记住上次使用状态，启动自动恢复） ===

    /// <summary>v4.6：上次使用的输出文件夹路径（空=未设置过）。</summary>
    public string LastOutputDir { get; set; } = "";

    /// <summary>v4.6：边距选项。true=有边距（居中，默认）；false=无边距（贴边）。</summary>
    public bool MarginOn { get; set; } = true;

    /// <summary>v4.6：配色下拉索引。0=黑白（默认）1=彩色。</summary>
    public int ColorIndex { get; set; } = 0;

    /// <summary>v4.6：模式下拉索引。0=通用版 1=公司版（默认）。</summary>
    public int ModeIndex { get; set; } = 1;

    /// <summary>v4.6：显示线宽选项（默认关）。</summary>
    public bool LineWeight { get; set; } = false;

    /// <summary>v4.6：质检档位。v4.19 起由「开/关」布尔改为三档：
    /// 0=关（完全不核查，连 5KB 空文件闸门也一并关闭）、1=低（只查文件体积 + 文件尾 %%EOF）、
    /// 2=高（现行 5 项全查：体积/MediaBox/内容流/页数/%%EOF）。
    /// 用户明确要求默认「关」——质检要全量读 PDF，是出图后的主要 IO 开销。
    /// 旧配置里的 QualityCheck 布尔由 SettingsRevision 4 迁移映射（统一落到「关」）。</summary>
    public int QualityCheckLevel { get; set; } = QualityLevelOff;

    /// <summary>质检档位常量。</summary>
    public const int QualityLevelOff = 0;
    public const int QualityLevelLow = 1;
    public const int QualityLevelHigh = 2;

    /// <summary>质检档位的中文名（日志/界面/自测共用一处，避免多处硬编码漂移）。</summary>
    public static string QualityLevelName(int level)
    {
        switch (level)
        {
            case QualityLevelLow: return "低";
            case QualityLevelHigh: return "高";
            default: return "关";
        }
    }

    // v4.19 修订九（用户要求）：识别与出图合并已固定开启——删掉 MergeSession 字段与设置窗口开关，
    // 不再提供界面选择权（实测合并是纯优化：每张少一次 accoreconsole 冷启，输出逐字节一致）。
    // 仅保留环境变量逃生口，用于隔离排查问题出在识别段还是出图段：
    //   DWGTOPDF_SPLIT_SESSION=1 强制回退两段式（见 ConverterEngine / ConverterEngine.Plot）。
    // 另有三种情况本来就走两段式，与开关无关：贴边(M=0)、含真光栅图片高清出图(RasterImageDpi>0)、
    // DWGTOPDF_COM_SHADE=1。

    /// <summary>v4.6：识别块图框选项。
    /// v4.11 起默认开；v4.12 一度改为 false（识别 +45%）；v4.18 修订六（用户要求）恢复默认 true。</summary>
    public bool BlockFrame { get; set; } = true;

    /// <summary>v4.19 修订十二（用户要求：两种脚本加载方式放进设置，不再只能靠环境变量/自动判断）：
    ///   · 0=自动（默认）——按 AutoCAD 安全加载设置判断，非受信任目录自动内联，最稳；
    ///   · 1=加载文件 —— 强制 (load)；系统安全加载开启时可能提示"安全加载"，仅排障/受信任环境用；
    ///   · 2=内联执行 —— 不加载外部文件，直接发送脚本内容；不弹提示，脚本较大时略慢（~0.4 秒/张）。
    /// 旧配置没有该字段 → 反序列化后即 0（自动），行为与升级前完全一致，无需迁移。</summary>
    public int LispLoadMode { get; set; } = LispLoadAuto;

    public const int LispLoadAuto = 0;
    public const int LispLoadFile = 1;
    public const int LispLoadInline = 2;

    /// <summary>加载方式的中文名（设置窗口/日志/自测共用，避免多处硬编码漂移）。</summary>
    public static string LispLoadModeName(int mode)
    {
        switch (mode)
        {
            case LispLoadFile: return "加载文件";
            case LispLoadInline: return "内联执行";
            default: return "自动";
        }
    }

    /// <summary>v4.6：窗口位置/大小（启动恢复）。HasValue=false 表示未记录过，走默认居中。</summary>
    public int? WinLeft { get; set; }
    public int? WinTop { get; set; }
    public int? WinWidth { get; set; }
    public int? WinHeight { get; set; }
    public bool WinMaximized { get; set; } = false;

    /// <summary>v4.17 修订三（2026-10-15 用户需求）：PDF 子文件夹名称模板。
    /// 每次"开始转换"按**该轮开始时刻**展开一次，作为输出文件夹下的 PDF 子目录名，
    /// 使每批产出的 PDF 各自归入独立文件夹、互不覆盖。
    /// 可用占位符：HH=时、mm=分、ss=秒，另支持 yyyy / MM / dd（当时钟精度不够时可用日期）。
    /// v4.18 修订七（用户要求）：设置窗口不再暴露该项，模板固定为默认值
    /// "PDF-MM／dd／HH：mm：ss"（月／日／时：分：秒，如 PDF-12／05／16：45：30）。
    /// 非法路径字符会被过滤；空白/过滤后为空回落默认值；同一秒内再次转换自动追加 -2、-3。</summary>
    public string PdfFolderTemplate { get; set; } = PdfFolderTemplateDefault;

    /// <summary>v4.18：日志抽屉是否展开（默认收起——收起态只占 34px，把 96px 还给图纸清单；
    /// 用户展开过一次后记住状态，下次启动沿用）。</summary>
    public bool LogExpanded { get; set; } = false;

    /// <summary>v4.18 修订六：设置结构版本。老 settings.json 没有该键 → 读出来是 Legacy(1)，
    /// Load 时一次性迁移到当前默认值并回写，避免"改了默认值但老机器仍是旧值"。
    /// 属性默认值故意保持 Legacy，这样缺键的旧文件才会触发迁移。</summary>
    public int SettingsRevision { get; set; } = SettingsRevisionLegacy;

    /// <summary>修订六之前的配置（默认值集：光栅 2400 / 矢量 2400 / 超时 0 / 块图框关 / 质量下限 10KB /
    /// PDF 子文件夹 PDF-HH:mm:ss）。</summary>
    public const int SettingsRevisionLegacy = 1;

    /// <summary>修订六（2026-12-05）改默认值：
    /// 光栅质量=关闭(0)、矢量质量=1200、超时=15s、块图框=开、质量下限=5KB。</summary>
    public const int SettingsRevisionDefaults = 2;

    /// <summary>当前设置结构版本。v4.19：质检改三档（默认关）+ 识别与出图合并（默认开）。</summary>
    public const int SettingsRevisionCurrent = 5;

    /// <summary>settings.json 路径：%APPDATA%\DwgToPdf\settings.json</summary>
    public static string DefaultPath
    {
        get
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "DwgToPdf");
            return Path.Combine(dir, "settings.json");
        }
    }

    /// <summary>v4.17 修订三：PDF 子文件夹名称模板的占位符展开。
    /// 时间分隔符用全角冒号「：」（Windows 文件名不允许半角冒号，用户要求时间按 时:分:秒 书写）。
    /// 支持 HH（时）/ mm（分）/ ss（秒）/ yyyy / MM / dd —— 时钟精度不够时可用日期组合。
    /// 用户若手打半角冒号 ":"，会自动映射为全角「：」，避免被当非法字符静默丢掉。
    /// 展开后过滤 Windows 路径非法字符（\ / : * ? " &lt; &gt; | 与控制字符）并收尾去点号/空格；
    /// 空白模板、过滤后为空、或长度超限时回落默认模板。
    /// 注意：展开只做一次（每轮转换开始时按该时刻），不再二次替换。</summary>
    public static string ExpandPdfFolderTemplate(string template, DateTime startedAt)
    {
        string t = (template ?? "").Trim();
        if (t.Length == 0) t = PdfFolderTemplateDefault;
        string s = t
            .Replace("yyyy", startedAt.ToString("yyyy"))
            .Replace("MM", startedAt.ToString("MM"))
            .Replace("dd", startedAt.ToString("dd"))
            .Replace("HH", startedAt.ToString("HH"))
            .Replace("mm", startedAt.ToString("mm"))
            .Replace("ss", startedAt.ToString("ss"));
        // v4.17 修订三（用户要求）：时间分隔符改用冒号。半角冒号 ':' 是 Windows 文件名非法字符，
        // 直接过滤会把 "09:08:07" 变成 "090807"（分隔符全丢）——故先统一映射为全角「：」。
        s = s.Replace(':', '\uFF1A');
        var sb = new StringBuilder();
        foreach (char c in s)
        {
            if (c == '\\' || c == '/' || c == ':' || c == '*' || c == '?' || c == '"'
                || c == '<' || c == '>' || c == '|' || char.IsControl(c)) continue;
            sb.Append(c);
        }
        s = sb.ToString().Trim().TrimEnd('.', ' ');
        if (s.Length == 0) s = PdfFolderNameDefault;
        if (s.Length > 64) s = s.Substring(0, 64).Trim().TrimEnd('.', ' ');
        return s.Length == 0 ? PdfFolderNameDefault : s;
    }

    /// <summary>PDF 子文件夹默认名（v4.17 及以前的固定名），模板解析失败时用它兜底。</summary>
    public const string PdfFolderNameDefault = "PDF文件";

    /// <summary>PDF 子文件夹名称模板的默认值（v4.18 修订七）：
    /// 月／日／时：分：秒 —— 例 12月5日16:45:30 → "PDF-12／05／16：45：30"。
    /// 分隔符必须是**全角**「／」「：」：半角 / 与 : 是 Windows 文件名非法字符，
    /// 展开阶段会被当作非法字符过滤掉（"12/05" 会变成 "1205"），所以常量里直接写全角。
    /// 设置窗口已不暴露该输入项（用户要求删掉），此模板为固定值。</summary>
    public const string PdfFolderTemplateDefault = "PDF-MM／dd／HH：mm：ss";

    /// <summary>从指定路径加载；文件不存在则创建并返回默认值。加载失败回退内存默认。
    /// v4.18 修订六：读到老版本配置（缺 SettingsRevision 键 = Legacy）时，一次性迁移到新默认值并回写。</summary>
    public static AppSettings Load(string path = null)
    {
        if (string.IsNullOrEmpty(path)) path = DefaultPath;
        try
        {
            if (!File.Exists(path))
            {
                var fresh = new AppSettings();
                fresh.SettingsRevision = SettingsRevisionCurrent;
                fresh.Save(path);
                return fresh;
            }
            string json = File.ReadAllText(path, Encoding.UTF8);
            var loaded = Parse(json);
            if (loaded.SettingsRevision < SettingsRevisionCurrent)
            {
                loaded.ApplyRevisionDefaults();
                loaded.Save(path); // 回写失败不影响本次使用：内存值已生效
            }
            return loaded;
        }
        catch
        {
            var fallback = new AppSettings();
            fallback.SettingsRevision = SettingsRevisionCurrent;
            return fallback;
        }
    }

    /// <summary>v4.18 修订六 / 修订七 / v4.19：老配置 → 新默认值的分段一次性迁移。
    /// 按版本号逐档升级：<2 覆盖五项默认值；<3 覆盖 PDF 子文件夹模板；<4 质检改三档（默认关）+ 合并会话；
    /// <5 单张转换超时默认 15→30 秒。
    /// 已是 revision 2 的配置**不会**被再次覆盖那五项——用户此后手改的值必须留住。
    /// 其余字段（输出目录、窗口位置、块名列表等）一概不动。</summary>
    private void ApplyRevisionDefaults()
    {
        int rev = SettingsRevision;
        if (rev < SettingsRevisionDefaults)
        {
            QualityMinFileSizeBytes = 5 * 1024;
            RasterImageDpi = 0;
            VectorQualityDpi = 1200;
            ConvertTimeoutSeconds = 30;
            BlockFrame = true;
        }
        if (rev < 3)
        {
            // 修订七：子文件夹名固定为 PDF-月／日／时：分：秒，旧的自定义模板（PDF-HH:mm:ss）作废
            PdfFolderTemplate = PdfFolderTemplateDefault;
        }
        if (rev < 4)
        {
            // v4.19（用户要求）：质检由布尔「开」改为三档，默认「关」（连 5KB 闸门一起关）；
            // 合并识别与出图为单会话——v4.19 修订九 起该行为已固定，不再有字段可迁移。
            QualityCheckLevel = QualityLevelOff;
        }
        if (rev < 5)
        {
            // v4.19 修订十一（用户插播要求，2026-12-07）：单张转换超时默认 15 → 30 秒。
            // 只改"仍是旧默认 15"的配置；用户手动设过 20/40/0 的一律保留（0=不限制，绝不能被改成 30）。
            if (ConvertTimeoutSeconds == 15) ConvertTimeoutSeconds = 30;
        }
        SettingsRevision = SettingsRevisionCurrent;
    }

    /// <summary>保存到指定路径（默认 DefaultPath）。失败静默（仅回 false）。</summary>
    public bool Save(string path = null)
    {
        if (string.IsNullOrEmpty(path)) path = DefaultPath;
        try
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(path, ToJson(this), new UTF8Encoding(false));
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>将字节数格式化为最易读单位（KB/MB）。</summary>
    public static string FormatBytes(long bytes)
    {
        if (bytes >= 1024L * 1024) return (bytes / 1024.0 / 1024.0).ToString("0.##") + " MB";
        if (bytes >= 1024) return (bytes / 1024.0).ToString("0") + " KB";
        return bytes + " B";
    }

    // === 手写 JSON 序列化/反序列化（少量字段，避免 System.Text.Json 依赖）===

    public static string ToJson(AppSettings s)
    {
        var sb = new StringBuilder();
        sb.Append("{");
        sb.Append("\"QualityMinFileSizeBytes\":").Append(s.QualityMinFileSizeBytes).Append(",");
        // v4.15：含图片图纸高清出图 dpi（0=关闭）
        sb.Append("\"RasterImageDpi\":").Append(s.RasterImageDpi).Append(",");
        // v4.18：矢量质量(E) dpi（对应 AutoCAD「PDF 选项 → 质量 → 矢量质量」，仅高清 COM 路径生效）
        sb.Append("\"VectorQualityDpi\":").Append(s.VectorQualityDpi).Append(",");
        sb.Append("\"PdfFlatOutput\":").Append(s.PdfFlatOutput ? "true" : "false").Append(",");
        // v4.8：大文件阈值（v4.12 起语义=超过则退回待转换）
        sb.Append("\"MaxDwgSizeBytes\":").Append(s.MaxDwgSizeBytes).Append(",");
        // v4.12：单张转换超时秒数（0=不限制）
        sb.Append("\"ConvertTimeoutSeconds\":").Append(s.ConvertTimeoutSeconds).Append(",");
        sb.Append("\"ExtraBlockNames\":[");
        if (s.ExtraBlockNames != null)
        {
            bool first = true;
            foreach (var n in s.ExtraBlockNames)
            {
                if (!first) sb.Append(",");
                first = false;
                sb.Append("\"").Append(EscapeJson(n)).Append("\"");
            }
        }
        sb.Append("],");
        // v4.6：界面状态记忆（窗口位置四值任一缺失即不恢复，保持居中默认）
        sb.Append("\"LastOutputDir\":\"").Append(EscapeJson(s.LastOutputDir ?? "")).Append("\",");
        sb.Append("\"MarginOn\":").Append(s.MarginOn ? "true" : "false").Append(",");
        sb.Append("\"ColorIndex\":").Append(s.ColorIndex).Append(",");
        sb.Append("\"ModeIndex\":").Append(s.ModeIndex).Append(",");
        sb.Append("\"LineWeight\":").Append(s.LineWeight ? "true" : "false").Append(",");
        // v4.19：质检三档（0=关 1=低 2=高，默认关）；识别与出图合并已固定开启，不再落盘
        sb.Append("\"QualityCheckLevel\":").Append(s.QualityCheckLevel).Append(",");
        sb.Append("\"BlockFrame\":").Append(s.BlockFrame ? "true" : "false").Append(",");
        sb.Append("\"WinLeft\":").Append(NullableJson(s.WinLeft)).Append(",");
        sb.Append("\"WinTop\":").Append(NullableJson(s.WinTop)).Append(",");
        sb.Append("\"WinWidth\":").Append(NullableJson(s.WinWidth)).Append(",");
        sb.Append("\"WinHeight\":").Append(NullableJson(s.WinHeight)).Append(",");
        sb.Append("\"WinMaximized\":").Append(s.WinMaximized ? "true" : "false").Append(",");
        // v4.17 修订三 / v4.18 修订七：PDF 子文件夹名称模板（固定默认 PDF-MM／dd／HH：mm：ss）
        sb.Append("\"PdfFolderTemplate\":\"").Append(EscapeJson(s.PdfFolderTemplate ?? "")).Append("\",");
        // v4.18：日志抽屉展开状态
        sb.Append("\"LogExpanded\":").Append(s.LogExpanded ? "true" : "false").Append(",");
        // v4.18 修订六：设置结构版本（写出的永远是当前版本，读入时旧版本触发一次性迁移）
        sb.Append("\"SettingsRevision\":").Append(SettingsRevisionCurrent);
        sb.Append("}");
        return sb.ToString();
    }

    /// <summary>v4.6：可空整数 JSON 表示（null 不带引号）。</summary>
    private static string NullableJson(int? v)
    {
        return v.HasValue ? v.Value.ToString() : "null";
    }

    /// <summary>极简 JSON 解析：键值 + 字符串数组。足够少量字段使用。</summary>
    public static AppSettings Parse(string json)
    {
        var s = new AppSettings();
        if (string.IsNullOrEmpty(json)) return s;
        // 提取整数值
        s.QualityMinFileSizeBytes = ReadIntField(json, "QualityMinFileSizeBytes", s.QualityMinFileSizeBytes);
        // v4.15：含图片图纸高清出图 dpi（缺字段=默认 2400）
        s.RasterImageDpi = ReadIntField(json, "RasterImageDpi", s.RasterImageDpi);
        // v4.18：矢量质量(E) dpi（缺字段=默认 2400；旧 settings.json 无该键时平滑回落）
        s.VectorQualityDpi = ReadIntField(json, "VectorQualityDpi", s.VectorQualityDpi);
        s.PdfFlatOutput = ReadBoolField(json, "PdfFlatOutput", s.PdfFlatOutput);
        // v4.8：大文件阈值（缺字段=保持默认值；v4.12 起语义=超过则退回待转换）
        s.MaxDwgSizeBytes = ReadLongField(json, "MaxDwgSizeBytes", s.MaxDwgSizeBytes);
        // v4.12：单张转换超时秒数（缺字段=0 不限制）
        s.ConvertTimeoutSeconds = ReadIntField(json, "ConvertTimeoutSeconds", s.ConvertTimeoutSeconds);
        s.ExtraBlockNames = ReadStringArrayField(json, "ExtraBlockNames");
        // v4.6：界面状态记忆（缺字段=未记录过，保持属性默认值）
        s.LastOutputDir = ReadStringField(json, "LastOutputDir", s.LastOutputDir);
        s.MarginOn = ReadBoolField(json, "MarginOn", s.MarginOn);
        s.ColorIndex = ReadIntField(json, "ColorIndex", s.ColorIndex);
        s.ModeIndex = ReadIntField(json, "ModeIndex", s.ModeIndex);
        s.LineWeight = ReadBoolField(json, "LineWeight", s.LineWeight);
        // v4.19：质检三档（缺字段=默认关；旧版的 QualityCheck 布尔由迁移统一映射）
        s.QualityCheckLevel = ReadIntField(json, "QualityCheckLevel", s.QualityCheckLevel);
        // v4.19 修订九：旧配置里的 "MergeSession"（无论 true/false）一律忽略——合并已固定开启
        s.BlockFrame = ReadBoolField(json, "BlockFrame", s.BlockFrame);
        s.WinLeft = ReadNullableIntField(json, "WinLeft");
        s.WinTop = ReadNullableIntField(json, "WinTop");
        s.WinWidth = ReadNullableIntField(json, "WinWidth");
        s.WinHeight = ReadNullableIntField(json, "WinHeight");
        s.WinMaximized = ReadBoolField(json, "WinMaximized", s.WinMaximized);
        // v4.17 修订三：PDF 子文件夹名称模板（缺字段=默认模板；老版本存的自定义值由迁移统一覆盖）
        s.PdfFolderTemplate = ReadStringField(json, "PdfFolderTemplate", s.PdfFolderTemplate);
        // v4.18：日志抽屉展开状态（缺字段=默认收起）
        s.LogExpanded = ReadBoolField(json, "LogExpanded", s.LogExpanded);
        // v4.18 修订六：设置结构版本（缺字段=Legacy，交由 Load 触发一次性迁移）
        s.SettingsRevision = ReadIntField(json, "SettingsRevision", s.SettingsRevision);
        return s;
    }

    /// <summary>v4.6：字符串字段解析（带引号转义还原；字段缺失返回默认值）。</summary>
    private static string ReadStringField(string json, string key, string def)
    {
        int idx = json.IndexOf("\"" + key + "\"", StringComparison.Ordinal);
        if (idx < 0) return def;
        int colon = json.IndexOf(':', idx);
        if (colon < 0) return def;
        int q1 = json.IndexOf('"', colon + 1);
        if (q1 < 0) return def;
        int i = q1 + 1;
        var sb = new StringBuilder();
        while (i < json.Length)
        {
            char c = json[i];
            if (c == '\\' && i + 1 < json.Length)
            {
                char n = json[i + 1];
                switch (n)
                {
                    case '\\': sb.Append('\\'); i += 2; continue;
                    case '"': sb.Append('"'); i += 2; continue;
                    case 'n': sb.Append('\n'); i += 2; continue;
                    case 'r': sb.Append('\r'); i += 2; continue;
                    case 't': sb.Append('\t'); i += 2; continue;
                    default: sb.Append(n); i += 2; continue;
                }
            }
            if (c == '"') return sb.ToString();
            sb.Append(c);
            i++;
        }
        return sb.ToString();
    }

    /// <summary>v4.6：可空整数字段解析（缺失或 null 返回 null）。</summary>
    private static int? ReadNullableIntField(string json, string key)
    {
        int idx = json.IndexOf("\"" + key + "\"", StringComparison.Ordinal);
        if (idx < 0) return null;
        int colon = json.IndexOf(':', idx);
        if (colon < 0) return null;
        int end = colon + 1;
        while (end < json.Length && (json[end] == ' ' || json[end] == '\t' || json[end] == '\n' || json[end] == '\r')) end++;
        if (json.IndexOf("null", end, StringComparison.Ordinal) == end) return null;
        int numStart = end;
        if (end < json.Length && (json[end] == '-' || char.IsDigit(json[end]))) end++;
        while (end < json.Length && char.IsDigit(json[end])) end++;
        if (end == numStart) return null;
        int v;
        return int.TryParse(json.Substring(numStart, end - numStart), out v) ? v : (int?)null;
    }

    /// <summary>极简 JSON 布尔解析：true/false。缺省或解析失败用默认值。</summary>
    private static bool ReadBoolField(string json, string key, bool def)
    {
        int idx = json.IndexOf("\"" + key + "\"", StringComparison.Ordinal);
        if (idx < 0) return def;
        int colon = json.IndexOf(':', idx);
        if (colon < 0) return def;
        int end = colon + 1;
        while (end < json.Length && (json[end] == ' ' || json[end] == '\t' || json[end] == '\n' || json[end] == '\r')) end++;
        if (json.IndexOf("true", end, StringComparison.Ordinal) == end) return true;
        if (json.IndexOf("false", end, StringComparison.Ordinal) == end) return false;
        return def;
    }

    private static int ReadIntField(string json, string key, int def)
    {
        int idx = json.IndexOf("\"" + key + "\"", StringComparison.Ordinal);
        if (idx < 0) return def;
        int colon = json.IndexOf(':', idx);
        if (colon < 0) return def;
        int end = colon + 1;
        while (end < json.Length && (json[end] == ' ' || json[end] == '\t' || json[end] == '\n' || json[end] == '\r')) end++;
        int numStart = end;
        if (end < json.Length && (json[end] == '-' || char.IsDigit(json[end]))) end++;
        while (end < json.Length && char.IsDigit(json[end])) end++;
        if (end == numStart) return def;
        int v;
        return int.TryParse(json.Substring(numStart, end - numStart), out v) ? v : def;
    }

    private static long ReadLongField(string json, string key, long def)
    {
        int idx = json.IndexOf("\"" + key + "\"", StringComparison.Ordinal);
        if (idx < 0) return def;
        int colon = json.IndexOf(':', idx);
        if (colon < 0) return def;
        int end = colon + 1;
        while (end < json.Length && (json[end] == ' ' || json[end] == '\t' || json[end] == '\n' || json[end] == '\r')) end++;
        int numStart = end;
        if (end < json.Length && (json[end] == '-' || char.IsDigit(json[end]))) end++;
        while (end < json.Length && char.IsDigit(json[end])) end++;
        if (end == numStart) return def;
        long v;
        return long.TryParse(json.Substring(numStart, end - numStart), out v) ? v : def;
    }

    private static List<string> ReadStringArrayField(string json, string key)
    {
        var result = new List<string>();
        int idx = json.IndexOf("\"" + key + "\"", StringComparison.Ordinal);
        if (idx < 0) return result;
        int lb = json.IndexOf('[', idx);
        if (lb < 0) return result;
        int rb = json.IndexOf(']', lb);
        if (rb < 0) return result;
        string inside = json.Substring(lb + 1, rb - lb - 1);
        // 简易字符串提取：扫描双引号
        int i = 0;
        while (i < inside.Length)
        {
            int q1 = inside.IndexOf('"', i);
            if (q1 < 0) break;
            int q2 = inside.IndexOf('"', q1 + 1);
            if (q2 < 0) break;
            string s = UnescapeJson(inside.Substring(q1 + 1, q2 - q1 - 1));
            if (s.Length > 0) result.Add(s);
            i = q2 + 1;
        }
        return result;
    }

    private static string EscapeJson(string s)
    {
        if (s == null) return "";
        return s.Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", "\\n").Replace("\r", "\\r").Replace("\t", "\\t");
    }

    private static string UnescapeJson(string s)
    {
        if (string.IsNullOrEmpty(s)) return s;
        var sb = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '\\' && i + 1 < s.Length)
            {
                char n = s[i + 1];
                switch (n)
                {
                    case '\\': sb.Append('\\'); i++; break;
                    case '"': sb.Append('"'); i++; break;
                    case 'n': sb.Append('\n'); i++; break;
                    case 'r': sb.Append('\r'); i++; break;
                    case 't': sb.Append('\t'); i++; break;
                    default: sb.Append(n); i++; break;
                }
            }
            else sb.Append(c);
        }
        return sb.ToString();
    }
}
