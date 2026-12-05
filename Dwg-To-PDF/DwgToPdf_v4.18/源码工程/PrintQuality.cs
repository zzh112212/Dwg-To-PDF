using System;

namespace DwgToPdf.Batch;

/// <summary>打印质量策略（v4.17 修订四）：
/// · 常规出图固定使用 DWG TO PDF.pc3 —— 旧 HQ pc3 按文件大小选择链路已彻底删除；
/// · 保留 v4.15「含图片图纸的高清出图」：只对真光栅 IMAGE 且外部图完整的图纸，
///   用 RasterPlotterFactory 以 AutoCAD 内置 HQ pc3 为模板生成
///   DwgToPdf_Quality_R&lt;光栅&gt;_V&lt;矢量&gt;.pc3，改走 COM 打印通道；
///   v4.18 起矢量质量(E) 可独立设定（pc3 名与内容同时含光栅/矢量 dpi），它与旧 HQ 设备选择无关。</summary>
internal static class PrintQuality
{
    public const string StandardPlotterName = "DWG TO PDF.pc3";

    // === v4.15：含图片图纸的高清出图（COM 路径） ===
    /// <summary>关闭（含图片图纸按普通方式出图）。</summary>
    public const int RasterDpiOff = 0;
    /// <summary>默认高清 dpi。v4.18 修订六（用户要求）：默认改为关闭 RasterDpiOff。
    /// 需要图片更清晰时由用户在「设置 → 图像质量」自行开启（2400/4800 更慢）。</summary>
    public const int RasterDpiDefault = RasterDpiOff;
    /// <summary>设置界面可选值（0=关闭）。</summary>
    public static readonly int[] RasterDpiChoices = { 0, 1200, 2400, 4800 };

    // === v4.18：矢量质量(E)（与光栅独立设定，仅在高清 COM 路径生效） ===
    /// <summary>矢量质量默认 dpi（对应 AutoCAD「PDF 选项 → 质量 → 矢量质量(E)」）。
    /// 修订六：2400 → 1200。</summary>
    public const int VectorDpiDefault = 1200;
    /// <summary>设置界面可选值（不含关闭项，默认 2400）。</summary>
    public static readonly int[] VectorDpiChoices = { 1200, 2400, 4800 };

    /// <summary>高清 pc3 文件名（由 RasterPlotterFactory 生成到用户的 AutoCAD Plotters 目录）。
    /// v4.18：文件名同时含光栅 R 与矢量 V 两个 dpi，改矢量设置后不会命中旧缓存。</summary>
    public static string QualityPlotterName(int rasterDpi, int vectorDpi) => "DwgToPdf_Quality_R" + rasterDpi + "_V" + vectorDpi + ".pc3";

    /// <summary>该文件是否应走"COM + 高清 pc3"。
    /// 仅真光栅 IMAGE 实体（rasterCount&gt;0）、无外部图缺失（rasterMissing==0）
    /// 且功能开启（rasterDpi&gt;0）时启用。OLE 嵌入图/参考底图不算。</summary>
    public static bool UseRasterBoost(int rasterCount, int rasterMissing, int rasterDpi)
        => rasterCount > 0 && rasterMissing == 0 && rasterDpi > 0;

    /// <summary>v4.18：守 AutoCAD「光栅质量不能超过矢量质量」约束。
    /// 矢量质量可独立设定，但不得低于光栅 dpi；vectorDpi&lt;=0（未设置）时回落 VectorDpiDefault。</summary>
    public static int ResolveVectorDpi(int rasterDpi, int vectorDpi)
        => Math.Max(rasterDpi, vectorDpi <= 0 ? VectorDpiDefault : vectorDpi);
}
