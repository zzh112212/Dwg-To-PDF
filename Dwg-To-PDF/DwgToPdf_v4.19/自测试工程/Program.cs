using System;
using System.Collections.Generic;

namespace DwgToPdf.SelfTest
{
    public static class Assertion
    {
        public static int Failures;
        public static void True(bool cond, string name, string detail = "")
        {
            if (cond) Console.WriteLine("[PASS] " + name);
            else { Failures++; Console.WriteLine("[FAIL] " + name + (detail.Length > 0 ? " :: " + detail : "")); }
        }
        public static void Near(double a, double b, double tol, string name)
        { True(Math.Abs(a - b) <= tol, name + " (" + a + " vs " + b + ")"); }
        public static bool Passed() => Failures == 0;
        public static int ExitCode() => Failures == 0 ? 0 : 1;
    }

    public static class Program
    {
        /// <summary>
        /// v4.16（2026-10-07，用户批准）：校验「引擎新鲜度」，把"SelfTest 没重编 ⇒ 回归假绿"变成显式失败。
        ///
        /// 为什么需要：<c>SelfTest.csproj</c> 用 <c>&lt;Compile Include="..\源码工程\*.cs"&gt;</c>
        /// **直接引用引擎源码**，所以 <c>SelfTest.exe</c> 是一份**独立的编译产物**（内含引擎源码副本），
        /// 而**不是**引用主工程 exe。于是：
        ///   改了 ConverterEngine*.cs → 只编了主工程、没编 SelfTest ⇒ SelfTest 里仍是**旧引擎**，
        ///   但断言会**全部通过** —— 这比"失败"危险得多（假绿）。
        /// 判定规则：主工程 exe 的最后写入时间**晚于** SelfTest.exe ⇒ SelfTest 装的是旧引擎 ⇒ FAIL。
        /// 反之（SelfTest 更新，或本来就只编了 SelfTest）⇒ PASS。
        /// 找不到主工程 exe ⇒ 跳过，不判失败。
        ///
        /// 修复办法：<c>dotnet build 自测试工程\SelfTest.csproj -c Release</c>
        /// </summary>
        private static void CheckEngineFreshness()
        {
            try
            {
                string selfDir = AppDomain.CurrentDomain.BaseDirectory;
                string selfExe = System.IO.Path.Combine(selfDir, "SelfTest.exe");
                // 向上寻找同时含"源码工程"的目录：不把层级写死，目录结构调整后不会静默失效
                System.IO.DirectoryInfo root = new System.IO.DirectoryInfo(selfDir);
                while (root != null && !System.IO.Directory.Exists(System.IO.Path.Combine(root.FullName, "源码工程")))
                    root = root.Parent;
                if (root == null) { Console.WriteLine("[跳过] 找不到源码工程目录，无法校验引擎新鲜度"); return; }
                string mainExe = System.IO.Path.Combine(root.FullName, "源码工程", "bin", "Release", "net48", "DwgToPdf.exe");
                if (!System.IO.File.Exists(mainExe))
                { Console.WriteLine("[跳过] 未找到主工程 exe（DwgToPdf.exe），无法校验引擎新鲜度"); return; }
                DateTime tSelf = System.IO.File.GetLastWriteTime(selfExe);
                DateTime tMain = System.IO.File.GetLastWriteTime(mainExe);
                Assertion.True(tMain <= tSelf,
                    "引擎新鲜度：SelfTest 不早于主工程 exe（否则回归跑的是旧引擎 = 假绿）",
                    "SelfTest=" + tSelf.ToString("yyyy-MM-dd HH:mm:ss")
                    + "  DwgToPdf.exe=" + tMain.ToString("yyyy-MM-dd HH:mm:ss")
                    + "  → 请重新编译：dotnet build 自测试工程\\SelfTest.csproj -c Release");
            }
            catch (Exception ex) { Console.WriteLine("[跳过] 引擎新鲜度检查异常：" + ex.Message); }
        }

        public static int Main(string[] args)
        {
            // v4.16：任何分支跑之前先校验引擎新鲜度（秒级、只读文件系统）。
            // 放在最前面是有意的 —— 假绿必须**在第一行**就暴露，而不是等跑完 40 张才发现。
            CheckEngineFreshness();
            if (args.Length > 0 && args[0] == "--selfcheck") { RunSelfCheck(); return Assertion.ExitCode(); }
            if (args.Length > 0 && args[0] == "--probe-raster-media") { var t = new System.Threading.Thread(RunProbeRasterMedia); t.SetApartmentState(System.Threading.ApartmentState.STA); t.Start(); t.Join(); return Assertion.ExitCode(); }
            if (args.Length > 0 && args[0] == "--extract-smoke")
            {
                RunExtractSmoke();
                return Assertion.ExitCode();
            }
            if (args.Length > 0 && args[0] == "--plot-smoke")
            {
                RunPlotSmoke();
                return Assertion.ExitCode();
            }
            if (args.Length > 0 && args[0] == "--e2e") { RunE2E(); return Assertion.ExitCode(); }
            // v4.15：秒级单元断言（纯函数，不启动 AutoCAD）——日常改动先用它回归，再跑 E2E
            if (args.Length > 0 && args[0] == "--unit") { RunUnit(); return Assertion.ExitCode(); }
            if (args.Length > 0 && args[0] == "--fallback") { RunFallback(); return Assertion.ExitCode(); }
            // v4.19 修订十：COM 自愈实机探针（含注册表现状 + 失败后自动修复全过程，输出可直接贴给同事）
            if (args.Length > 0 && args[0] == "--com-repair") { RunComRepairProbe(); return Assertion.ExitCode(); }
            // v4.19 修订十一：COM 通道「着色打印置0」内联验证（SECURELOAD=1 时不得卡在安全加载对话框）
            // 必须在 STA 线程跑：OleMsgFilter 只在 STA + 消息泵下生效，否则 acad 忙时直接抛
            // RPC_E_SERVERCALL_RETRYLATER（0x8001010A），会误判成"内联失败"。
            if (args.Length > 1 && args[0] == "--com-shade")
            {
                var th = new System.Threading.Thread(new System.Threading.ThreadStart(delegate { RunComShadeProbe(args[1]); }));
                th.SetApartmentState(System.Threading.ApartmentState.STA);
                th.Start();
                th.Join();
                return Assertion.ExitCode();
            }
            if (args.Length > 1 && args[0] == "--e2e-custom") { RunE2E(args[1]); return Assertion.ExitCode(); }
            // v4.19 修订十二：设置窗口截图探针（确认新增的「脚本加载」第 7 行未被压扁/截断）
            if (args.Length > 1 && args[0] == "--ui-shot")
            {
                int shotMode = 0;
                if (args.Length > 2 && int.TryParse(args[2], out int sm) && sm >= 0 && sm <= 2) shotMode = sm;
                var thUi = new System.Threading.Thread(new System.Threading.ThreadStart(delegate { RunUiShot(args[1], shotMode); }));
                thUi.SetApartmentState(System.Threading.ApartmentState.STA);
                thUi.Start();
                thUi.Join();
                return Assertion.ExitCode();
            }
            if (args.Length > 2 && args[0] == "--dir") { RunDirE2E(args[1], args[2]); return Assertion.ExitCode(); }
            if (args.Length > 2 && args[0] == "--dirc") { RunDirE2E(args[1], args[2], company: true); return Assertion.ExitCode(); }
            if (args.Length > 2 && args[0] == "--dirf") { RunDirE2E(args[1], args[2], flat: true); return Assertion.ExitCode(); }
            // v4.8.1：--dirb = 公司版 + 识别块图框（验证看板/块图框图纸的失败回收率）
            if (args.Length > 2 && args[0] == "--dirb") { RunDirE2E(args[1], args[2], company: true, blockFrame: true); return Assertion.ExitCode(); }
            // v4.17 修订三：--dirp = 固定“本轮开始时刻”连跑两轮，验证同名追加 -2 后缀（绝不与已有批合并）
            if (args.Length > 2 && args[0] == "--dirp") { RunDirPinned(args[1], args[2]); return Assertion.ExitCode(); }
            // v4.17 修订三：--dirs = “第一批已成功 + 新增图纸”两轮验证（用 PDF 修改时间显式证明旧图没被重打）
            if (args.Length > 2 && args[0] == "--dirs") { RunDirSkip(args[1], args[2]); return Assertion.ExitCode(); }
            if (args.Length > 0 && args[0] == "--sync") { TestSmartConcurrency(); return Assertion.ExitCode(); }
            if (args.Length > 0 && args[0] == "--dc") { RunDcSmoke(); return Assertion.ExitCode(); }
            // ---- Task 9: 验收分支（LISP vs COM 图框对比 / PDF 质量审查 / 27 张基准计时） ----
            if (args.Length > 0 && args[0] == "--compare-frames")
            {
                // COM 调用必须在 STA 线程；可选第二参数限制张数（冒烟用小样本，缺省=全量）
                int limit = 0;
                if (args.Length > 1 && int.TryParse(args[1], out int n)) limit = n;
                int lim = limit;
                var t = new System.Threading.Thread(() => RunCompareFrames(lim));
                t.SetApartmentState(System.Threading.ApartmentState.STA);
                t.Start(); t.Join();
                return Assertion.ExitCode();
            }
            if (args.Length > 1 && args[0] == "--qa") { RunQa(args[1]); return Assertion.ExitCode(); }
            if (args.Length > 1 && args[0] == "--bench")
            {
                int workers = args.Length > 2 ? int.Parse(args[2]) : 4;
                RunBench(args[1], workers);
                return Assertion.ExitCode();
            }
            if (args.Length > 0 && args[0] == "--e2e-cancel")
            {
                int delay = args.Length > 1 ? int.Parse(args[1]) : 8000;
                RunE2ECancel(delay);
                return Assertion.ExitCode();
            }
            // ---- Task 10: 公司版冒烟（真实 accoreconsole 集成测试，需数分钟） ----
            if (args.Length > 0 && args[0] == "--company-smoke") { RunCompanySmoke(); return Assertion.ExitCode(); }
            if (args.Length > 0 && args[0] == "--e2e-company") { RunE2ECompany(); return Assertion.ExitCode(); }
            if (args.Length > 0 && args[0] == "--gen-library") { RunGenLibrary(); return Assertion.ExitCode(); }
            // v3.6：边距对比自测（--margin-compare <src> <m1> <m2> [outDir]）。同一张图用两个边距值跑两次，
            // 验证 PrintOptions.EdgeMarginMm 是否真影响 PDF 输出。用于排查"边距功能似乎没有作用"。
            if (args.Length > 3 && args[0] == "--margin-compare") { RunMarginCompare(args[1], double.Parse(args[2]), double.Parse(args[3]), args.Length > 4 ? args[4] : null); return Assertion.ExitCode(); }
            TestPageSpec();
            TestFrameCache();
            TestLocator();
            TestExtractScript();
            TestPlotScript();
            TestPrintQuality();
            // v4.19：质检三档 / rev4 迁移 / 全局缓存 / 单会话脚本
            TestV419();
            TestFrameTemplateLibrary();
            TestConvertProfile();
            TestSmartConcurrency();
            TestPdfFolderTemplate();
            TestFilterTodoFiles();
            if (!Assertion.Passed()) return Assertion.ExitCode();
            Console.WriteLine("ALL TESTS PASSED.");
            return Assertion.ExitCode();
        }

        private static void TestPageSpec()
        {
            // Case 1: PISCES 靠背悬簧 1783.5 x 1261.5, 边距 5mm → 4A0 全出血、横放(90)
            var r = DwgToPdf.Batch.PageSpec.Resolve(1783.5, 1261.5, 5.0);
            Assertion.True(r.Media == "ISO_full_bleed_4A0_(1682.00_x_2378.00_MM)", "PageSpec PISCES media 4A0", r.Media);
            Assertion.True(r.Rotation == DwgToPdf.Batch.PageSpec.AcDegrees90, "PageSpec PISCES rotation 90");
            // v4.4 修正断言：v3.8 方案 G 后 s 分母为出图窗口(frame+2M)，非旧版 frame
            // （原断言 min((纸-2M)/框, …) 为 v3.8 前语义，v3.8/v4.3 未同步，遗留 3 条 FAIL）
            double expectedScalePisces = Math.Min((2378.0 - 10.0) / (1783.5 + 10.0), (1681.0 - 10.0) / (1261.5 + 10.0));
            Assertion.Near(r.Scale, expectedScalePisces, 1e-9, "PageSpec PISCES scale");
            Assertion.Near(r.PaperLong, 2378.0, 1e-9, "PageSpec PISCES paperLong 2378");
            Assertion.Near(r.PaperShort, 1681.0, 1e-9, "PageSpec PISCES paperShort 1681");

            // Case 2: 贴边 margin=0, 594 x 420 → A2 全出血
            var t = DwgToPdf.Batch.PageSpec.Resolve(594.0, 420.0, 0.0);
            Assertion.True(t.Media == "ISO_full_bleed_A2_(420.00_x_594.00_MM)", "PageSpec tight A2", t.Media);
            double expectedScaleTight = Math.Min(594.0 / 594.0, 420.0 / 420.0);
            Assertion.Near(t.Scale, expectedScaleTight, 1e-9, "PageSpec tight scale");
            Assertion.True(t.Rotation == DwgToPdf.Batch.PageSpec.AcDegrees90, "PageSpec tight A2 rotation 90");

            // Case 3: 纵向图 594 x 1189 (高>宽) → 旋转 0, A0 全出血
            var p = DwgToPdf.Batch.PageSpec.Resolve(594.0, 1189.0, 0.0);
            Assertion.True(p.Media == "ISO_full_bleed_A0_(841.00_x_1189.00_MM)", "PageSpec portrait A0", p.Media);
            Assertion.True(p.Rotation == DwgToPdf.Batch.PageSpec.AcDegrees0, "PageSpec portrait rotation 0");
            Assertion.Near(p.PaperLong, 1189.0, 1e-9, "PageSpec portrait paperLong 1189");

            // Case 4 (v4.16, 2026-10-07 用户反馈"PISCES 2A0 图纸打印发浅"):
            // 图框 1692 x 1199（比 2A0 的 1682x1189 只大 10mm），边距 10mm。
            // v4.15 严格比较 frame+2M 与纸型 → 被顶到 4A0，内容缩到约 1/1.41，
            // 按页缩放打印时线宽相对纸面宽度减半 = "发浅"；用户手动打印参照是 2A0 1:1。
            // v4.16 加 2% 选纸容差 → 应选 2A0，并把内容按 s 缩到刚好留 >=10mm 余量。
            var q = DwgToPdf.Batch.PageSpec.Resolve(1692.0, 1199.0, 10.0);
            Assertion.True(q.Media == "ISO_full_bleed_2A0_(1189.00_x_1682.00_MM)",
                "PageSpec v4.16 轻微超纸用 2A0 (不再跳 4A0)", q.Media);
            Assertion.True(q.Rotation == DwgToPdf.Batch.PageSpec.AcDegrees90, "PageSpec v4.16 rotation 90");
            double expectedScaleTol = Math.Min((1682.0 - 20.0) / (1692.0 + 20.0),
                                               (1189.0 - 20.0) / (1199.0 + 20.0));
            Assertion.Near(q.Scale, expectedScaleTol, 1e-9, "PageSpec v4.16 scale");
            // 内容必须真的放得下：窗口×s <= 纸-2M，两个方向都成立
            Assertion.True((1692.0 + 20.0) * q.Scale <= 1682.0 - 20.0 + 1e-9, "PageSpec v4.16 内容进得了纸长");
            Assertion.True((1199.0 + 20.0) * q.Scale <= 1189.0 - 20.0 + 1e-9, "PageSpec v4.16 内容进得了纸短");
            // 缩放必须非常接近 1:1（容差只允许缩一点点，不能明显改变图纸比例）
            Assertion.True(q.Scale > 0.95 && q.Scale <= 1.0, "PageSpec v4.16 缩放接近 1:1", q.Scale.ToString("0.####"));

            // Case 5 (v4.16 回归护栏): 明显超纸（>容差）时仍走 4A0 兜底，不得改变
            var big = DwgToPdf.Batch.PageSpec.Resolve(2000.0, 1400.0, 10.0);
            Assertion.True(big.Media == "ISO_full_bleed_4A0_(1682.00_x_2378.00_MM)",
                "PageSpec v4.16 明显超纸仍 4A0", big.Media);

            // Case 6 (v4.17 修复): 图框超出全部纸型（连 4A0 都放不下）→ 必须兜底到最大纸型 4A0。
            // 原实现 idx 初始为 0，循环不命中时保持 0 = **A4** —— 把大图压到 A4 出图，
            // 内容被裁/缺块（正是用户反馈的问题图纸症状）；且 `if (idx >= PaperLongMm.Length)`
            // 因 idx 恒 < Length 而永不成立（死代码，兜底从未生效）。
            var huge = DwgToPdf.Batch.PageSpec.Resolve(2600.0, 1900.0, 10.0);
            Assertion.True(huge.Media == "ISO_full_bleed_4A0_(1682.00_x_2378.00_MM)",
                "PageSpec v4.17 超出全部纸型兜底 4A0（不再压成 A4）", huge.Media);
            Assertion.Near(huge.PaperLong, 2378.0, 1e-9, "PageSpec v4.17 huge paperLong 2378");
            Assertion.Near(huge.PaperShort, 1681.0, 1e-9, "PageSpec v4.17 huge paperShort 1681");
            // 内容必须缩得进 4A0（长/短边两个方向都放得下）
            Assertion.True((2600.0 + 20.0) * huge.Scale <= 2378.0 - 20.0 + 1e-9, "PageSpec v4.17 huge 内容进得了纸长");
            Assertion.True((1900.0 + 20.0) * huge.Scale <= 1681.0 - 20.0 + 1e-9, "PageSpec v4.17 huge 内容进得了纸短");
        }

        private static void TestFrameCache()
        {
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "st_fc_" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(dir);

            string fake = System.IO.Path.Combine(dir, "a.dwg");
            System.IO.File.WriteAllText(fake, "0123456789");
            var fi = new System.IO.FileInfo(fake);
            var e = new DwgToPdf.Batch.FrameCache.Entry
            {
                Path = fake, Length = fi.Length, MtimeUtc = fi.LastWriteTimeUtc.Ticks,
                MinX = 0.25, MinY = 1.5, MaxX = 100.0, MaxY = 200.0, Source = "图层0"
            };

            // 命中
            Assertion.True(DwgToPdf.Batch.FrameCache.TryGet(fake, out var hit) == false, "cache miss first time");
            // 写入→再读命中
            DwgToPdf.Batch.FrameCache.Save(dir, new System.Collections.Generic.List<DwgToPdf.Batch.FrameCache.Entry> { e });
            Assertion.True(DwgToPdf.Batch.FrameCache.TryGet(fake, out var hit2) && hit2 != null, "cache hit after save");
            Assertion.Near(hit2.MinX, 0.25, 1e-12, "cache minx"); Assertion.Near(hit2.MinY, 1.5, 1e-12, "cache miny");
            Assertion.Near(hit2.MaxX, 100.0, 1e-12, "cache maxx"); Assertion.Near(hit2.MaxY, 200.0, 1e-12, "cache maxy");
            Assertion.True(hit2.Source == "图层0", "cache source");

            // 文件改动 → 失效
            System.Threading.Thread.Sleep(20);
            System.IO.File.WriteAllText(fake, "0123456789X");
            Assertion.True(DwgToPdf.Batch.FrameCache.TryGet(fake, out var hit3) == false, "cache invalidated by size change");

            // 版本不符 → 失效
            string cacheJson = DwgToPdf.Batch.FrameCache.CachePath(dir);
            string raw = System.IO.File.ReadAllText(cacheJson);
            string modified = raw.Replace("\"version\":1", "\"version\":999");
            System.IO.File.WriteAllText(cacheJson, modified);
            Assertion.True(DwgToPdf.Batch.FrameCache.TryGet(fake, out var hit4) == false, "cache invalidated by version mismatch");

            // 缓存文件损坏 → 未命中（静默容错）
            System.IO.File.WriteAllText(cacheJson, "###corrupted-garbage###");
            Assertion.True(DwgToPdf.Batch.FrameCache.TryGet(fake, out var hit5) == false, "cache corrupted returns miss");

            try { System.IO.Directory.Delete(dir, true); } catch { }
        }

