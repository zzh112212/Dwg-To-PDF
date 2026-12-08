using System;
using System.IO;
using System.Text;

namespace DwgToPdf.Batch
{
    /// <summary>v4.19 修订十二（用户要求：界面/后台日志"不要显示出图加会话在同一进程"这类内部机制，
    /// 显得不正经）：内部实现细节的**独立落盘通道**。
    ///
    /// 分工：
    ///   · 界面日志 + DwgToPdf_后台日志_*.txt —— 只写"结果型"内容（成功/失败/原因/耗时）；
    ///     用户与同事看这两处就够，不出现会话、进程、冷启、内联等实现术语。
    ///   · DwgToPdf_诊断_*.txt（本类）—— 记录 LISP 加载方式判定、会话形态、通道选择等
    ///     排障必需但用户不关心的细节；只在排查时打开。
    ///
    /// 路径与后台日志同级（exe 目录\运行日志\），exe 目录不可写时回落系统临时目录；
    /// 按天一个文件，只追加、不加锁阻塞业务线程。
    /// </summary>
    internal static class DetailLog
    {
        private static readonly object Lock = new object();
        private static string _path;

        /// <summary>本次运行的诊断日志文件（写一行前先取路径，便于日志/自检里提示位置）。</summary>
        internal static string FilePath
        {
            get { lock (Lock) return EnsureFile(); }
        }

        public static void Line(string msg)
        {
            lock (Lock)
            {
                try
                {
                    string text = (msg ?? "").Replace("\r", "").Replace("\n", " ⏎ ");
                    string line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + text;
                    File.AppendAllText(EnsureFile(), line + Environment.NewLine,
                        new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
                }
                catch
                {
                }
            }
        }

        private static string EnsureFile()
        {
            if (_path != null) return _path;
            string dir = null;
            try { dir = Path.GetDirectoryName(Environment.GetCommandLineArgs()[0]); } catch { }
            if (string.IsNullOrEmpty(dir)) dir = AppDomain.CurrentDomain.BaseDirectory;
            string logDir = Path.Combine(string.IsNullOrEmpty(dir) ? Path.GetTempPath() : dir, "运行日志");
            try { Directory.CreateDirectory(logDir); }
            catch { logDir = Path.GetTempPath(); }
            _path = Path.Combine(logDir, "DwgToPdf_诊断_" + DateTime.Now.ToString("yyyyMMdd") + ".txt");
            return _path;
        }
    }
}
