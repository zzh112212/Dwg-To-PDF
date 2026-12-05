using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace DwgToPdf.Batch
{
    /// <summary>v4.19：单会话出图 —— 把「图框识别 → 选纸 → 页面设置(entmod) → -EXPORT」
    /// 全部塞进**同一个** accoreconsole 进程。原来一张图要两次进程冷启（识别一次、出图一次），
    /// 实测识别 1.87s（几乎全是冷启动）+ 出图 2.73s；合并后单张 5.68s → 3.23s（−43%），
    /// 批量 8 路并行 15 张 15.1s → 8.2s（−46%），输出与原两段式逐字节一致（仅时间戳差异）。
    ///
    /// 与两段式的差异（刻意的）：
    ///   · 图框校验改在本会话结束后由 C# 做（FrameValidator.IsAcceptable），失败仍按"图框问题"判失败；
    ///   · 纸型选择在 LISP 内按 PageSpec.Resolve 的同一规则算一遍（plotdirect.lsp），
    ///     C# 侧再用返回的图框重算一次 PageSpec.Resolve 用于质检/日志，两者必须有相同 media；
    ///   · 缓存条目在会话成功后由 C# 写入（图框/G76/图片计数都从 .out 解析，与阶段1 同一套 ParseResult）。
    ///
    /// 不适用（调用方须先判断并回退两段式）：
    ///   · 贴边模式 margin=0（会走"副本 + COM 预处理"路径，无内联页面设置可合并）；
    ///   · 含真光栅图片的高清出图 RasterImageDpi&gt;0（必须走 COM + 专用 pc3）；
    ///   · 环境变量 DWGTOPDF_COM_SHADE=1（强制 G76≥3 走 COM）、DWGTOPDF_SPLIT_SESSION=1（强制回退）。</summary>
    internal sealed class MergedPlotSession
    {
        private static readonly Encoding Gb2312 = Encoding.GetEncoding("GB2312");
        private readonly string _accoreConsole;

        public MergedPlotSession(string accoreConsole) { _accoreConsole = accoreConsole; }

        /// <summary>合并会话结果。</summary>
        public sealed class Result
        {
            public bool Ok;
            public string Reason = "";
            /// <summary>识别出的图框（已含 G76/图片计数，可直接写缓存）。</summary>
            public FrameBox Box;
            /// <summary>LISP 侧选出的纸型名（用于与 C# PageSpec.Resolve 对账）。</summary>
            public string Media = "";
            public bool CompanyMissed;
            public string LogPath = "";
        }

        /// <summary>出图一张（识别+出图合并）。pdfPath 为最终 PDF 路径；失败时 reason 给出原因。</summary>
        public Result Plot(string dwg, string pdfPath, string plotter, string ctb, double marginMm,
                           string tempDir, string blockFlag, string extraBlocks, bool lineweights,
                           bool company, Func<bool> isCancelled, int qualityLevel)
        {
            var res = new Result();
            try
            {
                if (marginMm <= 0) { res.Reason = "合并会话不支持贴边(M=0)"; return res; }
                string outTxt = Path.Combine(tempDir, "mg_" + Guid.NewGuid().ToString("N") + ".out");
                string scrPath = Path.Combine(tempDir, "mg_" + Guid.NewGuid().ToString("N") + ".scr");
                string workDir = Path.Combine(tempDir, "mgwork_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(workDir);
                Directory.CreateDirectory(tempDir);
                File.WriteAllText(scrPath, BuildScript(outTxt, plotter, ctb, marginMm, blockFlag, extraBlocks, lineweights, company), Gb2312);
                res.LogPath = Path.Combine(workDir, "session.log");
                string stdout = RunSession(dwg, scrPath, workDir, res.LogPath, isCancelled);
                if (!string.IsNullOrEmpty(stdout) && stdout.IndexOf("PDFDIRECT:COMPANY-MISS", StringComparison.Ordinal) >= 0)
                    res.CompanyMissed = true;

                // 图框（与阶段1 同一套解析：.out 首行是 EXTENT，真图框在后）
                res.Box = FrameExtractor.ParseResult(outTxt, dwg);
                int m = stdout.LastIndexOf("PDFDIRECT:OK|", StringComparison.Ordinal);
                if (m >= 0)
                {
                    string tail = stdout.Substring(m + "PDFDIRECT:OK|".Length).Trim();
                    int nl = tail.IndexOfAny(new[] { '\r', '\n' });
                    if (nl >= 0) tail = tail.Substring(0, nl);
                    int bar = tail.IndexOf('|');
                    res.Media = bar > 0 ? tail.Substring(0, bar).Trim() : tail.Trim();
                }

                // -EXPORT 默认输出到工作目录、名为 <图纸名>-Model.pdf；取最新一个移动
                string[] got = Directory.GetFiles(workDir, "*.pdf", SearchOption.AllDirectories);
                if (got.Length > 0)
                {
                    var latest = got.OrderByDescending(f => File.GetLastWriteTimeUtc(f)).First();
                    File.Move(latest, pdfPath);
                }
                if (!File.Exists(pdfPath))
                {
                    res.Reason = res.Box == null ? "单会话未识别到图框/未生成 PDF" : "未生成 PDF（工作目录=" + workDir + "）";
                    return res;
                }
                // v4.19：质检档=关（0）时 5KB 空文件闸门一并关闭（用户要求）
                if (qualityLevel > 0 && new FileInfo(pdfPath).Length < 5000)
                {
                    try { File.Delete(pdfPath); } catch { }
                    res.Reason = "PDF 内容为空";
                    return res;
                }
                res.Ok = true;
                return res;
            }
            catch (OperationCanceledException)
            {
                try { if (File.Exists(pdfPath)) File.Delete(pdfPath); } catch { }
                throw;   // 用户停止 / 单张超时：上抛给调用方按取消或超时处理
            }
            catch (Exception ex)
            {
                try { if (File.Exists(pdfPath)) File.Delete(pdfPath); } catch { }
                res.Reason = ex.Message;
                return res;
            }
        }

        /// <summary>生成 .scr：加载两版识别 lsp + 本文件 lsp，然后一次 pd-try 完成全部步骤。</summary>
        internal static string BuildScript(string outTxt, string plotter, string ctb, double marginMm,
                                           string blockFlag, string extraBlocks, bool lineweights, bool company)
        {
            string Fmt(double v) => v.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture);
            string Q(string path) => "\"" + path.Replace("\\", "/") + "\"";
            var lines = new List<string>
            {
                "FILEDIA", "0",
                ";v419=单会话出图(识别+选纸+entmod+EXPORT)",
                ";plotter=" + plotter,
                ";ctb=" + ctb,
                ";margin=" + Fmt(marginMm),
                ";company=" + (company ? "1" : "0"),
                ";ver=plotdirect-v419",
                "(load " + Q(LspPath("extframe_company.lsp")) + ")",
                "(load " + Q(LspPath("extframe.lsp")) + ")",
                "(load " + Q(LspPath("plotdirect.lsp")) + ")",
                "(pd-try " + Q(outTxt) + " " + Fmt(marginMm) + " \"" + plotter + "\" \"" + ctb + "\" \""
                    + blockFlag + "\" \"" + extraBlocks + "\" " + (lineweights ? "1" : "0") + " " + (company ? "1" : "0") + ")",
                "(princ)",
                "QUIT",
                "Y",     // 放弃修改：绝不让工具写回源图纸（同 PlotSession）
            };
            return string.Join("\n", lines) + "\n";
        }

        /// <summary>lsp 定位：优先 exe 所在目录（发布目录），再退源码目录（自测直接跑 bin 时）。</summary>
        internal static string LspPath(string name)
        {
            string asm = Path.GetDirectoryName(typeof(MergedPlotSession).Assembly.Location) ?? "";
            string p = Path.Combine(asm, name);
            if (File.Exists(p)) return p;
            string env = Environment.GetEnvironmentVariable("DWGTOPDF_LSP_DIR");
            if (!string.IsNullOrEmpty(env))
            {
                p = Path.Combine(env, name);
                if (File.Exists(p)) return p;
            }
            return p;
        }

        /// <summary>运行会话：捕获 stdout（含 PDFDIRECT 标记）+ 写日志 + 取消/超时。</summary>
        private string RunSession(string dwg, string scr, string workDir, string logPath, Func<bool> isCancelled)
        {
            int timeoutMs = PlotSession.TimeoutFor(dwg);   // 与两段式同一口径（180s + 20s/MB，上限 600s）
            var psi = new ProcessStartInfo(_accoreConsole, " /i \"" + dwg + "\" /s \"" + scr + "\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = workDir,
            };
            var sb = new StringBuilder();
            using (var p = Process.Start(psi))
            {
                if (p == null) throw new InvalidOperationException("启动 accoreconsole 失败");
                ComStarter.RegisterAccore(p.Id);
                using (var log = new StreamWriter(logPath, false, Gb2312))
                {
                    p.OutputDataReceived += (s, e) =>
                    {
                        if (e.Data == null) return;
                        try { lock (sb) { sb.AppendLine(e.Data); } } catch { }
                        try { log.WriteLine(e.Data); } catch { }
                    };
                    p.ErrorDataReceived += (s, e) =>
                    {
                        if (e.Data == null) return;
                        try { log.WriteLine("[ERR] " + e.Data); } catch { }
                    };
                    p.BeginOutputReadLine();
                    p.BeginErrorReadLine();
                    int waitedMs = 0;
                    while (!p.WaitForExit(200))
                    {
                        waitedMs += 200;
                        if (isCancelled != null && isCancelled())
                        {
                            try { p.Kill(); } catch { }
                            throw new OperationCanceledException("已停止");
                        }
                        if (waitedMs >= timeoutMs)
                        {
                            try { p.Kill(); } catch { }
                            throw new TimeoutException("单会话超时(>/" + (timeoutMs / 1000) + "s)，日志=" + logPath);
                        }
                    }
                }
                lock (sb) { return sb.ToString(); }
            }
        }
    }
}