        private static void TestLocator()
        {
            string exe = DwgToPdf.Batch.CoreConsoleLocator.FindAccoreConsole();
            // 本机已核实: D:\AutoCAD2026\AutoCAD 2026\accoreconsole.exe
            Assertion.True(!string.IsNullOrEmpty(exe) && System.IO.File.Exists(exe), "locator finds accoreconsole.exe", exe);
            Assertion.True(!string.IsNullOrEmpty(exe) &&
                System.IO.Path.GetFileName(exe).Equals("accoreconsole.exe", StringComparison.OrdinalIgnoreCase), "locator filename", exe);
            // 负向：构造非法目录应返回 null（不抛异常）
            string bad = DwgToPdf.Batch.CoreConsoleLocator.FindInDir("Z:\\no_such_dir_xyz");
            Assertion.True(bad == null, "locator null on missing dir");
            // 正向：临时目录放一个假 accoreconsole.exe 应命中完整路径
            string tmpDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "st_loc_" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(tmpDir);
            string fakeExe = System.IO.Path.Combine(tmpDir, "accoreconsole.exe");
            System.IO.File.WriteAllText(fakeExe, "x");
            string hit = DwgToPdf.Batch.CoreConsoleLocator.FindInDir(tmpDir);
            Assertion.True(string.Equals(hit, fakeExe, StringComparison.OrdinalIgnoreCase), "locator FindInDir hit", hit);
            try { System.IO.Directory.Delete(tmpDir, true); } catch { }
        }

        private static void TestExtractScript()
        {
            string tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "st_lsp_" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(tmp);
            string outTxt = System.IO.Path.Combine(tmp, "x.out");
            // 正常行（accoreconsole 输出为 ANSI/GB2312，故按 936 编码写入模拟真实输出）
            System.IO.File.WriteAllText(outTxt, "0.0 1.0 100.0 200.0|图层0|auto\n", System.Text.Encoding.GetEncoding(936));
            var b = DwgToPdf.Batch.FrameExtractor.ParseResult(outTxt, "a.dwg");
            Assertion.True(b != null, "lsp parse ok");
            Assertion.Near(b.MinX, 0.0, 1e-9, "lsp minx"); Assertion.Near(b.MaxY, 200.0, 1e-9, "lsp maxy");
            Assertion.True(b.Layer == "图层0" && b.Source == "auto", "lsp layer/source");
            // 负坐标 minx=-1 不应被误判为哨兵（与哨兵行以 "-1|" 开头区分）
            System.IO.File.WriteAllText(outTxt, "-1.000000 0.000000 100.000000 200.000000|图层0|auto\n", System.Text.Encoding.GetEncoding(936));
            var bn = DwgToPdf.Batch.FrameExtractor.ParseResult(outTxt, "a.dwg");
            Assertion.True(bn != null && Math.Abs(bn.MinX - (-1.0)) < 1e-9, "lsp negative minx not sentinel");
            // 哨兵/格式错 → null
            System.IO.File.WriteAllText(outTxt, "-1|ERR|no-ent\n");
            Assertion.True(DwgToPdf.Batch.FrameExtractor.ParseResult(outTxt, "a.dwg") == null, "lsp sentinel null");
            System.IO.File.WriteAllText(outTxt, "garbage");
            Assertion.True(DwgToPdf.Batch.FrameExtractor.ParseResult(outTxt, "a.dwg") == null, "lsp garbage null");
            System.IO.File.Delete(outTxt);
            Assertion.True(DwgToPdf.Batch.FrameExtractor.ParseResult(outTxt, "a.dwg") == null, "lsp missing null");
            try { System.IO.Directory.Delete(tmp, true); } catch { }
        }

        private static void TestPlotScript()
        {
            var frame = new DwgToPdf.Batch.FrameBox { MinX = 0, MinY = 0, MaxX = 1783.5, MaxY = 1261.5, Layer = "图层0", Source = "auto" };
            string scr = DwgToPdf.Batch.PlotSession.BuildScript(
                @"D:\a.dwg", @"D:\o\a.pdf", frame, "DWG To PDF.pc3",
                "ISO_full_bleed_4A0_(1682.00_x_2378.00_MM)", true, "monochrome.ctb", 5.0, @"D:\t");
            // 最终方案 = -EXPORT PDF + W 窗口（accoreconsole 下 -PLOT 不产出 PDF，Task 1 校准实测）。
            // plotter/media/ctb/方向以 ';' 注释行记录于脚本头部（AutoCAD 脚本注释，accoreconsole 忽略）。
            Assertion.True(scr.Contains("-EXPORT"), "plot script cmd");
            Assertion.True(scr.Contains("DWG To PDF.pc3"), "plot script plotter");
            Assertion.True(scr.Contains("ISO_full_bleed_4A0_(1682.00_x_2378.00_MM)"), "plot script media");
            Assertion.True(scr.Contains("monochrome.ctb"), "plot script ctb");
            Assertion.True(scr.Contains("QUIT"), "plot script quit");
            Assertion.True(scr.Contains(";orientation=L"), "plot script orientation landscape");
            Assertion.True(scr.Contains("FILEDIA") && scr.Contains("BACKGROUNDPLOT"), "plot script sysvars");
            Assertion.True(scr.Contains("\nW\n"), "plot script window region");
            // v4.4 修正断言：v3.8 方案 G 后窗口=图框每边直接外扩 marginMm（delta=M=5），
            // 非旧版 delta=margin/s（原期望 -3.774686 为 v3.8 前语义，遗留 FAIL）
            Assertion.True(scr.Contains("-5,-5"), "plot script window ll", scr);
            Assertion.True(scr.Contains("1788.5,1266.5"), "plot script window ur", scr);
        }

        private static void RunExtractSmoke()
        {
            string exe = DwgToPdf.Batch.CoreConsoleLocator.FindAccoreConsole();
            Assertion.True(exe != null, "accoreconsole located");
            if (exe == null) return;
            var files = new List<string>()
            {
                @"E:\Dwg To Pdf 工具\测试文件输入\PISCES按摩总成图纸 - 0826\PISCES_7633638-AB_LB600APIA1_靠背悬簧总成_临时图纸_20260814.dwg",
                @"E:\Dwg To Pdf 工具\测试文件输入\PISCES按摩总成图纸 - 0826\PISCES_7633639-AB_LB001APIA2_主驾按摩腰托总成_临时图纸_20260814.dwg",
                @"E:\Dwg To Pdf 工具\测试文件输入\PISCES按摩总成图纸 - 0826\PISCES_7633640-AB_LB003APIA2_主驾4W腰托总成_临时图纸_20260814.dwg",
            };
            string tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "st_ex_" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(tmp);
            var ex2 = new DwgToPdf.Batch.FrameExtractor(exe);
            var r = ex2.RunExtract(files, tmp, (f, ok) => Console.WriteLine("  [extract] " + System.IO.Path.GetFileName(f) + " -> " + (ok ? "ok" : "FAIL")));
            // PISCES 每张图已知图框（v2.3.1 权威 COM 实测）：
            // 7633638 = 1783.5 x 1261.5；7633639/7633640 = 1682 x 1189（±0.1）
            var expect = new Dictionary<string, double[]>(StringComparer.OrdinalIgnoreCase)
            {
                [files[0]] = new[] { 1783.5, 1261.5 },
                [files[1]] = new[] { 1682.0, 1189.0 },
                [files[2]] = new[] { 1682.0, 1189.0 },
            };
            foreach (var f in files)
            {
                Assertion.True(r.ContainsKey(f), "extract result for " + System.IO.Path.GetFileName(f));
                if (r.TryGetValue(f, out var b))
                {
                    double[] e = expect[f];
                    Assertion.Near(b.Width, e[0], 0.1, "PISCES frame width " + System.IO.Path.GetFileName(f));
                    Assertion.Near(b.Height, e[1], 0.1, "PISCES frame height " + System.IO.Path.GetFileName(f));
                    Assertion.True(b.Source == "legacy" || b.Source == "auto", "source tag " + System.IO.Path.GetFileName(f), b.Source);
                }
            }
            try { System.IO.Directory.Delete(tmp, true); } catch { }
        }

        private static void RunPlotSmoke()
        {
            string exe = DwgToPdf.Batch.CoreConsoleLocator.FindAccoreConsole();
            Assertion.True(exe != null, "accoreconsole located");
            if (exe == null) return;
            var files = new List<string>()
            {
                @"E:\Dwg To Pdf 工具\测试文件输入\PISCES按摩总成图纸 - 0826\PISCES_7633638-AB_LB600APIA1_靠背悬簧总成_临时图纸_20260814.dwg",
                @"E:\Dwg To Pdf 工具\测试文件输入\PISCES按摩总成图纸 - 0826\PISCES_7633639-AB_LB001APIA2_主驾按摩腰托总成_临时图纸_20260814.dwg",
                @"E:\Dwg To Pdf 工具\测试文件输入\PISCES按摩总成图纸 - 0826\PISCES_7633640-AB_LB003APIA2_主驾4W腰托总成_临时图纸_20260814.dwg",
            };
            string tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "st_pl_" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(tmp);
            string outDir = System.IO.Path.Combine(tmp, "pdf"); System.IO.Directory.CreateDirectory(outDir);
            var ex2 = new DwgToPdf.Batch.FrameExtractor(exe);
            var r = ex2.RunExtract(files, tmp, null);
            var pl = new DwgToPdf.Batch.PlotSession(exe);
            int ok = 0;
            foreach (var f in files)
            {
                if (!r.TryGetValue(f, out var box)) { Console.WriteLine("  [plot] no frame for " + System.IO.Path.GetFileName(f)); continue; }
                var ps = DwgToPdf.Batch.PageSpec.Resolve(box.Width, box.Height, 5.0);
                string pdf = System.IO.Path.Combine(outDir, System.IO.Path.GetFileNameWithoutExtension(f) + ".pdf");
                bool okF = pl.Plot(f, pdf, box, "DWG To PDF.pc3", ps.Media, box.Width >= box.Height, "monochrome.ctb", 5.0, tmp, out string why);
                Console.WriteLine("  [plot] " + System.IO.Path.GetFileName(f) + " -> " + (okF ? "ok " + new System.IO.FileInfo(pdf).Length + "B" : "FAIL " + why));
                if (okF) ok++;
            }
            Assertion.True(ok == 3, "plot smoke 3/3 ok, got " + ok);
            if (ok < 3) Console.WriteLine("  [plot] 保留排查目录: " + tmp);
            else { try { System.IO.Directory.Delete(tmp, true); } catch { } }
        }

        // ---- Task 8: 全流程自测（e2e）+ 兜底演练 ----

        private static void RunE2E(string outDir = null)
        {
            string exe = DwgToPdf.Batch.CoreConsoleLocator.FindAccoreConsole();
            Assertion.True(exe != null, "accoreconsole located");
            if (exe == null) return;
            string tmp = outDir ?? System.IO.Path.Combine(System.IO.Path.GetTempPath(), "st_e2e_" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(tmp);
            var files = new List<string>()
            {
                @"E:\Dwg To Pdf 工具\测试文件输入\PISCES按摩总成图纸 - 0826\PISCES_7633638-AB_LB600APIA1_靠背悬簧总成_临时图纸_20260814.dwg",
                @"E:\Dwg To Pdf 工具\测试文件输入\PISCES按摩总成图纸 - 0826\PISCES_7633639-AB_LB001APIA2_主驾按摩腰托总成_临时图纸_20260814.dwg",
                @"E:\Dwg To Pdf 工具\测试文件输入\PISCES按摩总成图纸 - 0826\PISCES_7633640-AB_LB003APIA2_主驾4W腰托总成_临时图纸_20260814.dwg",
            };
            var engine = new DwgToPdf.Batch.ConverterEngine();
            // v4.17 修订三：PDF 子文件夹名每轮按模板展开，不再预建固定名（预建反而逼出 "-2" 后缀）。
            string pdfFolder = null; // 运行后由 FindPdfFolder 动态定位
            var beforePdfs = new HashSet<string>(AllPdfsUnder(tmp), StringComparer.OrdinalIgnoreCase);
            // v4.17：转换后输出文件夹不再保留 logs\ 与 frame_cache.json（引擎自动清理）。
            // 自测需要读日志时显式指定 DWGTOPDF_LOG_DIR（默认日志不落盘，只镜像到界面）。
            string logDir = System.IO.Path.Combine(tmp, "_selftest_logs");
            System.Environment.SetEnvironmentVariable("DWGTOPDF_LOG_DIR", logDir);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var p = new System.Progress<DwgToPdf.Batch.ProgressUpdate>(u =>
            {
                if (!string.IsNullOrEmpty(u.Note)) Console.WriteLine("    [进度] " + u.Note);
            });
            engine.RunFiles(files, tmp, p, false, new DwgToPdf.Batch.PrintOptions { Mode = DwgToPdf.Batch.ColorMode.Monochrome, EdgeMarginMm = 5.0 });
            System.Environment.SetEnvironmentVariable("DWGTOPDF_LOG_DIR", null);
            sw.Stop();
            Console.WriteLine("E2E 用时: " + sw.Elapsed.TotalSeconds.ToString("0.0") + " 秒");
            int newPdfs = 0;
            pdfFolder = FindPdfFolder(tmp); // v4.17 修订三：动态定位本轮 PDF 子文件夹
            foreach (var f in System.IO.Directory.GetFiles(pdfFolder ?? tmp, "*.pdf", System.IO.SearchOption.AllDirectories))
                if (!beforePdfs.Contains(f)) newPdfs++;
            Assertion.True(newPdfs == 3, "e2e produced 3 pdfs, got " + newPdfs);
            // v4.17 新契约：转换完成后输出文件夹必须干净 —— 无 frame_cache.json、无 logs\ 目录
            Assertion.True(!System.IO.File.Exists(System.IO.Path.Combine(tmp, "frame_cache.json")),
                "v4.17 cleanup: frame_cache.json removed after run");
            Assertion.True(!System.IO.Directory.Exists(System.IO.Path.Combine(tmp, "logs")),
                "v4.17 cleanup: logs dir not created in output folder");
            // 日志读取（v4.17：日志经 DWGTOPDF_LOG_DIR 落到 tmp\_selftest_logs，不再落在输出文件夹）
            if (outDir != null)
            {
                string newest = null;
                DateTime newestT = DateTime.MinValue;
                if (System.IO.Directory.Exists(logDir))
                {
                    foreach (var f in System.IO.Directory.GetFiles(logDir, "DwgToPdf_*.log"))
                    {
                        var t = System.IO.File.GetLastWriteTimeUtc(f);
                        if (t > newestT) { newestT = t; newest = f; }
                    }
                }
                if (newest != null)
                {
                    string content = System.IO.File.ReadAllText(newest);
                    string[] lines = content.Split(new[] { "\r\n", "\n" }, StringSplitOptions.RemoveEmptyEntries);
                    Console.WriteLine("    [日志尾] " + (lines.Length > 0 ? lines[lines.Length - 1] : ""));
                }
            }
            if (outDir == null) { try { System.IO.Directory.Delete(tmp, true); } catch { } }
        }

        /// <summary>--dir &lt;输入目录&gt; &lt;输出目录&gt;：递归枚举输入目录下全部 *.dwg（排除 .bak / ~$ 临时文件），
        /// 走真实全流程转换（识别→页面设置→出图→COM 兜底）。断言：新增 PDF 数 == 输入 dwg 数且无失败文件，
        /// 打印失败清单便于排查。用于真实图纸集（如 557单品）的批量回归。</summary>
        /// <summary>--dir &lt;输入&gt; &lt;输出&gt;（--dirc 为公司版）：递归枚举 dwg 全流程转换并断言。
        /// v3.5：--dirc 用公司版模式跑真实图纸集，验证"公司版→通用版补识别→COM兜底"链路。
        /// v4.5：--dirf 用 FlatOutput=true 跑扁平输出模式，额外断言所有新 PDF 落在 PDF文件\ 根下。</summary>
        /// <param name="pinStart">v4.17 修订三：固定“本轮开始时刻”。用于 --dirp 端到端复现
        /// “同一秒内两次转换”→ 第二个批次自动落到 PDF-HH:mm:ss-2（用户明确要求的语义）。</param>
        private static void RunDirE2E(string inputDir, string outDir, bool company = false, bool flat = false, bool blockFrame = false, System.DateTime? pinStart = null)
        {
            if (!System.IO.Directory.Exists(inputDir))
            {
                Assertion.True(false, "dir input exists", inputDir);
                return;
            }
            var files = new List<string>();
            foreach (var f in System.IO.Directory.EnumerateFiles(inputDir, "*.dwg", System.IO.SearchOption.AllDirectories))
            {
                string name = System.IO.Path.GetFileName(f);
                if (name.StartsWith("~$") || name.EndsWith(".bak", StringComparison.OrdinalIgnoreCase)) continue;
                files.Add(f);
            }
            Console.WriteLine("输入 dwg 数量: " + files.Count + (company ? "（公司版模式）" : ""));
            Assertion.True(files.Count > 0, "dir found dwg files");
            System.IO.Directory.CreateDirectory(outDir);
            // v4.17 修订三：PDF 子文件夹名每轮按模板展开，不再预建固定名（预建反而逼出 "-2" 后缀）。
            string pdfFolder = null; // 运行后由 FindPdfFolder 动态定位
            var beforePdfs = new HashSet<string>(AllPdfsUnder(outDir), StringComparer.OrdinalIgnoreCase);
            var engine = new DwgToPdf.Batch.ConverterEngine();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var p = new System.Progress<DwgToPdf.Batch.ProgressUpdate>(u =>
            { if (!string.IsNullOrEmpty(u.Note) && u.Note.Length < 160) Console.WriteLine("    [进度] " + u.Note); });
            var opts = new DwgToPdf.Batch.PrintOptions { Mode = DwgToPdf.Batch.ColorMode.Monochrome, EdgeMarginMm = 5.0, FlatOutput = flat };
            // v4.17 修订三：--dirp 用固定开始时刻，使两轮转换解析出同一个目标文件夹名，从而触发追加 -2
            if (pinStart.HasValue) opts.RunStartedAt = pinStart;
            // v4.8.1：--dirb 时开启识别块图框
            if (blockFrame) opts.RecognizeBlockFrame = true;
            // v4.12：环境变量 DWGTOPDF_IGNORE_LIMITS=1 模拟"用户再次点击开始转换" →
            // 本轮忽略文件大小阈值与单张转换超时（用于验证退回文件可被直接补转）
            if (System.Environment.GetEnvironmentVariable("DWGTOPDF_IGNORE_LIMITS") == "1")
            {
                opts.IgnoreSizeTimeLimits = true;
                Console.WriteLine("本轮忽略文件大小与转换时间限制（模拟再次点击开始转换）");
            }
            // v4.12：环境变量 DWGTOPDF_TIMEOUT_SEC（秒）注入"单张转换超时"阈值，
            // 供端到端验证"超时中止并退回待处理"链路（同 DWGTOPDF_MAX_MB 风格）
            string toSecEnv = System.Environment.GetEnvironmentVariable("DWGTOPDF_TIMEOUT_SEC");
            if (!string.IsNullOrEmpty(toSecEnv) && int.TryParse(toSecEnv, out int toSec) && toSec > 0)
            {
                opts.ConvertTimeoutSeconds = toSec;
                Console.WriteLine("单张转换超时（环境变量注入）: " + toSec + " 秒");
            }
            // v4.8：环境变量 DWGTOPDF_MAX_MB（MB）注入大文件跳过阈值，供端到端验证"大文件跳过"链路
            string maxMbEnv = System.Environment.GetEnvironmentVariable("DWGTOPDF_MAX_MB");
            if (!string.IsNullOrEmpty(maxMbEnv) && long.TryParse(maxMbEnv, out long maxMb) && maxMb > 0)
            {
                opts.MaxDwgSizeBytes = maxMb * 1024 * 1024;
                Console.WriteLine("大文件跳过阈值（环境变量注入）: " + maxMb + " MB");
            }
            // v4.19 修订十二：环境变量 DWGTOPDF_LISP_MODE（0/1/2）注入"脚本加载方式"——
            // 与设置窗口的该项等价（MainForm 也是注入 PrintOptions.LispLoadMode），供端到端验证设置真的生效
            string lispModeEnv = System.Environment.GetEnvironmentVariable("DWGTOPDF_LISP_MODE");
            if (!string.IsNullOrEmpty(lispModeEnv) && int.TryParse(lispModeEnv, out int lispMode)
                && lispMode >= 0 && lispMode <= 2)
            {
                opts.LispLoadMode = lispMode;
                Console.WriteLine("脚本加载方式（环境变量注入，等价设置项）: "
                    + DwgToPdf.Batch.AppSettings.LispLoadModeName(lispMode));
            }
            // v4.19 修订十：环境变量 DWGTOPDF_TIGHT=1 → 贴边模式（M=0），强制走两段式 + COM 页面设置预处理，
            // 用于回归「COM 自愈」所在的 PageSetupPreprocessor 通道（正常路径不得被自愈改动带坏）
            bool tight = System.Environment.GetEnvironmentVariable("DWGTOPDF_TIGHT") == "1";
            if (tight)
            {
                opts.EdgeMarginMm = 0.0;
                Console.WriteLine("贴边模式（M=0）：走两段式 + COM 页面设置预处理");
            }
            if (company)
                engine.RunFiles(files, outDir, p, tight, opts, new DwgToPdf.Batch.ConvertProfile { Mode = DwgToPdf.Batch.ConvertMode.Company });
            else
                engine.RunFiles(files, outDir, p, tight, opts);
            sw.Stop();
            int newPdfs = 0;
            pdfFolder = FindPdfFolder(outDir); // v4.17 修订三：动态定位本轮 PDF 子文件夹
            foreach (var f in System.IO.Directory.GetFiles(pdfFolder ?? outDir, "*.pdf", System.IO.SearchOption.AllDirectories))
                if (!beforePdfs.Contains(f)) newPdfs++;
            // 失败清单：输入基名（去重名 "(n)" 后缀）未出现在产出 PDF 中即视为失败
            var pdfBases = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var pdf in System.IO.Directory.GetFiles(pdfFolder ?? outDir, "*.pdf", System.IO.SearchOption.AllDirectories))
            {
                if (beforePdfs.Contains(pdf)) continue;
                string b = System.IO.Path.GetFileNameWithoutExtension(pdf);
                int paren = b.IndexOf('(');
                if (paren > 0) b = b.Substring(0, paren).TrimEnd();
                pdfBases.Add(b);
            }
            var failed = new List<string>();
            foreach (var f in files)
            {
                string b = System.IO.Path.GetFileNameWithoutExtension(f);
                // v4.5：同名文件的 PDF 输出名为"子目录标识_基名"，以 "_基名" 结尾也算命中
                bool hit = pdfBases.Contains(b);
                if (!hit)
                {
                    foreach (var pb in pdfBases)
                        if (pb.EndsWith("_" + b, StringComparison.OrdinalIgnoreCase)) { hit = true; break; }
                }
                if (!hit) failed.Add(f);
            }
            Console.WriteLine("DIR-E2E 用时: " + sw.Elapsed.TotalSeconds.ToString("0.0") + " 秒");
            Console.WriteLine("DIR-E2E: 输入 " + files.Count + " 张, 新增 PDF " + newPdfs + " 张, 失败 " + failed.Count + " 张（输出结构: " + (flat ? "扁平" : "按原结构") + "）");
            foreach (var f in failed) Console.WriteLine("  [失败] " + f);
            // v4.18 修订三：DWGTOPDF_TIMEOUT_EXPECT=1 → 故意把超时阈值设到极小，
            // 期望所有图纸「退回待处理」、不产出 PDF（证明超时链路真的生效，而不是回归失败）。
            if (System.Environment.GetEnvironmentVariable("DWGTOPDF_TIMEOUT_EXPECT") == "1")
            {
                Assertion.True(newPdfs == 0, "timeout-e2e produced no pdf, got " + newPdfs);
                Assertion.True(failed.Count == files.Count, "timeout-e2e all files returned, missing=" + (files.Count - failed.Count));
            }
            else
            {
                Assertion.True(newPdfs == files.Count, "dir-e2e produced " + files.Count + " pdfs, got " + newPdfs);
                Assertion.True(failed.Count == 0, "dir-e2e no failed files, failed=" + failed.Count);
            }
            // v4.5：扁平模式断言——所有新增 PDF 必须直接位于 PDF文件\ 根下（无子目录层级）
            if (flat)
            {
                int nested = 0;
                foreach (var pdf in System.IO.Directory.GetFiles(pdfFolder ?? outDir, "*.pdf", System.IO.SearchOption.AllDirectories))
                    if (!beforePdfs.Contains(pdf) && System.IO.Path.GetDirectoryName(pdf) != System.IO.Path.GetFullPath(pdfFolder ?? outDir)) nested++;
                Assertion.True(nested == 0, "dirf all new pdfs flat in root, nested=" + nested);
            }
        }

