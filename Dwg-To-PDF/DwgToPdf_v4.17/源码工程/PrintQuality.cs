using System;

namespace DwgToPdf.Batch;

/// <summary>打印质量策略（v4.17 修订四）：
/// · 常规出图固定使用 DWG TO PDF.pc3 —— 旧 HQ pc3 按文件大小选择链路已彻底删除；
/// · 保留 v4.15「含图片图纸的高清出图」：只对真光栅 IMAGE 且外部图完整的图纸，
///   用 RasterPlotterFactory 以 AutoCAD 内置 HQ pc3 为模板生成 DwgToPdf_Quality&lt;dpi&gt;.pc3，
///   改走 COM 打印通道调高光栅图像质量；它与旧 HQ 设备选择无关。</summary>
internal static class PrintQuality
{
    public const string StandardPlotterName = "DWG TO PDF.pc3";

    // === v4.15：含图片图纸的高清出图（COM 路径） ===
    /// <summary>关闭（含图片图纸按普通方式出图）。</summary>
    public const int RasterDpiOff = 0;
    /// <summary>默认高清 dpi（实测 2400 与 4800 的图片像素完全相同，2400 更快）。</summary>
    public const int RasterDpiDefault = 2400;
    /// <summary>设置界面可选值（0=关闭）。</summary>
    public static readonly int[] RasterDpiChoices = { 0, 1200, 2400, 4800 };

    /// <summary>高清 pc3 文件名（由 RasterPlotterFactory 生成到用户的 AutoCAD Plotters 目录）。</summary>
    public static string QualityPlotterName(int dpi) => "DwgToPdf_Quality" + dpi + ".pc3";

    /// <summary>该文件是否应走"COM + 高清 pc3"。
    /// 仅真光栅 IMAGE 实体（rasterCount&gt;0）、无外部图缺失（rasterMissing==0）
    /// 且功能开启（rasterDpi&gt;0）时启用。OLE 嵌入图/参考底图不算。</summary>
    public static bool UseRasterBoost(int rasterCount, int rasterMissing, int rasterDpi)
        => rasterCount > 0 && rasterMissing == 0 && rasterDpi > 0;
}
