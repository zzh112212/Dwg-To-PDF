using System;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace DwgToPdf.Batch;

internal static class Program
{
	// v4.18（2026-10-21）：界面改版——清单成为主视觉、日志改抽屉、选项改分段控件。
	// 引擎与转换链路零改动，仅 UI 层（MainForm.Ui 相关 + UiTheme + UiWidgets）。
	// v4.19（2026-12-05）：性能专项——识别与出图合并进同一 accoreconsole 会话（每张 2 次冷启 → 1 次）、
	// 质检三档（关/低/高，默认关）、图框缓存迁 %APPDATA%\DwgToPdf\cache\ 单文件 + 5000 条 LRU 上限。
	public const string Version = "v4.19";

	[STAThread]
	private static void Main()
	{
		BgLogger.LogStartup();
		Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
		Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e)
		{
			HandleThread(e.Exception);
		};
		AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
		{
			HandleDomain(e.ExceptionObject);
		};
		Application.EnableVisualStyles();
		Application.SetCompatibleTextRenderingDefault(defaultValue: false);
		Application.Run(new MainForm());
		BgLogger.LogShutdown();
	}

	private static void HandleThread(Exception ex)
	{
		BgLogger.Error("UI 线程异常: " + Flatten(ex));
	}

	private static void HandleDomain(object obj)
	{
		Exception ex = obj as Exception;
		BgLogger.Error("致命异常: " + ((ex != null) ? Flatten(ex) : ((obj != null) ? obj.ToString() : "(空)")));
	}

	private static string Flatten(Exception ex)
	{
		StringBuilder stringBuilder = new StringBuilder();
		while (ex != null)
		{
			stringBuilder.AppendLine(ex.GetType().Name + ": " + ex.Message);
			stringBuilder.AppendLine(ex.StackTrace);
			ex = ex.InnerException;
			if (ex != null)
			{
				stringBuilder.AppendLine("   -> 内部异常:");
			}
		}
		return stringBuilder.ToString();
	}
}