        /// <summary>v4.17 修订三：--dirp —— 用同一个“本轮开始时刻”把同一批图纸连转两次。
        /// 第一轮产出 PDF-月／日／时：分：秒，第二轮必须产出 同名-2 而不是覆盖/合并进第一批。
        /// 直接对应用户确认的语义：“两次运行同名则自动加 -2 后缀”。</summary>
        private static void RunDirPinned(string inputDir, string outDir)
        {
            System.DateTime pin = new System.DateTime(2026, 10, 15, 9, 8, 7);
            RunDirE2E(inputDir, outDir, pinStart: pin);
            Console.WriteLine("[dirp] 第二轮使用同一开始时刻 " + pin.ToString("HH:mm:ss") + " …");
            RunDirE2E(inputDir, outDir, pinStart: pin);
            string f1 = System.IO.Path.Combine(outDir, "PDF-10／15／09：08：07");
            string f2 = System.IO.Path.Combine(outDir, "PDF-10／15／09：08：07-2");
            Assertion.True(System.IO.Directory.Exists(f1), "v4.18 修订七 dirp 第一批落在 PDF-10／15／09：08：07");
            Assertion.True(System.IO.Directory.Exists(f2), "v4.17 修订三 dirp 第二批追加 -2 后缀（同秒不覆盖）");
            Assertion.True(System.IO.Directory.GetFiles(f2, "*.pdf").Length > 0, "v4.17 修订三 dirp -2 目录非空", "pdfs=" + System.IO.Directory.GetFiles(f2, "*.pdf").Length);
            Assertion.True(!System.IO.Directory.Exists(System.IO.Path.Combine(outDir, "PDF-10／15／09：08：07-3")),
                "v4.17 修订三 dirp 不会多出 -3（只跑了两轮）");
        }

        /// <summary>v4.17 修订三 需求① 端到端：完整复现用户反馈的场景。
        /// “上一批图纸打印完之后，我加了新的图纸后再次点击转换，
        /// 发现上一批已经打印了的又继续参与打印。”
        /// 验证方式不看日志文字（那只能证明“打了日志”），而是拿第一轮产出 PDF 的
        /// LastWriteTimeUtc 做牧征：第二轮只转换新图，旧 PDF 一字不动才算真的没重打。</summary>
        private static void RunDirSkip(string inputDir, string outDir)
        {
            var files = new List<string>();
            foreach (var f in System.IO.Directory.GetFiles(inputDir, "*.dwg", System.IO.SearchOption.AllDirectories))
            {
                string n = System.IO.Path.GetFileName(f);
                if (n.StartsWith("~$") || n.EndsWith(".bak", StringComparison.OrdinalIgnoreCase)) continue;
                files.Add(f);
            }
            Assertion.True(files.Count >= 2, "dirs 至少需要 2 张图（一张当旧批、一张当新图）", "n=" + files.Count);
            if (files.Count < 2) return;

            // 把第一张拷贚成“新增的图纸”（真实 dwg，不是空文件）
            string newDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "st_dirs_new_" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(newDir);
            string newDwg = System.IO.Path.Combine(newDir, "新增图纸_" + System.IO.Path.GetFileName(files[1]));
            System.IO.File.Copy(files[1], newDwg, true);

            var status = new Dictionary<string, DwgToPdf.Batch.ItemStatus>(StringComparer.OrdinalIgnoreCase);
            Func<string, DwgToPdf.Batch.ItemStatus> st =
                p => status.TryGetValue(p, out var s) ? s : DwgToPdf.Batch.ItemStatus.Pending;
            var opts = new DwgToPdf.Batch.PrintOptions { Mode = DwgToPdf.Batch.ColorMode.Monochrome, EdgeMarginMm = 5.0 };
            var p = new System.Progress<DwgToPdf.Batch.ProgressUpdate>(u => { });

            Console.WriteLine("[dirs] 第一轮：转换全部 " + files.Count + " 张…");
            new DwgToPdf.Batch.ConverterEngine().RunFiles(files, outDir, p, false, opts);
            foreach (var f in files) status[f] = DwgToPdf.Batch.ItemStatus.Success;

            // 拉一份第一轮产出 PDF 的时间戳快照（写入前，便于第二轮对比）
            var stampBefore = new Dictionary<string, System.DateTime>(StringComparer.OrdinalIgnoreCase);
            string pdfFolder1 = FindPdfFolder(outDir);
            Assertion.True(pdfFolder1 != null, "dirs 第一轮产出了 PDF", "null");
            if (pdfFolder1 == null) return;
            foreach (var pdf in System.IO.Directory.GetFiles(pdfFolder1, "*.pdf"))
                stampBefore[pdf] = System.IO.File.GetLastWriteTimeUtc(pdf);

            Console.WriteLine("[dirs] 第二轮：模拟“新增图纸后再次点击转换”…");
            var list2 = new List<string>(files);
            list2.Add(newDwg);
            List<string> todo = DwgToPdf.Batch.RunSelection.FilterTodoFiles(list2, st, out int done);
            Assertion.True(done == files.Count, "v4.17 修订三 需求① 端到端：已成功的 " + files.Count + " 张全部计入跳过", "done=" + done);
            Assertion.True(todo.Count == 1 && todo[0] == newDwg,
                "v4.17 修订三 需求① 端到端：本轮只转换新增的 1 张（旧批不再参与）", string.Join(",", todo));

            new DwgToPdf.Batch.ConverterEngine().RunFiles(todo, outDir, p, false, opts);

            // 关键断言：旧 PDF 的修改时间必须一分未变（否则就是又打印了一遍）
            int replotted = 0;
            foreach (var kv in stampBefore)
            {
                if (!System.IO.File.Exists(kv.Key)) continue;
                System.DateTime now = System.IO.File.GetLastWriteTimeUtc(kv.Key);
                if (now != kv.Value) replotted++;
            }
            Assertion.True(replotted == 0, "v4.17 修订三 需求① 端到端：旧 PDF 零改动（确实没重打）", "replotted=" + replotted);
            // 新图确实转了：最新的那个 PDF 子文件夹里应该有新产出
            string pdfFolder2 = FindPdfFolder(outDir);
            int newPdfs = 0;
            if (pdfFolder2 != null)
                foreach (var pdf in System.IO.Directory.GetFiles(pdfFolder2, "*.pdf"))
                    if (!stampBefore.ContainsKey(pdf)) newPdfs++;
            Assertion.True(newPdfs >= 1, "v4.17 修订三 需求① 端到端：新增图纸确实转出了 PDF", "newPdfs=" + newPdfs);
            Assertion.True(pdfFolder2 != null && pdfFolder2 != pdfFolder1,
                "v4.17 修订三 需求① 端到端：新批落入新时间戳文件夹（不与旧批混在一起）",
                System.IO.Path.GetFileName(pdfFolder2));
            try { System.IO.Directory.Delete(newDir, true); } catch { }
        }

        private static void RunE2ECancel(int delayMs)
        {
            string exe = DwgToPdf.Batch.CoreConsoleLocator.FindAccoreConsole();
            Assertion.True(exe != null, "accoreconsole located");
            if (exe == null) return;
            string tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "st_cancel_" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(tmp);
            var files = new List<string>()
            {
                @"E:\Dwg To Pdf 工具\测试文件输入\PISCES按摩总成图纸 - 0826\PISCES_7633638-AB_LB600APIA1_靠背悬簧总成_临时图纸_20260814.dwg",
                @"E:\Dwg To Pdf 工具\测试文件输入\PISCES按摩总成图纸 - 0826\PISCES_7633639-AB_LB001APIA2_主驾按摩腰托总成_临时图纸_20260814.dwg",
                @"E:\Dwg To Pdf 工具\测试文件输入\PISCES按摩总成图纸 - 0826\PISCES_7633640-AB_LB003APIA2_主驾4W腰托总成_临时图纸_20260814.dwg",
            };
            var engine = new DwgToPdf.Batch.ConverterEngine();
            // 延迟 delayMs 毫秒后取消：验证"任意时刻停止"快速响应（识别/预处理/出图各阶段均可中断）
            using (var timer = new System.Threading.Timer(_ => { Console.WriteLine("    [取消] 用户点击停止（模拟，延迟" + delayMs + "ms）"); engine.Cancel(); }, null, delayMs, System.Threading.Timeout.Infinite))
            {
                var p = new System.Progress<DwgToPdf.Batch.ProgressUpdate>(u =>
                { if (!string.IsNullOrEmpty(u.Note)) Console.WriteLine("    [进度] " + u.Note); });
                engine.RunFiles(files, tmp, p, false, new DwgToPdf.Batch.PrintOptions { Mode = DwgToPdf.Batch.ColorMode.Monochrome, EdgeMarginMm = 5.0 });
            }
            int pdfs = System.IO.Directory.GetFiles(FindPdfFolder(tmp) ?? tmp, "*.pdf").Length;
            Console.WriteLine("取消演练(延迟" + delayMs + "ms): PDF " + pdfs + "/3，IsCancelled=" + engine.IsCancelled);
            // 断言：取消被响应且引擎正常返回（PDF 数取决于取消时机，不固定断言）
            Assertion.True(engine.IsCancelled, "cancel responded (delay " + delayMs + "ms)");
            try { System.IO.Directory.Delete(tmp, true); } catch { }
        }

        /// <summary>v4.19 修订十：COM 自愈实机探针。</summary>
        private static void RunComRepairProbe()
        {
            Console.WriteLine("[probe] 程序路径纯英文: " + DwgToPdf.Batch.ComRepair.HostPathIsAscii);
            Console.WriteLine("[probe] 注册表现状:");
            Console.WriteLine(DwgToPdf.Batch.ComRepair.Diagnose());
            object app = null;
            try
            {
                app = DwgToPdf.Batch.ComStarter.StartNewInstance();
                Console.WriteLine("[probe] COM 创建成功（无需自愈）");
            }
            catch (Exception ex)
            {
                var fault = DwgToPdf.Batch.ComRepair.Classify(ex);
                Console.WriteLine("[probe] COM 创建失败，分类 = " + DwgToPdf.Batch.ComRepair.Name(fault));
                var ro = DwgToPdf.Batch.ComRepair.TryRepair(fault, delegate (string m) { Console.WriteLine("   " + m); });
                Console.WriteLine("[probe] 自愈结论: " + ro.ShortReason);
                Console.WriteLine("[probe] 自愈步骤:");
                Console.WriteLine(ro.Detail);
                if (ro.AttachedApp != null)
                {
                    app = ro.AttachedApp;
                    Console.WriteLine("[probe] 使用自愈附加的实例");
                }
                else if (ro.Repaired)
                {
                    try
                    {
                        app = DwgToPdf.Batch.ComStarter.StartNewInstance();
                        Console.WriteLine("[probe] 自愈后创建成功");
                    }
                    catch (Exception ex2)
                    {
                        Console.WriteLine("[probe] 自愈后仍失败: " + ex2.Message);
                    }
                }
            }
            if (app != null)
            {
                try
                {
                    var docs = new DwgToPdf.Batch.Late(app).Get("Documents");
                    Console.WriteLine("[probe] Documents 数 = " + new DwgToPdf.Batch.Late(docs).Get("Count"));
                }
                catch (Exception ex) { Console.WriteLine("[probe] 读 Documents 失败: " + ex.Message); }
                try { new DwgToPdf.Batch.Late(app).CallWithTimeout(15000, "Quit"); } catch { }
            }
            int killed = DwgToPdf.Batch.ComStarter.KillAllOwned();
            Console.WriteLine("[probe] 收尾关闭自启实例: " + killed);
        }

        /// <summary>v4.19 修订十二：设置窗口截图探针 —— 验证界面（新增「脚本加载」三档那行）
        /// 是否完整显示，并验证「设置值 → 界面回填」顺序（mode 0/1/2 应分别高亮对应档）。
        /// 只读设置、不保存（不会改动 settings.json）。必须在 STA 线程调用（WinForms 要求）。</summary>
        private static void RunUiShot(string outPath, int mode)
        {
            System.Windows.Forms.Application.EnableVisualStyles();
            var f = new DwgToPdf.Batch.SettingsForm(new DwgToPdf.Batch.AppSettings
            {
                LispLoadMode = mode
            });
            f.Show();
            for (int i = 0; i < 30; i++)
            {
                System.Windows.Forms.Application.DoEvents();
                System.Threading.Thread.Sleep(50);
            }
            using (var bmp = new System.Drawing.Bitmap(f.Width, f.Height))
            {
                f.DrawToBitmap(bmp, new System.Drawing.Rectangle(0, 0, f.Width, f.Height));
                bmp.Save(outPath, System.Drawing.Imaging.ImageFormat.Png);
            }
            f.Close();
            Console.WriteLine("[ui-shot] " + outPath + " " + new System.IO.FileInfo(outPath).Length + " B");
        }

        /// <summary>v4.19 修订十一：COM 通道验证 —— 只跑「Model 布局着色打印置 0」，不出图。
        /// SECURELOAD=1 且目录不受信任时，旧实现会在这里卡 10 秒后失败（对话框挡住）；
        /// 新实现走逐条内联 SendCommand，必须在几秒内读回 0。</summary>
        private static void RunComShadeProbe(string dwg)
        {
            Console.WriteLine("[probe] LISP 安全加载策略: " + DwgToPdf.Batch.LispSafety.Describe());
            Console.WriteLine("[probe] 标记目录: " + (DwgToPdf.Batch.CadConverter.ShadeWorkDir() ?? "(无)"));
            var conv = new DwgToPdf.Batch.CadConverter();
            try
            {
                var sw = System.Diagnostics.Stopwatch.StartNew();
                Console.WriteLine("[probe] 图纸: " + dwg);
                bool ok = conv.ProbeShadeFix(dwg, delegate (string m) { Console.WriteLine("   " + m); });
                Console.WriteLine("[probe] 着色打印置0: " + (ok ? "成功" : "失败")
                    + "，耗时 " + sw.Elapsed.TotalSeconds.ToString("0.0") + "s");
                Assertion.True(ok, "COM 通道着色打印内联生效（不再 (load) 外部 LISP）");
            }
            finally
            {
                try { conv.Shutdown(); } catch { }
            }
            int killed = DwgToPdf.Batch.ComStarter.KillAllOwned();
            Console.WriteLine("[probe] 收尾关闭自启实例: " + killed);
        }

        private static void RunFallback()
        {
            // 前置：确认本机原本 acad 进程数
            var before = DwgToPdf.Batch.ComStarter.AcadProcessIds();
            string exe = DwgToPdf.Batch.CoreConsoleLocator.FindAccoreConsole();
            Assertion.True(exe != null, "accoreconsole located");
            if (exe == null) return;
            // 人为使 Core Console 识别失败：把 extframe.lsp 临时改名
            string lsp = DwgToPdf.Batch.FrameExtractor.LspPath();
            string backup = lsp + ".bak";
            // I3 整改（2026-08-27）：extframe.lsp 缺失时备份 Copy 不再抛异常，打印 skip 并 return
            try { System.IO.File.Copy(lsp, backup, true); }
            catch (Exception ex)
            {
                Console.WriteLine("skip: cannot backup lsp -> " + ex.Message);
                return;
            }
            try { System.IO.File.Delete(lsp); }
            catch (Exception ex) { Console.WriteLine("skip: cannot remove lsp -> " + ex.Message); }

            var files = new List<string>()
            {
                @"E:\Dwg To Pdf 工具\测试文件输入\PISCES按摩总成图纸 - 0826\PISCES_7643421-AB_LB002APIA2_主驾泵阀总成_临时图纸_20260814.dwg",
            };
            string tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "st_fb_" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(tmp);
            var engine = new DwgToPdf.Batch.ConverterEngine();
            var p = new System.Progress<DwgToPdf.Batch.ProgressUpdate>(u =>
            { if (!string.IsNullOrEmpty(u.Note)) Console.WriteLine("    [进度] " + u.Note); });
            engine.RunFiles(files, tmp, p, false, new DwgToPdf.Batch.PrintOptions { Mode = DwgToPdf.Batch.ColorMode.Monochrome, EdgeMarginMm = 5.0 });

            // 恢复 lsp
            try { if (System.IO.File.Exists(backup) && !System.IO.File.Exists(lsp)) System.IO.File.Copy(backup, lsp); } catch { }

            int pdfs = System.IO.Directory.GetFiles(FindPdfFolder(tmp) ?? tmp, "*.pdf").Length;
            Assertion.True(pdfs == 1, "fallback produced 1 pdf via COM, got " + pdfs);
            // 不误关用户实例：转换后不得关闭任何既有 acad 进程（允许自启实例残留波动，不允许关闭既有进程）
            var after = DwgToPdf.Batch.ComStarter.AcadProcessIds();
            int closed = before.Count - after.Count;
            Assertion.True(closed <= 0, "no user instances closed, closed=" + closed);
            try { System.IO.Directory.Delete(tmp, true); } catch { }
        }

        // ---- Task 9: 验收子集（27 张）+ 验收分支 ----

        /// <summary>验收子集：PISCES 17 + 模板(H56E) 5 + 测试文件二 5 = 27 张（过滤不存在的文件）。</summary>
        private static List<string> GetAcceptanceFiles()
        {
            string root = @"E:\Dwg To Pdf 工具\测试文件输入";
            var list = new List<string>();
            list.AddRange(System.IO.Directory.GetFiles(System.IO.Path.Combine(root, "PISCES按摩总成图纸 - 0826"), "*.dwg"));
            list.AddRange(new[]
            {
                System.IO.Path.Combine(root, @"模板（H56E）\坐垫按摩气袋\总成\Y1567676_H56E_MA100YH5A0_左椅坐垫按摩气袋-LH.dwg"),
                System.IO.Path.Combine(root, @"模板（H56E）\H56E_LB200YH5A0_靠背气泵总成LH.dwg"),
                System.IO.Path.Combine(root, @"模板（H56E）\靠背阀组总成\总成\Y1563451_H56E_LB001YH5A0_靠背按摩总成（气泵+阀组+簧架）-LH.dwg"),
                System.IO.Path.Combine(root, @"模板（H56E）\坐垫按摩气袋\单品\H56E_MA160YH5A0_底层3连毛毡板.dwg"),
                System.IO.Path.Combine(root, @"模板（H56E）\腿托按摩总成\总成\Y1567762_H56E_MT100YH5A0_腿托按摩总成.dwg"),
            });
            list.AddRange(new[]
            {
                System.IO.Path.Combine(root, @"测试文件二\F610M_GE0011806_VB002JF6A0_前排靠背通风袋_正式图纸.dwg"),
                System.IO.Path.Combine(root, @"测试文件二\F610M_VA220JF6A1_前排坐垫TPU膜_正式图纸.dwg"),
                System.IO.Path.Combine(root, @"测试文件二\F610M_VF220JF6A1_二排靠背左TPU膜_正式图纸.dwg"),
                System.IO.Path.Combine(root, @"测试文件二\F610M_GF0000067_VJ04510CA0_风扇固定软钉_正式图纸.dwg"),
                System.IO.Path.Combine(root, @"测试文件二\F610M_VA160JF6A0_坐垫泡棉_临时图纸_20260605.dwg"),
            });
            list = list.FindAll(f => System.IO.File.Exists(f));
            list.Sort(StringComparer.OrdinalIgnoreCase);
            Console.WriteLine("验收子集: " + list.Count + " 张 dwg");
            return list;
        }

        /// <summary>--compare-frames：LISP(accoreconsole) vs COM(AutoCAD) 图框一致性，容差 1e-6。
        /// limit&gt;0 时仅取前 limit 张（冒烟用小样本）。COM 复用单实例连续 Open/Close；只关本工具自启的实例。</summary>
        private static void RunCompareFrames(int limit)
        {
            string exe = DwgToPdf.Batch.CoreConsoleLocator.FindAccoreConsole();
            Assertion.True(exe != null, "accoreconsole located");
            if (exe == null) return;
            var files = GetAcceptanceFiles();
            if (limit > 0 && limit < files.Count) files = files.GetRange(0, limit);

            // 阶段 1：LISP 提取（accoreconsole 子进程，并行 4）
            string tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "st_cf_" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(tmp);
            var ex2 = new DwgToPdf.Batch.FrameExtractor(exe);
            var lisp = ex2.RunExtract(files, tmp, null);

            // 阶段 2：COM 对比（单实例连续 Open/Close，必须 STA 线程）
            DwgToPdf.Batch.OleMsgFilter.Install();
            var before = DwgToPdf.Batch.ComStarter.AcadProcessIds();
            object app = null;
            bool own = false;
            try
            {
                app = DwgToPdf.Batch.ComStarter.StartNewInstance();
                own = DwgToPdf.Batch.ComStarter.HasNewAcadProcess(before, 4000);
                if (own)
                {
                    try { new DwgToPdf.Batch.Late(app).Set("Visible", false); } catch { }
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine("  [cmp] AutoCAD 实例启动失败: " + ex.Message);
                Assertion.True(false, "com instance started", ex.Message);
                return;
            }

            int ok = 0;
            try
            {
                foreach (var f in files)
                {
                    if (!lisp.TryGetValue(f, out var lb)) { Console.WriteLine("  [cmp] LISP 缺失 " + System.IO.Path.GetFileName(f)); continue; }
                    var cb = ComFrameOf(app, f);
                    if (cb == null) { Console.WriteLine("  [cmp] COM 缺失 " + System.IO.Path.GetFileName(f)); continue; }
                    double dx = Math.Abs(lb.MinX - cb.MinX), dy = Math.Abs(lb.MinY - cb.MinY);
                    double dx2 = Math.Abs(lb.MaxX - cb.MaxX), dy2 = Math.Abs(lb.MaxY - cb.MaxY);
                    bool pass = dx <= 1e-6 && dy <= 1e-6 && dx2 <= 1e-6 && dy2 <= 1e-6;
                    Console.WriteLine("  [cmp] " + (pass ? "OK " : "FAIL ") + System.IO.Path.GetFileName(f) +
                        "  LISP(" + lb.MinX + "," + lb.MinY + ")-(" + lb.MaxX + "," + lb.MaxY + ") vs COM(" + cb.MinX + "," + cb.MinY + ")-(" + cb.MaxX + "," + cb.MaxY + ")");
                    if (pass) ok++;
                }
            }
            finally
            {
                // 只关本工具自启的实例；附加/复用用户实例绝不 Quit
                if (own && app != null)
                {
                    try
                    {
                        var docs = new DwgToPdf.Batch.Late(new DwgToPdf.Batch.Late(app).Get("Documents"));
                        while (true)
                        {
                            int num;
                            try { num = System.Convert.ToInt32(docs.Get("Count")); } catch { num = 0; }
                            if (num <= 0) break;
                            object d;
                            try { d = docs.GetAt("Item", 0); } catch { break; }
                            try { new DwgToPdf.Batch.Late(d).Call("Close", false); } catch { break; }
                        }
                    }
                    catch { }
                    try { new DwgToPdf.Batch.Late(app).Call("Quit"); } catch { }
                }
                try { if (app != null) System.Runtime.InteropServices.Marshal.ReleaseComObject(app); } catch { }
            }
            Assertion.True(ok == files.Count, "frame compare " + ok + "/" + files.Count);
            try { System.IO.Directory.Delete(tmp, true); } catch { }
        }

        /// <summary>COM 单张图框识别：打开文档 → TryGetFrameExtents（与 v2.3.1 同算法：
        /// LWPOLYLINE Coordinates 快路径 + GetBoundingBox 兜底；优先"图层图框"层，否则面积最大图层）。</summary>
        private static DwgToPdf.Batch.FrameBox ComFrameOf(object app, string f)
        {
            var docs = new DwgToPdf.Batch.Late(new DwgToPdf.Batch.Late(app).Get("Documents"));
            object doc = null;
            try
            {
                doc = docs.Call("Open", f, false);
                if (DwgToPdf.Batch.CadConverter.TryGetFrameExtents(new DwgToPdf.Batch.Late(doc),
                        out double[] ll, out double[] ur, out string err, out string source))
                {
                    return new DwgToPdf.Batch.FrameBox
                    {
                        MinX = ll[0], MinY = ll[1], MaxX = ur[0], MaxY = ur[1],
                        Layer = source, Source = "com",
                    };
                }
                Console.WriteLine("  [cmp] COM 识别失败(" + err + ") " + System.IO.Path.GetFileName(f));
                return null;
            }
            catch (Exception ex)
            {
                Console.WriteLine("  [cmp] COM 打开/识别异常 " + System.IO.Path.GetFileName(f) + ": " + ex.Message);
                return null;
            }
            finally
            {
                try { if (doc != null) new DwgToPdf.Batch.Late(doc).Call("Close", false); } catch { }
                try { if (doc != null) System.Runtime.InteropServices.Marshal.ReleaseComObject(doc); } catch { }
            }
        }

        /// <summary>--qa &lt;outDir&gt;：读 outDir 下所有 PDF，按源文件名→frame_cache 条目→PageSpec 预期纸张，断言 MediaBox。</summary>
        private static void RunQa(string outDir)
        {
            if (!System.IO.Directory.Exists(outDir))
            {
                Assertion.True(false, "qa outDir exists", outDir);
                return;
            }
            var srcByName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in GetAcceptanceFiles()) srcByName[System.IO.Path.GetFileName(f)] = f;
            var pdfs = System.IO.Directory.GetFiles(FindPdfFolder(outDir) ?? outDir, "*.pdf");
            var entries = DwgToPdf.Batch.FrameCache.LoadEntries(outDir);
            // v4.17：转换完成后引擎会自动删除 frame_cache.json（输出文件夹保持干净）→
            // --qa 依赖该缓存推断预期纸张，须先以 DWGTOPDF_KEEP_CACHE=1 跑一次 --dir 生成缓存。
            if (entries.Count == 0)
            {
                Console.WriteLine("  [qa] 未找到 frame_cache.json —— v4.17 起转换完成后自动删除该缓存。");
                Console.WriteLine("  [qa] 请先以 DWGTOPDF_KEEP_CACHE=1 跑一次 --dir，再执行 --qa。");
                Assertion.True(false, "qa needs frame_cache.json (rerun --dir with DWGTOPDF_KEEP_CACHE=1)");
                return;
            }
            int ok = 0, total = 0;
            foreach (var pdf in pdfs)
            {
                string baseName = System.IO.Path.GetFileNameWithoutExtension(pdf);
                int paren = baseName.IndexOf("(");
                if (paren > 0) baseName = baseName.Substring(0, paren);
                if (!srcByName.TryGetValue(baseName + ".dwg", out var src)) { Console.WriteLine("  [qa] 跳过未知源 " + pdf); continue; }
                var ent = entries.Find(e => string.Equals(System.IO.Path.GetFileName(e.Path), baseName + ".dwg", StringComparison.OrdinalIgnoreCase));
                if (ent == null) { Console.WriteLine("  [qa] 无缓存图框 " + pdf); continue; }
                total++;
                var ps = DwgToPdf.Batch.PageSpec.Resolve(ent.MaxX - ent.MinX, ent.MaxY - ent.MinY, 5.0);
                bool pass = QaPdf(pdf, ps.PaperLong, ps.PaperShort);
                if (pass) ok++;
            }
            Assertion.True(total > 0, "qa found pdfs, total=" + total);
            Assertion.True(ok == total, "qa passed " + ok + "/" + total);
        }

        /// <summary>单 PDF 质量审查：大小&gt;3000B + MediaBox 宽高≈预期纸张（长边/短边，1% 容差）。</summary>
        private static bool QaPdf(string pdf, double expectWmm, double expectHmm)
        {
            var fi = new System.IO.FileInfo(pdf);
            if (fi.Length <= 3000) { Console.WriteLine("  [qa] FAIL size " + pdf + " " + fi.Length); return false; }
            // DWG To PDF 生成的 PDF 中 MediaBox 页面对象位于文件尾部（实测偏移可达 5MB），必须读全文件；
            // ASCII 解码对非 ASCII 字节替换为 '?'，不影响 MediaBox 纯 ASCII 匹配。
            string text;
            try
            {
                text = System.IO.File.ReadAllText(pdf, System.Text.Encoding.ASCII);
            }
            catch (Exception ex) { Console.WriteLine("  [qa] FAIL read " + pdf + " " + ex.Message); return false; }
            var m = System.Text.RegularExpressions.Regex.Match(text, @"/MediaBox\s*\[\s*([\d.]+)\s+([\d.]+)\s+([\d.]+)\s+([\d.]+)\s*\]");
            if (!m.Success) { Console.WriteLine("  [qa] FAIL mediabox parse " + pdf); return false; }
            double w = double.Parse(m.Groups[3].Value, System.Globalization.CultureInfo.InvariantCulture);
            double h = double.Parse(m.Groups[4].Value, System.Globalization.CultureInfo.InvariantCulture);
            double ew = Math.Round(expectWmm / 25.4 * 72.0, 2), eh = Math.Round(expectHmm / 25.4 * 72.0, 2);
            // DWG To PDF 输出页面为竖版（MediaBox 宽=纸张短边、高=长边），且不依赖旋转方向；
            // 用无序匹配（宽/高 与 长短边 任一组合均可）保证横/竖页面都正确。
            bool okb = (Math.Abs(w - ew) / ew < 0.01 && Math.Abs(h - eh) / eh < 0.01)
                    || (Math.Abs(w - eh) / eh < 0.01 && Math.Abs(h - ew) / ew < 0.01);
            Console.WriteLine("  [qa] " + (okb ? "OK " : "FAIL ") + System.IO.Path.GetFileName(pdf) + " (" + w + "x" + h + ") vs exp(" + ew + "x" + eh + ")");
            return okb;
        }

        /// <summary>--bench &lt;outDir&gt; [workers]：v3.0 自动跑 27 张验收子集并计时（黑白、边距 5mm、并行 workers，缺省 4）。</summary>
        private static void RunBench(string outDir, int workers)
        {
            var files = GetAcceptanceFiles();
            System.IO.Directory.CreateDirectory(outDir);
            // v4.17 修订三：PDF 子文件夹名每轮按模板展开，不再预建固定名（预建反而逼出 "-2" 后缀）。
            string pdfFolder = null; // 运行后由 FindPdfFolder 动态定位
            var beforePdfs = new HashSet<string>(AllPdfsUnder(outDir), StringComparer.OrdinalIgnoreCase);
            var engine = new DwgToPdf.Batch.ConverterEngine();
            // v4.17：日志默认不落盘 → 自测显式指定日志目录，便于读取"转换结束"摘要行
            string benchLogDir = System.IO.Path.Combine(outDir, "_selftest_logs");
            System.Environment.SetEnvironmentVariable("DWGTOPDF_LOG_DIR", benchLogDir);
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var p = new System.Progress<DwgToPdf.Batch.ProgressUpdate>(u =>
            { if (!string.IsNullOrEmpty(u.Note) && u.Note.Length < 120) Console.WriteLine("    [进度] " + u.Note); });
            engine.RunFiles(files, outDir, p, false, new DwgToPdf.Batch.PrintOptions { Mode = DwgToPdf.Batch.ColorMode.Monochrome, EdgeMarginMm = 5.0 });
            System.Environment.SetEnvironmentVariable("DWGTOPDF_LOG_DIR", null);
            sw.Stop();
            int newPdfs = 0;
            pdfFolder = FindPdfFolder(outDir); // v4.17 修订三：动态定位本轮 PDF 子文件夹
            foreach (var f in System.IO.Directory.GetFiles(pdfFolder ?? outDir, "*.pdf", System.IO.SearchOption.AllDirectories))
                if (!beforePdfs.Contains(f)) newPdfs++;
            int fails = files.Count - newPdfs;
            // 从最新日志取"==== 转换结束 ====" 行（v4.17：日志落在 DWGTOPDF_LOG_DIR 指定目录）
            string logsDir = benchLogDir;
            if (System.IO.Directory.Exists(logsDir))
            {
                string newest = null;
                DateTime newestT = DateTime.MinValue;
                foreach (var f in System.IO.Directory.GetFiles(logsDir, "DwgToPdf_*.log"))
                {
                    var t = System.IO.File.GetLastWriteTimeUtc(f);
                    if (t > newestT) { newestT = t; newest = f; }
                }
                if (newest != null)
                {
                    string[] lines = System.IO.File.ReadAllLines(newest);
                    for (int i = lines.Length - 1; i >= 0; i--)
                        if (lines[i].Contains("转换结束")) { Console.WriteLine("    [日志] " + lines[i]); break; }
                }
            }
            Console.WriteLine("BENCH v3.0: " + files.Count + " 张, 用时 " + sw.Elapsed.TotalSeconds.ToString("0.0") + " 秒, 新增 PDF " + newPdfs + ", 失败 " + fails);
            Assertion.True(newPdfs == files.Count, "bench produced " + files.Count + " pdfs, got " + newPdfs);
        }

        private static void TestConvertProfile()
        {
            Assertion.True(DwgToPdf.Batch.ConvertProfile.Describe(DwgToPdf.Batch.ConvertMode.General) == "通用版", "profile describe general");
            Assertion.True(DwgToPdf.Batch.ConvertProfile.Describe(DwgToPdf.Batch.ConvertMode.Company) == "公司版", "profile describe company");
            var p = new DwgToPdf.Batch.ConvertProfile { Mode = DwgToPdf.Batch.ConvertMode.Company };
            Assertion.True(p.IsCompany, "profile is company");
        }

        private static void TestSmartConcurrency()
        {
            Assertion.True(DwgToPdf.Batch.SmartConcurrency.RecognitionWorkers(0) == 1, "Recognition 文件数0 → 1");
            Assertion.True(DwgToPdf.Batch.SmartConcurrency.RecognitionWorkers(1) == 1, "Recognition 文件数1 → 1");
            int cpu = Environment.ProcessorCount;
            // v3.4：识别上限 8→12（accoreconsole 轻量；上限取 min(cpu,12)）
            Assertion.True(DwgToPdf.Batch.SmartConcurrency.RecognitionWorkers(999) == Math.Min(cpu, 12), "Recognition 充足→min(cpu,12)");
            // v4.19：出图上限**保持 8**（经验库已证 8 路最优；12 路在重图纸上回退）
            Assertion.True(DwgToPdf.Batch.SmartConcurrency.PlotWorkers(999) == Math.Min(cpu, 8), "Plot 充足→min(cpu,8)");
            Assertion.True(DwgToPdf.Batch.SmartConcurrency.PrepWorkers(999) == Math.Min(cpu, 4), "Prep 充足→min(cpu,4)");
            Assertion.True(DwgToPdf.Batch.SmartConcurrency.PlotWorkers(3) == Math.Min(3, Math.Min(cpu, 8)), "Plot 文件数3 → 3");
            Assertion.True(DwgToPdf.Batch.SmartConcurrency.PrepWorkers(2) == Math.Min(2, Math.Min(cpu, 4)), "Prep 文件数2 → 2");
            Assertion.True(DwgToPdf.Batch.SmartConcurrency.RecognitionWorkers(int.MaxValue) <= 12, "Recognition 永≤12");
            Assertion.True(DwgToPdf.Batch.SmartConcurrency.PrepWorkers(int.MaxValue) <= 4, "Prep 永≤4");
            Assertion.True(DwgToPdf.Batch.SmartConcurrency.FallbackMax == 4, "FallbackMax = 4");
        }

        /// <summary>--dc：动态任务池冒烟。用 24 个假 dwg 走完整 4 段流程（识别失败→COM兜底失败），
        /// 验证：SmartConcurrency 并发数正确、进度上报、动态取件不丢不重、流程无异常返回。</summary>
        private static void RunDcSmoke()
        {
            string tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "dc_smoke_" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(tmp);
            var files = new System.Collections.Generic.List<string>();
            try
            {
                int n = 24;
                for (int i = 0; i < n; i++)
                {
                    string f = System.IO.Path.Combine(tmp, "f" + i + ".dwg");
                    System.IO.File.WriteAllText(f, "FAKE" + i);
                    files.Add(f);
                }
                int w = DwgToPdf.Batch.SmartConcurrency.RecognitionWorkers(files.Count);
                // v3.4：识别上限 8→12
                Assertion.True(w == Math.Min(Environment.ProcessorCount, 12), "SmartConcurrency 24文件并发", "w=" + w);
                Assertion.True(DwgToPdf.Batch.SmartConcurrency.PrepWorkers(files.Count) == Math.Min(Environment.ProcessorCount, 4), "Prep 24文件并发");
                string outDir = System.IO.Path.Combine(tmp, "out");
                System.IO.Directory.CreateDirectory(outDir);
                var engine = new DwgToPdf.Batch.ConverterEngine();
                bool reported = false;
                int doneCount = 0;
                var p = new System.Progress<DwgToPdf.Batch.ProgressUpdate>(u =>
                {
                    reported |= u.Total > 0;
                    if (u.Status == DwgToPdf.Batch.ItemStatus.Success || u.Status == DwgToPdf.Batch.ItemStatus.Failed || u.Status == DwgToPdf.Batch.ItemStatus.Cancelled)
                        doneCount++;
                });
                // 自测模式：假 dwg 全部无图框 → 阶段3 出图失败后跳过 COM 兜底直接判失败，
                // 避免 24 次真实 AutoCAD 实例启停拖慢/挂死自测（NoComFallback 仅自测分支启用，GUI 恒 false）。
                engine.NoComFallback = true;
                engine.RunFiles(files, outDir, p, false, new DwgToPdf.Batch.PrintOptions { Mode = DwgToPdf.Batch.ColorMode.Monochrome });
                Assertion.True(reported, "RunFiles 有进度上报");
                Assertion.True(doneCount == n, "24 任务全部有终态", "done=" + doneCount);
                // 假 dwg 全部失败：不应产出 pdf，也不应抛出异常；每文件恰好一次终态（不丢不重）
                string[] pdfs = System.IO.Directory.GetFiles(FindPdfFolder(outDir) ?? outDir, "*.pdf", System.IO.SearchOption.AllDirectories);
                Assertion.True(pdfs.Length == 0, "假 dwg 不产出 pdf", "pdfs=" + pdfs.Length);
            }
            finally
            {
                try { System.IO.Directory.Delete(tmp, true); } catch { }
            }
        }

                private static void TestPrintQuality()
        {
            // v4.17 修订四：旧 HQ pc3 选择链路已删除，常规出图固定标准设备。
            Assertion.True(DwgToPdf.Batch.PrintQuality.StandardPlotterName == "DWG TO PDF.pc3", "standard plotter fixed");
            Assertion.True(System.Array.IndexOf(DwgToPdf.Batch.PrintQuality.RasterDpiChoices, DwgToPdf.Batch.PrintQuality.RasterDpiDefault) >= 0, "raster default in choices");
            // GEN-WIN-020：手写 JSON 删字段后必须断言旧键消失、相邻键仍在。
            string settingsJson = DwgToPdf.Batch.AppSettings.ToJson(new DwgToPdf.Batch.AppSettings());
            Assertion.True(!settingsJson.Contains("HighQualityThresholdBytes"), "settings json no HQ key");
            Assertion.True(settingsJson.Contains("\"RasterImageDpi\""), "settings json keeps RasterImageDpi");
            // v4.18：新增 LogExpanded（日志抽屉展开状态）——序列化必须落键，反序列化必须能读回
            Assertion.True(settingsJson.Contains("\"LogExpanded\""), "settings json keeps LogExpanded");
            Assertion.True(DwgToPdf.Batch.AppSettings.Parse("{\"LogExpanded\":true}").LogExpanded, "settings LogExpanded roundtrip");
            Assertion.True(!DwgToPdf.Batch.AppSettings.Parse("{}").LogExpanded, "settings LogExpanded default false");
            // v4.18 修订三：矢量质量(E) 独立设置——手写 JSON 三处齐全 / pc3 缓存键 / 光栅≤矢量约束
            Assertion.True(settingsJson.Contains("\"VectorQualityDpi\""), "settings json keeps VectorQualityDpi");
            Assertion.True(DwgToPdf.Batch.AppSettings.Parse("{\"VectorQualityDpi\":4800}").VectorQualityDpi == 4800, "settings VectorQualityDpi roundtrip");
            Assertion.True(DwgToPdf.Batch.AppSettings.Parse("{}").VectorQualityDpi == DwgToPdf.Batch.PrintQuality.VectorDpiDefault, "settings VectorQualityDpi default");
            Assertion.True(System.Array.IndexOf(DwgToPdf.Batch.PrintQuality.VectorDpiChoices, DwgToPdf.Batch.PrintQuality.VectorDpiDefault) >= 0, "vector default in choices");
            Assertion.True(DwgToPdf.Batch.PrintQuality.QualityPlotterName(2400, 4800) != DwgToPdf.Batch.PrintQuality.QualityPlotterName(2400, 1200), "vector dpi in pc3 cache key");
            Assertion.True(DwgToPdf.Batch.PrintQuality.ResolveVectorDpi(4800, 1200) == 4800, "vector never below raster");
// v4.18 修订三：pc3 自定义特性真的写入「光栅图像质量 / 矢量质量」两档（对应 PDF 选项）
string fakePc3 = "name=\"Raster_Limit\r\nvalue=600\r\nname=\"Monochrome_Raster_Limit\r\nvalue=600\r\n"
	+ "phys_resolution_x=2400.0\r\nphys_resolution_y=2400.0\r\n"
	+ "effective_resolution_x=2400.0\r\neffective_resolution_y=2400.0\r\n";
string pqReason;
string patched = DwgToPdf.Batch.RasterPlotterFactory.PatchQuality(fakePc3, 2400, 4800, out pqReason);
Assertion.True(patched != null && patched.Contains("value=2400"), "patch quality writes raster dpi");
Assertion.True(patched != null && patched.Contains("effective_resolution_x=4800.0"), "patch quality writes vector dpi");
string patched2 = DwgToPdf.Batch.RasterPlotterFactory.PatchQuality(fakePc3, 4800, 1200, out pqReason);
Assertion.True(patched2 != null && patched2.Contains("effective_resolution_x=4800.0"), "vector never below raster in pc3");

// v4.18 修订六：默认值调整（光栅关闭 / 矢量 1200 / 块图框开 / 质量下限 5KB）
// v4.19 修订十一（用户插播）：单张转换超时默认 15 → 30 秒
Assertion.True(DwgToPdf.Batch.PrintQuality.RasterDpiDefault == DwgToPdf.Batch.PrintQuality.RasterDpiOff, "raster default off");
Assertion.True(DwgToPdf.Batch.PrintQuality.VectorDpiDefault == 1200, "vector default 1200");
var defSettings = DwgToPdf.Batch.AppSettings.Parse("{}");
Assertion.True(defSettings.ConvertTimeoutSeconds == 30, "settings timeout default 30");
Assertion.True(defSettings.QualityMinFileSizeBytes == 5 * 1024, "settings min size default 5KB");
Assertion.True(defSettings.RasterImageDpi == 0, "settings raster default off");
Assertion.True(defSettings.VectorQualityDpi == 1200, "settings vector default 1200");
Assertion.True(defSettings.BlockFrame, "settings blockframe default on");
Assertion.True(settingsJson.Contains("\"SettingsRevision\""), "settings json keeps SettingsRevision");

// 老配置（无 SettingsRevision 键）加载后必须一次性迁移到新默认值、回写，且不丢用户自己的设置
string legacyPath = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
    "dwg2pdf_legacy_" + System.Guid.NewGuid().ToString("N") + ".json");
System.IO.File.WriteAllText(legacyPath,
    "{\"QualityMinFileSizeBytes\":10240,\"RasterImageDpi\":2400,\"VectorQualityDpi\":2400,"
    + "\"ConvertTimeoutSeconds\":20,\"BlockFrame\":false,\"LastOutputDir\":\"D:/keep\","
    + "\"PdfFolderTemplate\":\"PDF-HH:mm:ss\"}");
try
{
    var migrated = DwgToPdf.Batch.AppSettings.Load(legacyPath);
    Assertion.True(migrated.SettingsRevision == DwgToPdf.Batch.AppSettings.SettingsRevisionCurrent, "legacy settings revision bumped");
    Assertion.True(migrated.QualityMinFileSizeBytes == 5 * 1024 && migrated.RasterImageDpi == 0
        && migrated.VectorQualityDpi == 1200 && migrated.ConvertTimeoutSeconds == 30 && migrated.BlockFrame,
        "legacy settings migrated to new defaults (timeout 30s)");
    // v4.18 修订七：旧的自定义子文件夹模板（PDF-HH:mm:ss）必须被新默认覆盖
    Assertion.True(migrated.PdfFolderTemplate == DwgToPdf.Batch.AppSettings.PdfFolderTemplateDefault,
        "v4.18 修订七 legacy pdf folder template migrated", migrated.PdfFolderTemplate);
    Assertion.True(migrated.LastOutputDir == "D:/keep", "legacy migrate keeps user dir");
    Assertion.True(System.IO.File.ReadAllText(legacyPath).Contains("\"SettingsRevision\":" + DwgToPdf.Batch.AppSettings.SettingsRevisionCurrent),
        "legacy migrate rewritten to disk");
    // 迁移只做一次：用户此后手动改的值不能被再次覆盖
    var userEdit = DwgToPdf.Batch.AppSettings.Load(legacyPath);
    userEdit.ConvertTimeoutSeconds = 45;
    userEdit.Save(legacyPath);
    Assertion.True(DwgToPdf.Batch.AppSettings.Load(legacyPath).ConvertTimeoutSeconds == 45, "post-migration user value sticks");
}
finally
{
    try { System.IO.File.Delete(legacyPath); } catch { }
}

// v4.18 修订七：已是 revision 2 的配置「只换 PDF 子文件夹模板」，五项默认值不得再被覆盖
// （用户可能在修订六之后手改过光栅/矢量/超时，二次迁移把这些值抹掉就是事故）
string v2Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
    "dwg2pdf_v2_" + System.Guid.NewGuid().ToString("N") + ".json");
System.IO.File.WriteAllText(v2Path,
    "{\"SettingsRevision\":2,\"QualityMinFileSizeBytes\":8192,\"RasterImageDpi\":2400,"
    + "\"VectorQualityDpi\":4800,\"ConvertTimeoutSeconds\":40,\"BlockFrame\":false,"
    + "\"PdfFolderTemplate\":\"PDF-HH:mm:ss\",\"LastOutputDir\":\"D:/keep2\"}");
try
{
    var v2 = DwgToPdf.Batch.AppSettings.Load(v2Path);
    Assertion.True(v2.SettingsRevision == DwgToPdf.Batch.AppSettings.SettingsRevisionCurrent, "rev2 revision bumped");
    Assertion.True(v2.PdfFolderTemplate == DwgToPdf.Batch.AppSettings.PdfFolderTemplateDefault,
        "v4.18 修订七 rev2 pdf folder template replaced", v2.PdfFolderTemplate);
    Assertion.True(v2.QualityMinFileSizeBytes == 8192 && v2.RasterImageDpi == 2400
        && v2.VectorQualityDpi == 4800 && v2.ConvertTimeoutSeconds == 40 && !v2.BlockFrame,
        "v4.18 修订七 rev2 keeps user-tuned values");
    Assertion.True(v2.LastOutputDir == "D:/keep2", "v4.18 修订七 rev2 keeps user dir");
}
finally
{
    try { System.IO.File.Delete(v2Path); } catch { }
}

// v4.19 修订十一（用户插播：超时默认 30s）：revision 4 的老配置按「旧默认值」识别，只升 15 → 30
string[] r4Cases = { "15", "40", "0" };
int[] r4Want = { 30, 40, 0 };
string[] r4Why = { "rev4 old default 15 → 30", "rev4 keeps user 40", "rev4 keeps 0 (unlimited)" };
for (int ci = 0; ci < r4Cases.Length; ci++)
{
    string p4 = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
        "dwg2pdf_r5_" + ci + "_" + System.Guid.NewGuid().ToString("N") + ".json");
    System.IO.File.WriteAllText(p4, "{\"SettingsRevision\":4,\"ConvertTimeoutSeconds\":" + r4Cases[ci] + "}");
    try
    {
        var r4 = DwgToPdf.Batch.AppSettings.Load(p4);
        Assertion.True(r4.ConvertTimeoutSeconds == r4Want[ci]
            && r4.SettingsRevision == DwgToPdf.Batch.AppSettings.SettingsRevisionCurrent,
            "v4.19 r11 " + r4Why[ci], "got " + r4.ConvertTimeoutSeconds);
    }
    finally { try { System.IO.File.Delete(p4); } catch { } }
}

// ---------- v4.19 修订十一：AutoCAD 安全加载(SECURELOAD) 只读判定 + 内联 LISP ----------
// 背景：同事机 SECURELOAD=1，C:\Temp\dwgtopdf_com 不在受信任列表 → (load) 弹窗卡死 acad 主线程；
// 现改为「判定不可信就内联」，这三组断言锁住判定口径与内联产物。
var tp = DwgToPdf.Batch.LispSafety.SplitPaths("C:\\A; \"D:\\带空格 目录\" ;;%TEMP%");
Assertion.True(tp.Count == 3 && tp[1] == "D:\\带空格 目录", "v4.19 r11 TRUSTEDPATHS 分号解析/去引号", string.Join("|", tp));
Assertion.True(DwgToPdf.Batch.LispSafety.IsAsciiPath("C:\\Temp\\dwgtopdf_com"), "v4.19 r11 纯 ASCII 路径判定");
Assertion.True(!DwgToPdf.Batch.LispSafety.IsAsciiPath("C:\\临时\\dwgtopdf"), "v4.19 r11 含中文路径判为非 ASCII");

var emptyTrusted = new List<string>();
Assertion.True(DwgToPdf.Batch.LispSafety.AllowedFor(0, emptyTrusted, "C:\\Temp\\x"),
    "v4.19 r11 SECURELOAD=0 任何目录可 load");
Assertion.True(!DwgToPdf.Batch.LispSafety.AllowedFor(1, emptyTrusted, "C:\\Temp\\x"),
    "v4.19 r11 SECURELOAD=1 无信任路径 → 拒绝 load");
var trustedTemp = new List<string> { "C:\\Temp" };
Assertion.True(DwgToPdf.Batch.LispSafety.AllowedFor(1, trustedTemp, "C:\\Temp\\dwgtopdf_com"),
    "v4.19 r11 子目录命中 TRUSTEDPATHS");
Assertion.True(!DwgToPdf.Batch.LispSafety.AllowedFor(1, trustedTemp, "C:\\TempX\\dwgtopdf_com"),
    "v4.19 r11 同前缀但非子目录不得误判");
Assertion.True(DwgToPdf.Batch.LispSafety.AllowedFor(1, new List<string> { "c:\\temp\\" }, "C:\\TEMP\\a"),
    "v4.19 r11 信任路径比较大小写不敏感/容忍末尾斜杠");
Assertion.True(!DwgToPdf.Batch.LispSafety.AllowedFor(1, new List<string> { ".\\" }, "C:\\Temp\\a"),
    "v4.19 r11 相对信任路径（.\\) 不匹配绝对目录");
Assertion.True(DwgToPdf.Batch.LispSafety.AllowedFor(1, new List<string> { "%TEMP%" }, System.IO.Path.GetTempPath()),
    "v4.19 r11 TRUSTEDPATHS 支持 %TEMP% 环境变量展开");

// COM 通道：内联命令序列（不再 (load)）
var shadeCmds = DwgToPdf.Batch.CadConverter.BuildShadeCommands("C:/Temp/dwgtopdf_com/shade_marker.txt");
bool allShort = true, anyLoad = false, hasEntmod = false, hasMarker = false;
foreach (var c in shadeCmds)
{
    if (c.Length > 200) allShort = false;
    if (c.IndexOf("(load", StringComparison.OrdinalIgnoreCase) >= 0) anyLoad = true;
    if (c.IndexOf("(entmod", StringComparison.OrdinalIgnoreCase) >= 0) hasEntmod = true;
    if (c.IndexOf("write-line", StringComparison.OrdinalIgnoreCase) >= 0) hasMarker = true;
}
Assertion.True(shadeCmds.Length >= 6 && allShort, "v4.19 r11 着色打印内联命令每条 <200 字符（SendCommand 长行截断）",
    string.Join(",", Array.ConvertAll(shadeCmds, x => x.Length)));
Assertion.True(!anyLoad && hasEntmod && hasMarker, "v4.19 r11 着色打印走内联（无 load，含 entmod/标记写回）");

// 合并出图：内联模式下脚本不得出现 (load
string inlineScr = DwgToPdf.Batch.MergedPlotSession.BuildScript(
    "C:/Temp/x.out", "DWG To PDF.pc3", "monochrome.ctb", 0.0, "0", "0", false, false, true);
string loadScr = DwgToPdf.Batch.MergedPlotSession.BuildScript(
    "C:/Temp/x.out", "DWG To PDF.pc3", "monochrome.ctb", 0.0, "0", "0", false, false, false);
Assertion.True(inlineScr.IndexOf("(load", StringComparison.OrdinalIgnoreCase) < 0
    && inlineScr.IndexOf("(defun", StringComparison.OrdinalIgnoreCase) >= 0,
    "v4.19 r11 合并出图内联构造：无 (load、含 (defun（仅构造能力，生产不用：SECURELOAD=1 时回落两段式）",
    "len=" + inlineScr.Length);
Assertion.True(loadScr.IndexOf("(load", StringComparison.OrdinalIgnoreCase) >= 0
    && inlineScr.IndexOf("(pd-try", StringComparison.OrdinalIgnoreCase) >= 0,
    "v4.19 r11 合并出图 load 模式：仍含 (load，两种模式都留 pd-try");

// 诊断钩子：强制内联（排障/验证用，生产不设即无影响）
DwgToPdf.Batch.LispSafety.ResetCache();
Environment.SetEnvironmentVariable("DWGTOPDF_LISP_INLINE", "1");
Assertion.True(!DwgToPdf.Batch.LispSafety.CanLoadFrom("C:\\Temp\\dwgtopdf_com"),
    "v4.19 r11 诊断钩子 DWGTOPDF_LISP_INLINE=1 强制内联");
Environment.SetEnvironmentVariable("DWGTOPDF_LISP_INLINE", null);
DwgToPdf.Batch.LispSafety.ResetCache();
Assertion.True(DwgToPdf.Batch.LispSafety.Describe().Length > 0,
    "v4.19 r11 SECURELOAD 策略摘要可输出（自检/日志用）");

// v4.19 r12：加载方式进设置（自动/加载文件/内联执行）——原只能按系统安全设置自动判断
var defLisp = DwgToPdf.Batch.AppSettings.Parse("{}");
Assertion.True(defLisp.LispLoadMode == DwgToPdf.Batch.AppSettings.LispLoadAuto,
    "v4.19 r12 加载方式默认「自动」（旧配置无该字段，行为与升级前一致）");
Assertion.True(new DwgToPdf.Batch.PrintOptions().LispLoadMode == DwgToPdf.Batch.AppSettings.LispLoadAuto,
    "v4.19 r12 PrintOptions 默认自动（未注入时不受设置影响）");
Assertion.True(DwgToPdf.Batch.AppSettings.LispLoadModeName(0) == "自动"
    && DwgToPdf.Batch.AppSettings.LispLoadModeName(1) == "加载文件"
    && DwgToPdf.Batch.AppSettings.LispLoadModeName(2) == "内联执行",
    "v4.19 r12 加载方式中文名 自动/加载文件/内联执行");
DwgToPdf.Batch.LispSafety.ResetCache();
DwgToPdf.Batch.LispSafety.SetMode(2);
Assertion.True(!DwgToPdf.Batch.LispSafety.CanLoadFrom("C:\\Temp\\dwgtopdf_com"),
    "v4.19 r12 设置=内联执行 → 一律不加载文件");
DwgToPdf.Batch.LispSafety.SetMode(1);
Assertion.True(DwgToPdf.Batch.LispSafety.CanLoadFrom("C:\\Temp\\dwgtopdf_com"),
    "v4.19 r12 设置=加载文件 → ASCII 目录强制加载");
Assertion.True(!DwgToPdf.Batch.LispSafety.CanLoadFrom("C:\\临时\\dwgtopdf"),
    "v4.19 r12 设置=加载文件，但中文目录仍内联（(load) 物理约束，非策略选择）");
Assertion.True(DwgToPdf.Batch.LispSafety.Mode == 1, "v4.19 r12 当前加载方式可读取");
DwgToPdf.Batch.LispSafety.SetMode(9);
Assertion.True(DwgToPdf.Batch.LispSafety.Mode == 0, "v4.19 r12 越界值按「自动」兜底");
DwgToPdf.Batch.LispSafety.ResetCache();
Assertion.True(DwgToPdf.Batch.LispSafety.Mode == 0, "v4.19 r12 ResetCache 归零模式，防用例串扰");
        }

        /// <summary>v4.19：质检三档（关/低/高）、设置迁移到 rev4、全局图框缓存（%APPDATA% + 5000 条上限）、单会话脚本。</summary>
        private static void TestV419()
        {
// ===== v4.19：质检三档（关/低/高）+ 单会话出图 + 图框缓存迁 %APPDATA% =====
var def419 = DwgToPdf.Batch.AppSettings.Parse("{}");
Assertion.True(def419.QualityCheckLevel == DwgToPdf.Batch.AppSettings.QualityLevelOff, "v4.19 quality level default off");
Assertion.True(typeof(DwgToPdf.Batch.AppSettings).GetProperty("MergeSession") == null
    && typeof(DwgToPdf.Batch.PrintOptions).GetProperty("MergeSession") == null,
    "v4.19r9 merge session switch removed", "settings/print options 均不再有 MergeSession");
Assertion.True(DwgToPdf.Batch.AppSettings.QualityLevelName(0) == "关"
    && DwgToPdf.Batch.AppSettings.QualityLevelName(1) == "低"
    && DwgToPdf.Batch.AppSettings.QualityLevelName(2) == "高", "v4.19 quality level names");
var defPrint = new DwgToPdf.Batch.PrintOptions();
Assertion.True(defPrint.QualityCheckLevel == DwgToPdf.Batch.AppSettings.QualityLevelOff, "v4.19 print options quality default off");

string qcDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "dwg2pdf_qc_" + System.Guid.NewGuid().ToString("N"));
System.IO.Directory.CreateDirectory(qcDir);
try
{
    // 空文件：关档放行（连 5KB 闸门一起关），低档/高档都应判失败（钩子：文件体积过小）
    string tinyPdf = System.IO.Path.Combine(qcDir, "tiny.pdf");
    System.IO.File.WriteAllBytes(tinyPdf, new byte[10]);
    string qr;
    Assertion.True(DwgToPdf.PdfContentCheck.CheckLevel(tinyPdf, 841, 594, 0, out qr, 5000), "v4.19 quality off skips 5KB gate");
    Assertion.True(!DwgToPdf.PdfContentCheck.CheckLevel(tinyPdf, 841, 594, 1, out qr, 5000), "v4.19 quality low rejects tiny pdf");
    Assertion.True(!DwgToPdf.PdfContentCheck.CheckLevel(tinyPdf, 841, 594, 2, out qr, 5000), "v4.19 quality high rejects tiny pdf");

    // 完好 PDF（>5KB + %%EOF）：低档应通过（不做全量解析）
    string okPdf419 = System.IO.Path.Combine(qcDir, "ok.pdf");
    var body = new System.Text.StringBuilder("%PDF-1.4\n1 0 obj << /Type /Page /MediaBox [0 0 2384 1684] >> endobj\n");
    while (body.Length < 6000) body.Append("% filler\n");
    body.Append("%%EOF\n");
    System.IO.File.WriteAllText(okPdf419, body.ToString());
    Assertion.True(DwgToPdf.PdfContentCheck.CheckLevel(okPdf419, 841, 594, 1, out qr, 5000), "v4.19 quality low passes healthy pdf", qr);

    // 截断 PDF（够大但无 %%EOF）：低档也要判失败
    string trunc419 = System.IO.Path.Combine(qcDir, "trunc.pdf");
    System.IO.File.WriteAllText(trunc419, body.ToString().Replace("%%EOF", "%%E"));
    Assertion.True(!DwgToPdf.PdfContentCheck.CheckLevel(trunc419, 841, 594, 1, out qr, 5000), "v4.19 quality low rejects truncated pdf");

    // 关档对不存在的文件也直接放行（零 IO 语义）
    Assertion.True(DwgToPdf.PdfContentCheck.CheckLevel(System.IO.Path.Combine(qcDir, "nope.pdf"), 841, 594, 0, out qr, 5000),
        "v4.19 quality off returns true without touching disk");
}
finally
{
    try { System.IO.Directory.Delete(qcDir, true); } catch { }
}

// 迁移：revision 3 → 4（质检落「关」、合并会话开），且 rev4 的配置不再被覆盖
string v3Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
    "dwg2pdf_v3_" + System.Guid.NewGuid().ToString("N") + ".json");
System.IO.File.WriteAllText(v3Path,
    "{\"SettingsRevision\":3,\"QualityCheck\":true,\"QualityMinFileSizeBytes\":8192,\"LastOutputDir\":\"D:/keep3\"}");
try
{
    var v3 = DwgToPdf.Batch.AppSettings.Load(v3Path);
    Assertion.True(v3.SettingsRevision == DwgToPdf.Batch.AppSettings.SettingsRevisionCurrent,
        "v4.19 rev3 revision bumped to current", v3.SettingsRevision.ToString());
    Assertion.True(v3.QualityCheckLevel == DwgToPdf.Batch.AppSettings.QualityLevelOff, "v4.19 rev3 quality level migrated to off");
    Assertion.True(v3.QualityMinFileSizeBytes == 8192 && v3.LastOutputDir == "D:/keep3", "v4.19 rev3 keeps user values");

    v3.QualityCheckLevel = DwgToPdf.Batch.AppSettings.QualityLevelHigh;
    v3.Save(v3Path);   // 必须显式给路径：Save() 无参等于写用户真实 settings.json（自测绝不能碰）
    // v4.19 修订九：旧配置里的 "MergeSession":false 必须被忽略（不再落盘、不再读回）
    Assertion.True(!System.IO.File.ReadAllText(v3Path).Contains("\"MergeSession\""),
        "v4.19r9 merge session key no longer written");
    var v3again = DwgToPdf.Batch.AppSettings.Load(v3Path);
    Assertion.True(v3again.QualityCheckLevel == DwgToPdf.Batch.AppSettings.QualityLevelHigh,
        "v4.19 rev4 user-tuned quality survives reload");
}
finally
{
    try { System.IO.File.Delete(v3Path); } catch { }
}

// 图框缓存：全局路径在 %APPDATA%\DwgToPdf\cache，Save 走合并语义
Assertion.True(DwgToPdf.Batch.FrameCache.GlobalPath.EndsWith(
        System.IO.Path.Combine("DwgToPdf", "cache", "frame_cache.json"), System.StringComparison.OrdinalIgnoreCase),
    "v4.19 frame cache path under APPDATA", DwgToPdf.Batch.FrameCache.GlobalPath);
string cacheDir419 = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "dwg2pdf_cache_" + System.Guid.NewGuid().ToString("N"));
try
{
    var e1 = new DwgToPdf.Batch.FrameCache.Entry { Path = "C:/a/one.dwg", Length = 1, MtimeUtc = 1, MaxX = 100, MaxY = 50 };
    var e2 = new DwgToPdf.Batch.FrameCache.Entry { Path = "C:/a/two.dwg", Length = 2, MtimeUtc = 2, MaxX = 200, MaxY = 100 };
    DwgToPdf.Batch.FrameCache.Save(cacheDir419, new System.Collections.Generic.List<DwgToPdf.Batch.FrameCache.Entry> { e1 });
    DwgToPdf.Batch.FrameCache.Save(cacheDir419, new System.Collections.Generic.List<DwgToPdf.Batch.FrameCache.Entry> { e2 });
    var entries419 = DwgToPdf.Batch.FrameCache.LoadEntries(cacheDir419);
    Assertion.True(entries419.Count == 2, "v4.19 cache save merges instead of wiping", entries419.Count.ToString());
    Assertion.True(entries419.TrueForAll(x => x.LastUsedUtc > 0), "v4.19 cache entries get lru stamp");
}
finally
{
    try { System.IO.Directory.Delete(cacheDir419, true); } catch { }
}

// 单会话脚本：必须加载两版识别 lsp + plotdirect，并一次 pd-try 完成（含 QUIT/Y 不写回源图）
string mgScr = DwgToPdf.Batch.MergedPlotSession.BuildScript(
    System.IO.Path.Combine(System.IO.Path.GetTempPath(), "o.txt"), "DWG TO PDF.pc3", "monochrome.ctb", 10.0, "1", "0", false, true);
Assertion.True(mgScr.Contains("(pd-try") && mgScr.Contains("plotdirect.lsp"), "v4.19 merged script calls pd-try");
Assertion.True(mgScr.Contains("extframe_company.lsp") && mgScr.Contains("extframe.lsp"), "v4.19 merged script loads both extractors");
Assertion.True(mgScr.Contains("DWG TO PDF.pc3") && mgScr.Contains("monochrome.ctb"), "v4.19 merged script carries plotter/ctb");
Assertion.True(mgScr.TrimEnd().EndsWith("Y"), "v4.19 merged script answers QUIT with Y (never writes source dwg)");
Assertion.True(mgScr.Contains("\"1\" \"0\" 0 1"), "v4.19 merged script passes blockflag/extra/lineweight/company");

// ---- v4.19 修订版：动态并发（加权槽位）+ COM 超时窗口修复 ----
int cpuN = Environment.ProcessorCount;
Assertion.True(DwgToPdf.Batch.SmartConcurrency.PlotSlots(int.MaxValue) == Math.Min(cpuN, 16), "v4.19r slots 充足→min(cpu,16)");
Assertion.True(DwgToPdf.Batch.SmartConcurrency.PlotSlots(3) == Math.Min(cpuN, Math.Min(3, 16)), "v4.19r slots 文件数3→3");
Assertion.True(DwgToPdf.Batch.SmartConcurrency.HeavyWeight(16) == 2, "v4.19r 16 槽 → 大图纸权 2（等效 8 路）");
Assertion.True(DwgToPdf.Batch.SmartConcurrency.HeavyWeight(8) == 1, "v4.19r 8 槽 → 大图纸权 1（等价旧行为）");
Assertion.True(DwgToPdf.Batch.SmartConcurrency.HeavyWeight(12) == 2, "v4.19r 12 槽 → 大图纸权 2");
Assertion.True(DwgToPdf.Batch.SmartConcurrency.HeavyWeight(1) == 1, "v4.19r 单槽 → 权 1");
Assertion.True(DwgToPdf.Batch.SmartConcurrency.HeavyThresholdBytes() == 524288L, "v4.19r 大小图纸阈值 = 0.5MB");

string gateTmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "gate_" + Guid.NewGuid().ToString("N"));
System.IO.Directory.CreateDirectory(gateTmp);
try
{
    string smallDwg = System.IO.Path.Combine(gateTmp, "s.dwg");
    string bigDwg = System.IO.Path.Combine(gateTmp, "b.dwg");
    System.IO.File.WriteAllBytes(smallDwg, new byte[1024]);
    System.IO.File.WriteAllBytes(bigDwg, new byte[600 * 1024]);
    Assertion.True(DwgToPdf.Batch.SmartConcurrency.SlotWeight(smallDwg) == 1, "v4.19r 小图纸占 1 槽");
    Assertion.True(DwgToPdf.Batch.SmartConcurrency.SlotWeight(bigDwg) == 2, "v4.19r 大图纸占 2 槽");
    Assertion.True(DwgToPdf.Batch.SmartConcurrency.SlotWeight(bigDwg, 1) == 1, "v4.19r 权重1时不区分大小");
    Assertion.True(DwgToPdf.Batch.SmartConcurrency.SlotWeight(null) == 1, "v4.19r 空路径不惩罚→1 槽");
}
finally
{
    try { System.IO.Directory.Delete(gateTmp, true); } catch { }
}

var gate = new DwgToPdf.Batch.WeightedGate(16);
int gateGot = 0;
for (int i = 0; i < 16; i++) if (gate.Acquire(1, delegate { return false; })) gateGot++;
Assertion.True(gateGot == 16 && gate.Used == 16, "v4.19r 小图纸可吃满 16 槽");
Assertion.True(!gate.Acquire(1, delegate { return true; }), "v4.19r 槽满时取消→立即返回 false");
Assertion.True(gate.Used == 16, "v4.19r 未拿到槽不改变占用");
gate.Release(16);
Assertion.True(gate.Used == 0, "v4.19r 归还后占用归零");
bool big1 = gate.Acquire(8, delegate { return false; });
bool big2 = gate.Acquire(8, delegate { return false; });
Assertion.True(big1 && big2 && gate.Used == 16, "v4.19r 两个大任务占满 16 槽（等效 2 个权重8）");
Assertion.True(gate.PeakUsed == 16, "v4.19r 峰值占用被记录");
gate.Release(8); gate.Release(8);
Assertion.True(gate.Used == 0, "v4.19r 大任务归还后占用归零");
var tiny = new DwgToPdf.Batch.WeightedGate(2);
Assertion.True(tiny.Slots == 2 && tiny.Acquire(9, delegate { return false; }), "v4.19r 权重超总槽被截断而非死锁");
tiny.Release(9);
Assertion.True(tiny.Used == 0, "v4.19r 截断权重按截断值归还");
Assertion.True(DwgToPdf.Batch.ComStarter.OwnedPidWindowMs == 30000, "v4.19r COM 归属捕获窗口 30s（硬超时不再静默失效）");

// ---- v4.19 修订十：COM 自愈与熔断（同事现场：80040154/80080005 与 RPC 服务器不可用）----
Assertion.True(DwgToPdf.Batch.ComRepair.FromHResult(unchecked((int)0x80040154u)) == DwgToPdf.Batch.ComFault.ClassNotRegistered,
    "v4.19q 80040154 → 类未注册");
Assertion.True(DwgToPdf.Batch.ComRepair.FromHResult(unchecked((int)0x80080005u)) == DwgToPdf.Batch.ComFault.ServerExecFailure,
    "v4.19q 80080005 → 服务端启动失败");
Assertion.True(DwgToPdf.Batch.ComRepair.FromHResult(unchecked((int)0x800706BAu)) == DwgToPdf.Batch.ComFault.RpcUnavailable,
    "v4.19q 800706BA → RPC 服务器不可用");
Assertion.True(DwgToPdf.Batch.ComRepair.FromHResult(unchecked((int)0x800706BEu)) == DwgToPdf.Batch.ComFault.RpcUnavailable,
    "v4.19q 800706BE → RPC 调用失败");
Assertion.True(DwgToPdf.Batch.ComRepair.FromHResult(unchecked((int)0x80004005u)) == DwgToPdf.Batch.ComFault.Other,
    "v4.19q 普通 COM 失败不误判为通道故障");
Assertion.True(DwgToPdf.Batch.ComRepair.ClassifyText("创建实例失败（异常来自 HRESULT:0x80040154 (REGDB_E_CLASSNOTREG)）")
    == DwgToPdf.Batch.ComFault.ClassNotRegistered, "v4.19q 文案里的 0x80040154 能认出来");
Assertion.True(DwgToPdf.Batch.ComRepair.ClassifyText("原因是出现以下错误: 80080005") == DwgToPdf.Batch.ComFault.ServerExecFailure,
    "v4.19q 无 0x 前缀的 80080005 也能认出来");
Assertion.True(DwgToPdf.Batch.ComRepair.ClassifyText("RPC 服务器不可用。 (异常来自 HRESULT:0x800706BA)")
    == DwgToPdf.Batch.ComFault.RpcUnavailable, "v4.19q RPC 服务器不可用 → RpcUnavailable");
Assertion.True(DwgToPdf.Batch.ComRepair.ClassifyText("RPC server is unavailable.") == DwgToPdf.Batch.ComFault.RpcUnavailable,
    "v4.19q 英文文案兜底");
Assertion.True(DwgToPdf.Batch.ComRepair.ClassifyText("图纸未生成 PDF") == DwgToPdf.Batch.ComFault.Other,
    "v4.19q 普通出图失败不误判（不得熔断 COM）");
Assertion.True(DwgToPdf.Batch.ComRepair.IsRegistrationFault(DwgToPdf.Batch.ComFault.ClassNotRegistered)
    && DwgToPdf.Batch.ComRepair.IsRegistrationFault(DwgToPdf.Batch.ComFault.ServerExecFailure)
    && !DwgToPdf.Batch.ComRepair.IsRegistrationFault(DwgToPdf.Batch.ComFault.RpcUnavailable),
    "v4.19q 只有注册类故障才走 /regserver");
Assertion.True(DwgToPdf.Batch.ComRepair.Name(DwgToPdf.Batch.ComFault.RpcUnavailable).Contains("RPC"),
    "v4.19q 故障名可读（日志/界面直接展示）");
Assertion.True(DwgToPdf.Batch.ComRepair.ExeFromCommand("\"C:\\Program Files\\Autodesk\\AutoCAD 2024\\acad.exe\" /regserver")
    == "C:\\Program Files\\Autodesk\\AutoCAD 2024\\acad.exe", "v4.19q 带引号的 LocalServer32 能取出 exe");
Assertion.True(DwgToPdf.Batch.ComRepair.ExeFromCommand("C:\\ACAD\\acad.exe /nologo") == "C:\\ACAD\\acad.exe",
    "v4.19q 不带引号的 LocalServer32 也能取出 exe");
Assertion.True(DwgToPdf.Batch.ComRepair.RepairsPerRun == 1 && DwgToPdf.Batch.ComRepair.RepairBudgetMs == 60000,
    "v4.19q 自愈每批 1 次、预算 60s（防逐张白等）");
Assertion.True(DwgToPdf.Batch.ComRepair.AttachWaitMs == 40000, "v4.19q 启动后等 ROT 的上限 40s（覆盖冷启）");
Assertion.True(DwgToPdf.Batch.ComRepair.BudgetAvailable, "v4.19q 新一批自愈预算是可用的");
var candidates = DwgToPdf.Batch.ComStarter.Candidates;
bool has2024 = false;
foreach (string pid in candidates) if (pid == "AutoCAD.Application.24.3") has2024 = true;
Assertion.True(has2024 && candidates[candidates.Count - 1] == "AutoCAD.Application",
    "v4.19q 候选 ProgID 含 2024(24.3)，通用 ProgID 仍是最后兜底");
Assertion.True(DwgToPdf.Batch.ComRepair.Diagnose().Contains("acad.exe:"),
    "v4.19q 诊断文本自包含（可直接贴给同事排查）");
var circuit = new DwgToPdf.Batch.ComCircuit();
Assertion.True(!circuit.Disabled && circuit.ConsecutiveFailures == 0, "v4.19q 熔断器初始可用");
Assertion.True(!circuit.RecordFailure() && !circuit.Disabled, "v4.19q 第 1 次失败不熔断（可能只是偶发）");
Assertion.True(circuit.RecordFailure() && circuit.Disabled, "v4.19q 连续 2 次失败 → 本批停用 COM");
Assertion.True(DwgToPdf.Batch.ComCircuit.ShouldDisable(1) == false && DwgToPdf.Batch.ComCircuit.ShouldDisable(2),
    "v4.19q 熔断阈值 = 2");
circuit.RecordFailure();
Assertion.True(circuit.ConsecutiveFailures == 3, "v4.19q 熔断后计数仍累计（日志可看出严重程度）");
circuit.RecordSuccess();
Assertion.True(circuit.ConsecutiveFailures == 0, "v4.19q 成功一次即清零（健康环境不受影响）");
circuit.Reset();
Assertion.True(!circuit.Disabled && circuit.ConsecutiveFailures == 0, "v4.19q 新一批重置熔断");
        }

        private static void TestFrameTemplateLibrary()
        {
            var lib = new DwgToPdf.Batch.FrameTemplateLibrary();
            lib.Entries.Add(new DwgToPdf.Batch.FrameTemplateLibrary.Entry { PaperSize = "A2", FrameLayer = "图层图框", BoxW = 594, BoxH = 420, Source = "a.dwg" });
            var hit = lib.Match(593.99, 420.01, null, 0.75);
            Assertion.True(hit != null && hit.PaperSize == "A2", "lib match within tol");
            Assertion.True(lib.Match(500.0, 300.0, null, 0.75) == null, "lib no match over tol");
            Assertion.True(DwgToPdf.Batch.FrameTemplateLibrary.InferPaper(1189.0, 841.0) == "A0", "infer A0");
            Assertion.True(DwgToPdf.Batch.FrameTemplateLibrary.InferPaper(296.72, 209.80) == "A4", "infer A4(线束)");
            Assertion.True(DwgToPdf.Batch.FrameTemplateLibrary.InferPaper(100.0, 50.0) == null, "infer out-of-range null");
            string json = lib.Serialize();
            Assertion.True(json.Contains("\"paper\":\"A2\""), "serialize contains paper");
            var lib2 = DwgToPdf.Batch.FrameTemplateLibrary.Deserialize(json);
            Assertion.True(lib2.Entries.Count == 1, "deserialize count");
            Assertion.Near(lib2.Entries[0].BoxW, 594.0, 1e-9, "deserialize w");
            Assertion.Near(lib2.Entries[0].BoxH, 420.0, 1e-9, "deserialize h");
            Assertion.True(lib2.Entries[0].PaperSize == "A2", "deserialize paper");
            var lib3 = DwgToPdf.Batch.FrameTemplateLibrary.Deserialize("###corrupt###");
            Assertion.True(lib3.Entries.Count == 0, "deserialize corrupt ok");
        }

        private static void RunSelfCheck()
        {
            var result = DwgToPdf.Batch.EnvironmentSelfCheck.Run();
            Console.WriteLine("[SELFCHECK] " + result);
            Console.WriteLine(DwgToPdf.Batch.EnvironmentSelfCheck.LastDetails);
            Assertion.True(result == DwgToPdf.Batch.EnvironmentSelfCheck.Result.Ok
                || result == DwgToPdf.Batch.EnvironmentSelfCheck.Result.Repaired
                || result == DwgToPdf.Batch.EnvironmentSelfCheck.Result.Warning,
                "selfcheck: environment usable (" + result + ")");
        }

        private static void RunProbeRasterMedia()
        {
            string cfg = DwgToPdf.Batch.RasterPlotterFactory.TemplateFileName;
            var names = new[]{
                "ISO_full_bleed_A4_(210.00_x_297.00_MM)","ISO_full_bleed_A3_(297.00_x_420.00_MM)",
                "ISO_full_bleed_A2_(420.00_x_594.00_MM)","ISO_full_bleed_A1_(594.00_x_841.00_MM)",
                "ISO_full_bleed_A0_(841.00_x_1189.00_MM)","ISO_full_bleed_2A0_(1189.00_x_1682.00_MM)",
                "ISO_full_bleed_4A0_(1682.00_x_2378.00_MM)"
            };
            DwgToPdf.Batch.OleMsgFilter.Install();
            var before = DwgToPdf.Batch.ComStarter.AcadProcessIds();
            object app = null; bool own = false;
            try { app = DwgToPdf.Batch.ComStarter.StartNewInstance(); own = DwgToPdf.Batch.ComStarter.HasNewAcadProcess(before, 4000); }
            catch (Exception ex) { Console.WriteLine("probe failed to start acad: " + ex.Message); return; }
            try
            {
                var docs = new DwgToPdf.Batch.Late(new DwgToPdf.Batch.Late(app).Get("Documents"));
                object doc = null;
                try
                {
                    doc = docs.Call("Open", @"E:\Dwg To Pdf 工具\公司图纸模板\图纸图框模板_A2尺寸_A1版本 20260823.dwg", false);
                    var d = new DwgToPdf.Batch.Late(doc);
                    var layouts = new DwgToPdf.Batch.Late(d.Get("Layouts"));
                    var model = new DwgToPdf.Batch.Late(layouts.GetAt("Item", "Model"));
                    d.Set("ActiveLayout", model.Raw);
                    model.Set("ConfigName", cfg);
                    foreach (var n in names)
                    {
                        try { model.Set("CanonicalMediaName", n); Console.WriteLine("SUPPORTED: " + n); }
                        catch (Exception exN) { Console.WriteLine("UNSUPPORTED: " + n + " -> " + exN.Message); }
                    }
                }
                finally { if (doc != null) { try { new DwgToPdf.Batch.Late(doc).Call("Close", false); } catch { } } }
            }
            finally
            {
                if (own && app != null) { try { new DwgToPdf.Batch.Late(app).Call("Quit"); } catch { } try { System.Runtime.InteropServices.Marshal.ReleaseComObject(app); } catch { } }
            }
        }

        // ---- v4.15：秒级单元断言（纯函数；不启动 AutoCAD，秒级完成） ----
        private static void RunUnit()
        {
            // 1) RunPolicy：瞬态类失败重试判定（只重试可能自己好起来的；必然复现的不重试）
            Assertion.True(!DwgToPdf.Batch.RunPolicy.ShouldRetryAfterBatch("图框问题：未识别到正规图框"), "retry: frame problem not retried");
            Assertion.True(!DwgToPdf.Batch.RunPolicy.ShouldRetryAfterBatch("无图框数据"), "retry: no-frame not retried");
            Assertion.True(!DwgToPdf.Batch.RunPolicy.ShouldRetryAfterBatch("已生成 PDF 但内容为空白（该图纸可能无法按当前方式出图，请人工检查）"), "retry: blank pdf not retried");
            Assertion.True(!DwgToPdf.Batch.RunPolicy.ShouldRetryAfterBatch("质量核查: PDF 内容流过空（累计 12 bytes）"), "retry: quality fail not retried");
            Assertion.True(DwgToPdf.Batch.RunPolicy.ShouldRetryAfterBatch("未能找到路径中的某个部分。"), "retry: path race retried");
            Assertion.True(DwgToPdf.Batch.RunPolicy.ShouldRetryAfterBatch("Core Console 出图失败(出图会话超时(>/240s))"), "retry: session timeout retried");
            Assertion.True(DwgToPdf.Batch.RunPolicy.ShouldRetryAfterBatch("参数错误。 (异常来自 HRESULT:0x80070057 (E_INVALIDARG))"), "retry: E_INVALIDARG retried");
            Assertion.True(!DwgToPdf.Batch.RunPolicy.ShouldRetryAfterBatch(""), "retry: empty reason not retried");
            // 注入式扩展关键词（诊断钩子）
            System.Environment.SetEnvironmentVariable("DWGTOPDF_RETRY_EXTRA", "图形文件无效,我的自定义");
            Assertion.True(DwgToPdf.Batch.RunPolicy.ShouldRetryAfterBatch("图形文件无效"), "retry: extra pattern works");
            System.Environment.SetEnvironmentVariable("DWGTOPDF_RETRY_EXTRA", null);
            System.Environment.SetEnvironmentVariable("DWGTOPDF_NO_RETRY", "1");
            Assertion.True(!DwgToPdf.Batch.RunPolicy.AutoRetryEnabled(), "retry: switch off honored");
            System.Environment.SetEnvironmentVariable("DWGTOPDF_NO_RETRY", null);
            Assertion.True(DwgToPdf.Batch.RunPolicy.AutoRetryEnabled(), "retry: switch on by default");

            // 2) PrintQuality.UseRasterBoost：只有"真光栅且无缺失图"才走高清
            Assertion.True(!DwgToPdf.Batch.PrintQuality.UseRasterBoost(0, 0, 2400), "boost: no raster -> off");
            Assertion.True(!DwgToPdf.Batch.PrintQuality.UseRasterBoost(1, 1, 2400), "boost: missing external image -> off");
            Assertion.True(!DwgToPdf.Batch.PrintQuality.UseRasterBoost(1, 0, 0), "boost: dpi off -> off");
            Assertion.True(DwgToPdf.Batch.PrintQuality.UseRasterBoost(1, 0, 2400), "boost: raster+ok -> on");
            Assertion.True(DwgToPdf.Batch.PrintQuality.UseRasterBoost(3, 0, 1200), "boost: 1200 works");

            // 3) 并发夹紧（环境变量已清理，取默认上限）
            Assertion.True(DwgToPdf.Batch.SmartConcurrency.PlotWorkers(0) >= 1, "concurrency: plot min 1");
            Assertion.True(DwgToPdf.Batch.SmartConcurrency.PlotWorkers(1000) <= 8, "concurrency: plot capped at 8");
            Assertion.True(DwgToPdf.Batch.SmartConcurrency.PrepWorkers(1000) <= 4, "concurrency: prep capped at 4");

            // 4) FrameExtractor.ParseResult：IMG / IMGR 行解析
            string tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "unit_ef_" + System.Guid.NewGuid().ToString("N") + ".txt");
            try
            {
                System.IO.File.WriteAllText(tmp, "100 100 1389 941|图层图框|auto\nIMG|7\nIMGR|3|2\n", System.Text.Encoding.GetEncoding(936));
                var box = DwgToPdf.Batch.FrameExtractor.ParseResult(tmp, "x.dwg");
                Assertion.True(box != null, "parse: box parsed");
                if (box != null)
                {
                    Assertion.True(box.ImageCount == 7, "parse: IMG total = 7, got " + box.ImageCount);
                    Assertion.True(box.RasterCount == 3, "parse: IMGR raster = 3, got " + box.RasterCount);
                    Assertion.True(box.RasterMissingCount == 2, "parse: IMGR missing = 2, got " + box.RasterMissingCount);
                    Assertion.True(Math.Abs(box.Width - 1289.0) < 0.001 && Math.Abs(box.Height - 841.0) < 0.001, "parse: box size");
                }
            }
            finally { try { System.IO.File.Delete(tmp); } catch { } }

            // 4.5) LogFollowPolicy：日志"跟随滚动"策略（用户上翻时不得把视图拽回底部）
            Assertion.True(DwgToPdf.Batch.LogFollowPolicy.ShouldAutoScroll(true, 100, 100), "logfollow: at bottom -> follow");
            Assertion.True(DwgToPdf.Batch.LogFollowPolicy.ShouldAutoScroll(true, 99, 100), "logfollow: near bottom -> follow");
            Assertion.True(!DwgToPdf.Batch.LogFollowPolicy.ShouldAutoScroll(true, 40, 100), "logfollow: scrolled up -> pause");
            Assertion.True(!DwgToPdf.Batch.LogFollowPolicy.ShouldAutoScroll(false, 100, 100), "logfollow: unchecked -> no follow");
            Assertion.True(!DwgToPdf.Batch.LogFollowPolicy.ShouldAutoScroll(false, 40, 100), "logfollow: unchecked+up -> no follow");

            // 5) RunHistory.Fingerprint：与顺序无关、与内容相关
            var setA = new System.Collections.Generic.List<string> { @"C:\a\1.dwg", @"C:\b\2.dwg" };
            var setB = new System.Collections.Generic.List<string> { @"D:\z\2.dwg", @"D:\y\1.dwg" };
            var setC = new System.Collections.Generic.List<string> { @"C:\a\1.dwg", @"C:\b\3.dwg" };
            string fa = DwgToPdf.Batch.RunHistory.Fingerprint(setA);
            Assertion.True(fa == DwgToPdf.Batch.RunHistory.Fingerprint(setB), "fingerprint: order/path independent");
            Assertion.True(fa != DwgToPdf.Batch.RunHistory.Fingerprint(setC), "fingerprint: content sensitive");
            Assertion.True(fa.Length == 8, "fingerprint: 8 chars");

            // 6) PdfContentCheck：空白页/体积过小判定（合成 PDF 文本，不启动 AutoCAD）
            string pdfTiny = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "unit_tiny_" + System.Guid.NewGuid().ToString("N") + ".pdf");
            try
            {
                System.IO.File.WriteAllText(pdfTiny, "%PDF-1.7\n1 0 obj\n<< /Length 21 >>\nstream\nx\nendstream\nendobj\n/MediaBox [0 0 3370 4768]\n");
                string why;
                bool ok = DwgToPdf.PdfContentCheck.Check(pdfTiny, 1189, 1682, out why, 10000);
                Assertion.True(!ok, "pdfcheck: tiny blank rejected");
                Assertion.True(!string.IsNullOrEmpty(why), "pdfcheck: reason given");
            }
            finally { try { System.IO.File.Delete(pdfTiny); } catch { } }

            // 6b) v4.17 质量审查加严（补漏判）：合成 PDF 断言，不启动 AutoCAD
            string qcDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "unit_qc_" + System.Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(qcDir);
            try
            {
                string filler = new string(' ', 3000); // 补足文件体积（≥ 纸型估算阈值），排除维度①干扰
                string why2;
                // (a) 正常 PDF：纸型正确 + 内容流达标 + 尾部 %%EOF → 通过
                string okPdf = System.IO.Path.Combine(qcDir, "ok.pdf");
                System.IO.File.WriteAllText(okPdf,
                    "%PDF-1.7\n1 0 obj\n<< /Length 3000 >>\nstream\n" + filler + "\nendstream\nendobj\n"
                    + "/MediaBox [0 0 595.28 841.89]\n%%EOF\n");
                Assertion.True(DwgToPdf.PdfContentCheck.Check(okPdf, 297, 210, out why2), "v4.17 pdfcheck: 正常 PDF 通过", why2);
                // (b) 完全无内容流（contentLen==0）：v4.17 前被 "contentLen > 0 &&" 漏判放行 → 现必须判失败
                string noStreamPdf = System.IO.Path.Combine(qcDir, "nostream.pdf");
                System.IO.File.WriteAllText(noStreamPdf,
                    "%PDF-1.7\n" + filler + "\n/MediaBox [0 0 595.28 841.89]\n%%EOF\n");
                Assertion.True(!DwgToPdf.PdfContentCheck.Check(noStreamPdf, 297, 210, out why2), "v4.17 pdfcheck: 无内容流判失败");
                Assertion.True(why2 != null && why2.Contains("内容流"), "v4.17 pdfcheck: 无内容流 reason 命中", why2);
                // (c) 长边对、短边严重不符（1189×400mm vs 期望 1189×841mm）：v4.17 前只比长边会漏判 → 现必须判失败
                string shortBadPdf = System.IO.Path.Combine(qcDir, "shortbad.pdf");
                System.IO.File.WriteAllText(shortBadPdf,
                    "%PDF-1.7\n1 0 obj\n<< /Length 3000 >>\nstream\n" + filler + "\nendstream\nendobj\n"
                    + "/MediaBox [0 0 1133.9 3369.4]\n%%EOF\n");
                Assertion.True(!DwgToPdf.PdfContentCheck.Check(shortBadPdf, 1189, 841, out why2), "v4.17 pdfcheck: 短边不符判失败");
                Assertion.True(why2 != null && why2.Contains("页尺寸"), "v4.17 pdfcheck: 短边不符 reason 命中", why2);
                // (d) 缺 %%EOF（写盘中断/截断）：现必须判失败
                string truncPdf = System.IO.Path.Combine(qcDir, "trunc.pdf");
                System.IO.File.WriteAllText(truncPdf,
                    "%PDF-1.7\n1 0 obj\n<< /Length 3000 >>\nstream\n" + filler + "\nendstream\nendobj\n"
                    + "/MediaBox [0 0 595.28 841.89]\n");
                Assertion.True(!DwgToPdf.PdfContentCheck.Check(truncPdf, 297, 210, out why2), "v4.17 pdfcheck: 缺 %%EOF 判失败");
                Assertion.True(why2 != null && why2.Contains("%%EOF"), "v4.17 pdfcheck: 截断 reason 命中", why2);
            }
            finally { try { System.IO.Directory.Delete(qcDir, true); } catch { } }

            // 6c) v4.17 RECT4_OUT 成因区分：并排多张图纸 vs 普通离群实体（提示文案断言）
            var mbMulti = new DwgToPdf.Batch.FrameBox
            {
                Source = "RECT4_OUT", MinX = 0, MinY = 0, MaxX = 2541, MaxY = 841,
                Extent = new double[] { 0, 0, 3910, 845 }
            };
            bool okMulti = DwgToPdf.Batch.FrameValidator.IsAcceptable(mbMulti, out string mWhy);
            Assertion.True(!okMulti && mWhy.Contains("多张图纸"), "v4.17 RECT4_OUT 并排多张图纸提示", mWhy);
            var mbMulti2 = new DwgToPdf.Batch.FrameBox
            {
                Source = "RECT4_OUT", MinX = 0, MinY = 0, MaxX = 1315, MaxY = 841,
                Extent = new double[] { 0, 0, 3805, 849 }
            };
            bool okMulti2 = DwgToPdf.Batch.FrameValidator.IsAcceptable(mbMulti2, out string mWhy2);
            Assertion.True(!okMulti2 && mWhy2.Contains("多张图纸"), "v4.17 RECT4_OUT 并排多张图纸提示(H77_RE)", mWhy2);
            var mbOutlier = new DwgToPdf.Batch.FrameBox
            {
                Source = "RECT4_OUT", MinX = 0, MinY = 0, MaxX = 1189, MaxY = 841,
                Extent = new double[] { 0, 0, 1250, 900 }
            };
            bool okOut = DwgToPdf.Batch.FrameValidator.IsAcceptable(mbOutlier, out string oWhy);
            Assertion.True(!okOut && oWhy.Contains("离群实体"), "v4.17 RECT4_OUT 普通离群实体提示", oWhy);
            var mbNoExt = new DwgToPdf.Batch.FrameBox
            {
                Source = "RECT4_OUT", MinX = 0, MinY = 0, MaxX = 1189, MaxY = 841, Extent = null
            };
            bool okNoExt = DwgToPdf.Batch.FrameValidator.IsAcceptable(mbNoExt, out string nWhy);
            Assertion.True(!okNoExt && nWhy.Contains("离群实体"), "v4.17 RECT4_OUT 无全图范围回退普通提示", nWhy);

            // 6) EnvironmentSelfCheck：环境指纹稳定/变化、标记文件解析（纯函数，不启动 AutoCAD）
            string fpA = DwgToPdf.Batch.EnvironmentSelfCheck.FingerprintFromParts("os", "accore", "acad", "AutoCAD.Application");
            string fpB = DwgToPdf.Batch.EnvironmentSelfCheck.FingerprintFromParts("os", "accore", "acad", "AutoCAD.Application");
            string fpC = DwgToPdf.Batch.EnvironmentSelfCheck.FingerprintFromParts("os2", "accore", "acad", "AutoCAD.Application");
            Assertion.True(fpA == fpB && fpA != fpC, "selfcheck: fingerprint stable/change");
            Assertion.True(DwgToPdf.Batch.EnvironmentSelfCheck.ExtractFingerprint("time=x\r\nfingerprint=" + fpA + "\r\n") == fpA, "selfcheck: marker parse");
            Assertion.True(DwgToPdf.Batch.EnvironmentSelfCheck.ExtractFingerprint("2026-10-20 12:00:00") == null, "selfcheck: old marker invalid");

            Console.WriteLine("--unit 完成（纯函数断言，秒级）");
        }

        // ---- Task 10: 公司版冒烟 ----
        private static void RunCompanySmoke()
        {
            string exe = DwgToPdf.Batch.CoreConsoleLocator.FindAccoreConsole();
            Assertion.True(exe != null, "accoreconsole located");
            if (exe == null) return;
            string tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "st_cos_" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(tmp);
            var lib = new DwgToPdf.Batch.FrameTemplateLibrary();
            lib.BuildFromFolder(@"E:\Dwg To Pdf 工具\公司图纸模板", exe, tmp);
            Assertion.True(lib.Entries.Count >= 9, "company library built >=9, got " + lib.Entries.Count);
            string a2 = @"E:\Dwg To Pdf 工具\公司图纸模板\图纸图框模板_A2尺寸_A1版本 20260823.dwg";
            var ex2 = new DwgToPdf.Batch.FrameExtractor(exe);
            var frames = ex2.RunExtractCompany(new System.Collections.Generic.List<string> { a2 }, tmp, null, null);
            Assertion.True(frames.ContainsKey(a2), "company extract a2 frame");
            if (frames.TryGetValue(a2, out var b))
            {
                var hit = lib.Match(b.Width, b.Height, b.Layer, DwgToPdf.Batch.FrameTemplateLibrary.ToleranceMm);
                Assertion.True(hit != null && hit.PaperSize == "A2", "company match a2 -> A2, got " + (hit?.PaperSize ?? "null") + " w=" + b.Width + " h=" + b.Height);
            }
            try { System.IO.Directory.Delete(tmp, true); } catch { }
        }

        // ---- Task 11: 公司版 E2E 全链路 ----
        private static void RunE2ECompany()
        {
            string exe = DwgToPdf.Batch.CoreConsoleLocator.FindAccoreConsole();
            Assertion.True(exe != null, "accoreconsole located");
            if (exe == null) return;
            string tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "st_e2eco_" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(tmp);
            var files = new System.Collections.Generic.List<string>
            {
                @"E:\Dwg To Pdf 工具\公司图纸模板\图纸图框模板_A2尺寸_A1版本 20260823.dwg",
            };
            var engine = new DwgToPdf.Batch.ConverterEngine();
            var p = new System.Progress<DwgToPdf.Batch.ProgressUpdate>(u => { if (!string.IsNullOrEmpty(u.Note)) Console.WriteLine("    [进度] " + u.Note); });
            engine.RunFiles(files, tmp, p, false,
                new DwgToPdf.Batch.PrintOptions { Mode = DwgToPdf.Batch.ColorMode.Monochrome, EdgeMarginMm = 5.0 },
                new DwgToPdf.Batch.ConvertProfile { Mode = DwgToPdf.Batch.ConvertMode.Company });
            string[] pdfs = System.IO.Directory.GetFiles(FindPdfFolder(tmp) ?? tmp, "*.pdf");
            Assertion.True(pdfs.Length == 1, "e2e company produced 1 pdf, got " + pdfs.Length);
            if (pdfs.Length == 1)
            {
                // A2 模板图框 = 594.268 x 420.19（实测，比 A2 标称大 0.27/0.19mm）。
                // PageSpec 按"图框+2*5mm 边距"选纸：604.3 > 594 → 落到 A1（841x594），与 v3.0 语义一致。
                bool okb = QaPdf(pdfs[0], 841.0, 594.0);
                Assertion.True(okb, "e2e company pdf A1 (A2模板框+5mm边距)");
            }
            try { System.IO.Directory.Delete(tmp, true); } catch { }
        }

        // ---- Task 12: 生成公司图框标准库（交付物，--gen-library 供发布/重建） ----
        private static void RunGenLibrary()
        {
            string exe = DwgToPdf.Batch.CoreConsoleLocator.FindAccoreConsole();
            Assertion.True(exe != null, "accoreconsole located");
            if (exe == null) return;
            string tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "st_genlib_" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(tmp);
            var lib = new DwgToPdf.Batch.FrameTemplateLibrary();
            lib.BuildFromFolder(@"E:\Dwg To Pdf 工具\公司图纸模板", exe, tmp);
            string json = lib.Serialize();
            string target = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, DwgToPdf.Batch.FrameTemplateLibrary.FileName);
            System.IO.File.WriteAllText(target, json, System.Text.Encoding.UTF8);
            Console.WriteLine("[gen-library] entries=" + lib.Entries.Count + " -> " + target);
            Assertion.True(lib.Entries.Count >= 9, "library entries >=9, got " + lib.Entries.Count);
            Assertion.True(System.IO.File.Exists(target), "library json written");
            try { System.IO.Directory.Delete(tmp, true); } catch { }
        }

        /// <summary>v3.6 边距对比自测：--margin-compare &lt;src&gt; &lt;m1&gt; &lt;m2&gt; [outDir]。
        /// 同一张 dwg 用两个不同边距值各生成一张 PDF，对比输出。验证 PrintOptions.EdgeMarginMm
        /// 是否真影响 PDF（图框位置）。每次 RunFiles 走独立子目录避免预处理副本复用。</summary>
        private static void RunMarginCompare(string src, double m1, double m2, string outRoot)
        {
            if (!System.IO.File.Exists(src)) { Console.WriteLine("  [mc] 源 dwg 不存在: " + src); Assertion.True(false, "src exists", src); return; }
            string baseDir = string.IsNullOrEmpty(outRoot)
                ? System.IO.Path.Combine(System.IO.Path.GetTempPath(), "st_mc_" + Guid.NewGuid().ToString("N"))
                : outRoot;
            System.IO.Directory.CreateDirectory(baseDir);
            Console.WriteLine("边距对比: src=" + System.IO.Path.GetFileName(src) + ", m1=" + m1 + ", m2=" + m2);
            foreach (var m in new[] { m1, m2 })
            {
                string sub = System.IO.Path.Combine(baseDir, "m" + m.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture));
                System.IO.Directory.CreateDirectory(sub);
                var engine = new DwgToPdf.Batch.ConverterEngine();
                var sw = System.Diagnostics.Stopwatch.StartNew();
                var p = new System.Progress<DwgToPdf.Batch.ProgressUpdate>(u => { if (!string.IsNullOrEmpty(u.Note) && u.Note.Length < 120) Console.WriteLine("    [m" + m + "] " + u.Note); });
                engine.RunFiles(new System.Collections.Generic.List<string> { src }, sub, p, false,
                    new DwgToPdf.Batch.PrintOptions { Mode = DwgToPdf.Batch.ColorMode.Monochrome, EdgeMarginMm = m });
                sw.Stop();
                int n = System.IO.Directory.GetFiles(FindPdfFolder(sub) ?? sub, "*.pdf").Length;
                Console.WriteLine("  margin=" + m + ": PDF=" + n + ", 用时=" + sw.Elapsed.TotalSeconds.ToString("0.0") + "s");
            }
            Console.WriteLine("对比目录: " + baseDir);
            Assertion.True(true, "margin compare done");
        }

        /// <summary>v4.17 修订三：定位输出文件夹下真正存放 PDF 的子文件夹。
        /// PDF 子文件夹名不再固定为 "PDF文件"，而是每轮按模板展开（默认 PDF-HH:mm:ss，
        /// 同名再加 -2/-3）。自测里所有"数 PDF"的位置都必须动态定位，不能再拼固定名。
        /// 规则：根下直接有 PDF（扁平输出）→ 返回根；否则取"含 PDF 的子目录"中创建时间最新的一个
        /// （一轮转换通常只有一个子目录）。找不到返回 null。</summary>
        private static string FindPdfFolder(string outDir)
        {
            try
            {
                if (string.IsNullOrEmpty(outDir) || !System.IO.Directory.Exists(outDir)) return null;
                if (System.IO.Directory.GetFiles(outDir, "*.pdf").Length > 0) return outDir;
                string best = null;
                System.DateTime bestT = System.DateTime.MinValue;
                foreach (string d in System.IO.Directory.GetDirectories(outDir))
                {
                    if (System.IO.Directory.GetFiles(d, "*.pdf").Length == 0) continue;
                    System.DateTime t = System.IO.Directory.GetCreationTimeUtc(d);
                    if (best == null || t >= bestT) { best = d; bestT = t; }
                }
                return best;
            }
            catch { return null; }
        }

        /// <summary>v4.17 修订三：枚举输出文件夹下所有 PDF（含子目录），用于"运行前"快照。</summary>
        private static System.Collections.Generic.List<string> AllPdfsUnder(string outDir)
        {
            try
            {
                if (string.IsNullOrEmpty(outDir) || !System.IO.Directory.Exists(outDir))
                    return new System.Collections.Generic.List<string>();
                return new System.Collections.Generic.List<string>(
                    System.IO.Directory.GetFiles(outDir, "*.pdf", System.IO.SearchOption.AllDirectories));
            }
            catch { return new System.Collections.Generic.List<string>(); }
        }

        /// <summary>v4.17 修订三：PDF 子文件夹名模板展开 + 同名去重（ResolvePdfSubFolder）。
        /// 覆盖用户明确约定的三条语义：
        ///   ① 默认模板 "PDF-HH.mm.ss" 按**开始转换时刻**展开（不是结束时刻）；
        ///   ② 目标名已存在（含空文件夹）时追加 "-2"/"-3"，绝不与已有批合并；
        ///   ③ 模板含 Windows 非法字符 / 全空白时回落，不产生非法路径。</summary>
        /// <summary>v4.17 修订三 需求①：二次点击转换时，上一批已成功的图纸不得再次参与打印。
        /// 用户明确要求：“默认跳过，不需要在设置里面添加”——即无开关、无设置项，
        /// 本轮只转换尚未成功的文件（待处理/失败/取消）。</summary>
        private static void TestFilterTodoFiles()
        {
            var files = new List<string> { "a.dwg", "b.dwg", "c.dwg", "d.dwg" };
            // 场景1：典型用户操作序列 —— 第一批 a/b 成功，第二批新增 c/d，再点转换
            var st = new Dictionary<string, DwgToPdf.Batch.ItemStatus>(StringComparer.OrdinalIgnoreCase)
            {
                { "a.dwg", DwgToPdf.Batch.ItemStatus.Success },
                { "b.dwg", DwgToPdf.Batch.ItemStatus.Success }
            };
            List<string> todo = DwgToPdf.Batch.RunSelection.FilterTodoFiles(files, p => st.TryGetValue(p, out var s) ? s : DwgToPdf.Batch.ItemStatus.Pending, out int done1);
            Assertion.True(done1 == 2, "v4.17 修订三 需求① 已成功 2 个被计入跳过数", "done=" + done1);
            Assertion.True(todo.Count == 2 && todo[0] == "c.dwg" && todo[1] == "d.dwg",
                "v4.17 修订三 需求① 只转换新增的 c/d（上一批不重打）", string.Join(",", todo));
            // 场景2：全部成功 → todo 为空（Start() 换提示“本轮没有要转换的文件”，不担心仍然跑空轮引擎）
            var allOk = new Dictionary<string, DwgToPdf.Batch.ItemStatus>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in files) allOk[f] = DwgToPdf.Batch.ItemStatus.Success;
            List<string> none = DwgToPdf.Batch.RunSelection.FilterTodoFiles(files, p => allOk[p], out int done2);
            Assertion.True(none.Count == 0 && done2 == 4, "v4.17 修订三 需求① 全成功时 todo 为空", "todo=" + none.Count + ",done=" + done2);
            // 场景3：失败/取消/待处理 都必须保留（否则失败图纸永远补不了）
            var mixed = new Dictionary<string, DwgToPdf.Batch.ItemStatus>(StringComparer.OrdinalIgnoreCase)
            {
                { "a.dwg", DwgToPdf.Batch.ItemStatus.Success },
                { "b.dwg", DwgToPdf.Batch.ItemStatus.Failed },
                { "c.dwg", DwgToPdf.Batch.ItemStatus.Cancelled }
            };
            List<string> todo3 = DwgToPdf.Batch.RunSelection.FilterTodoFiles(files, p => mixed.TryGetValue(p, out var s) ? s : DwgToPdf.Batch.ItemStatus.Pending, out int done3);
            Assertion.True(done3 == 1 && todo3.Count == 3
                && todo3.Contains("b.dwg") && todo3.Contains("c.dwg") && todo3.Contains("d.dwg"),
                "v4.17 修订三 需求① 失败/取消/待处理均保留（只跳成功）", string.Join(",", todo3));
            // 场景4：项目项未变——空清单、空状态回调都不得抛异常
            List<string> empty = DwgToPdf.Batch.RunSelection.FilterTodoFiles(new List<string>(), p => DwgToPdf.Batch.ItemStatus.Success, out int d4);
            Assertion.True(empty.Count == 0 && d4 == 0, "v4.17 修订三 需求① 空清单安全");
            List<string> nullCb = DwgToPdf.Batch.RunSelection.FilterTodoFiles(files, null, out int d5);
            Assertion.True(nullCb.Count == 4 && d5 == 0, "v4.17 修订三 需求① 状态回调为 null 时全部当待转换（不抛）", "todo=" + nullCb.Count);
            List<string> nullList = DwgToPdf.Batch.RunSelection.FilterTodoFiles(null, p => DwgToPdf.Batch.ItemStatus.Success, out int d6);
            Assertion.True(nullList.Count == 0 && d6 == 0, "v4.17 修订三 需求① 清单为 null 安全");
        }

        private static void TestPdfFolderTemplate()
        {
            var at = new DateTime(2026, 10, 15, 9, 8, 7);

            // ① 默认模板：PDF-10／15／09：08：07（全角冒号，Windows 文件名合法）
            Assertion.True(DwgToPdf.Batch.AppSettings.ExpandPdfFolderTemplate(DwgToPdf.Batch.AppSettings.PdfFolderTemplateDefault, at)
                == "PDF-10\uFF0F15\uFF0F09\uFF1A08\uFF1A07", "v4.18 修订七 默认模板展开 PDF-MM／dd／HH：mm：ss",
                DwgToPdf.Batch.AppSettings.ExpandPdfFolderTemplate(DwgToPdf.Batch.AppSettings.PdfFolderTemplateDefault, at));
            // 空白模板回落默认模板（不是回落 PDF文件）
            Assertion.True(DwgToPdf.Batch.AppSettings.ExpandPdfFolderTemplate("   ", at) == "PDF-10\uFF0F15\uFF0F09\uFF1A08\uFF1A07",
                "v4.17 修订三 空白模板回落默认模板");
            Assertion.True(DwgToPdf.Batch.AppSettings.ExpandPdfFolderTemplate(null, at) == "PDF-10\uFF0F15\uFF0F09\uFF1A08\uFF1A07",
                "v4.17 修订三 null 模板回落默认模板");
            // 自定义模板：日期 + 时钟组合
            // 注意：模板里的**字面圆点**不是占位符，会被原样保留 —— 只有冒号会被映射成全角。
            // 所以 "HH.mm" 展开成 "09.08"，而 "HH:mm" 展开成 "09：08"。这正是用户要的效果：
            // 分隔符完全由模板里的字面字符决定，引擎不擅自改写法。
            Assertion.True(DwgToPdf.Batch.AppSettings.ExpandPdfFolderTemplate("图框_yyyy-MM-dd_HH.mm", at) == "图框_2026-10-15_09.08",
                "v4.17 修订三 自定义模板 yyyy-MM-dd_HH.mm（字面圆点原样保留）");
            Assertion.True(DwgToPdf.Batch.AppSettings.ExpandPdfFolderTemplate("图框_yyyy-MM-dd_HH:mm:ss", at) == "图框_2026-10-15_09\uFF1A08\uFF1A07",
                "v4.17 修订三 自定义模板 HH:mm:ss（冒号映射为全角）");
            // 纯日期模板（时钟精度不够时用）
            Assertion.True(DwgToPdf.Batch.AppSettings.ExpandPdfFolderTemplate("yyyyMMdd", at) == "20261015",
                "v4.17 修订三 自定义模板 yyyyMMdd");

            // ② 半角冒号不是被丢弃，而是映射为全角「：」——否则 "09:08:07" 会变 "090807"
            Assertion.True(DwgToPdf.Batch.AppSettings.ExpandPdfFolderTemplate("HH:mm:ss", at) == "09\uFF1A08\uFF1A07",
                "v4.17 修订三 半角冒号映射为全角（分隔符不丢）");
            // 用户手打全角冒号应原样保留
            Assertion.True(DwgToPdf.Batch.AppSettings.ExpandPdfFolderTemplate("HH\uFF1Amm\uFF1Ass", at) == "09\uFF1A08\uFF1A07",
                "v4.17 修订三 全角冒号原样保留");
            // 其余 Windows 非法字符仍按原策略过滤
            Assertion.True(DwgToPdf.Batch.AppSettings.ExpandPdfFolderTemplate("A:B*C?D\"E<F>G|H", at) == "A\uFF1ABCDEFGH",
                "v4.17 修订三 冒号映射后其余非法字符仍被过滤");
            // 过滤后为空 → 回落 PDF文件
            Assertion.True(DwgToPdf.Batch.AppSettings.ExpandPdfFolderTemplate("///", at) == DwgToPdf.Batch.AppSettings.PdfFolderNameDefault,
                "v4.17 修订三 全非法字符回落 PDF文件");
            // 超长截断到 64
            string longTpl = new string('x', 200);
            Assertion.True(DwgToPdf.Batch.AppSettings.ExpandPdfFolderTemplate(longTpl, at).Length == 64,
                "v4.17 修订三 超长模板截断到 64 字符");

            // ③ ResolvePdfSubFolder：目标不存在 → 原名
            string root = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "st_pdfdir_" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(root);
            Assertion.True(DwgToPdf.Batch.ConverterEngine.ResolvePdfSubFolder(root, at, null) == "PDF-10\uFF0F15\uFF0F09\uFF1A08\uFF1A07",
                "v4.17 修订三 目标不存在返回原名");
            // 已存在（空文件夹也算占用）→ -2
            System.IO.Directory.CreateDirectory(System.IO.Path.Combine(root, "PDF-10\uFF0F15\uFF0F09\uFF1A08\uFF1A07"));
            Assertion.True(DwgToPdf.Batch.ConverterEngine.ResolvePdfSubFolder(root, at, null) == "PDF-10\uFF0F15\uFF0F09\uFF1A08\uFF1A07-2",
                "v4.17 修订三 同名已存在追加 -2");
            // 同名是**文件**而非目录，同样算占用（不能把文件当目录写 PDF）
            System.IO.File.WriteAllText(System.IO.Path.Combine(root, "PDF-10\uFF0F15\uFF0F09\uFF1A08\uFF1A07-2"), "x");
            Assertion.True(DwgToPdf.Batch.ConverterEngine.ResolvePdfSubFolder(root, at, null) == "PDF-10\uFF0F15\uFF0F09\uFF1A08\uFF1A07-3",
                "v4.17 修订三 同名文件也占用 → 追加 -3");
            // startedAt 缺省 → 用当前时刻（只断言不抛异常且形如 PDF-MM／dd／HH：mm：ss，共 18 字符）
            string nowName = DwgToPdf.Batch.ConverterEngine.ResolvePdfSubFolder(root, null, DwgToPdf.Batch.AppSettings.PdfFolderTemplateDefault);
            Assertion.True(nowName.StartsWith("PDF-") && nowName.Length == 18, "v4.18 修订七 startedAt 缺省用当前时刻", nowName);
            // 纯名称解析、无副作用：磁盘状态没变（仍是 -2/-3 占用），同一参数必须仍解析出 -3
            // （这一条对应 RunCore 的契约：每轮只调用一次、赋值后只读，不会边解析边建目录）
            Assertion.True(DwgToPdf.Batch.ConverterEngine.ResolvePdfSubFolder(root, at, null) == "PDF-10\uFF0F15\uFF0F09\uFF1A08\uFF1A07-3",
                "v4.17 修订三 纯解析无副作用，状态不变结果不变");
            try { System.IO.Directory.Delete(root, true); } catch { }
        }
    }
}
