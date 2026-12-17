using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using BatteryTray.Shared;

// 托盘图标是 GDI 绘制的，而 GlobalUsings 把 Color/Brush/Font 等别名指向了 WPF。
// 这里显式用 Gdi* 别名，避免与 WPF 同名类型冲突。
using GdiColor = System.Drawing.Color;
using GdiBrush = System.Drawing.SolidBrush;
using GdiFont = System.Drawing.Font;
using GdiFontStyle = System.Drawing.FontStyle;
using GdiBitmap = System.Drawing.Bitmap;
using GdiGraphics = System.Drawing.Graphics;
using GdiIcon = System.Drawing.Icon;
using GdiPen = System.Drawing.Pen;
using GdiPixelFormat = System.Drawing.Imaging.PixelFormat;
using GdiSmoothingMode = System.Drawing.Drawing2D.SmoothingMode;
using GdiInterpolationMode = System.Drawing.Drawing2D.InterpolationMode;
using GdiPixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode;
using GdiLineCap = System.Drawing.Drawing2D.LineCap;
using GdiTextRenderingHint = System.Drawing.Text.TextRenderingHint;
using GdiRectangleF = System.Drawing.RectangleF;
using GdiRectangle = System.Drawing.Rectangle;
using GdiStringFormat = System.Drawing.StringFormat;
using GdiStringAlignment = System.Drawing.StringAlignment;

namespace BatteryTray;

/// <summary>
/// 托盘图标渲染（GDI+）。
///
/// 设计取向与用户的需求一致：**显示电量最低的那台设备**。
/// 多设备时一眼看到最需要注意的那台，正是低电量预警的核心诉求。
///
/// 图标样式沿用罗技版已验证的实现方式：
///   * 4 倍超采样后高质量缩放到 16px，避免细笔画出现锯齿
///   * 三位数、两位数、一位数分别用不同字号，保证 "100" 不被裁掉
/// </summary>
internal static class TrayIconRenderer
{
    private const int IconSize = 16;
    private const int SuperSample = 4;

    /// <summary>把一组读数画成托盘图标。列表为空时画「无设备」。</summary>
    public static GdiIcon Render(IReadOnlyList<DeviceReading> readings, bool dark,
                                 string displayMode = "lowest", int lowThreshold = 20)
    {
        int size = IconSize * SuperSample;
        using var bmp = new GdiBitmap(size, size, GdiPixelFormat.Format32bppArgb);
        using (var g = GdiGraphics.FromImage(bmp))
        {
            g.SmoothingMode = GdiSmoothingMode.AntiAlias;
            g.TextRenderingHint = GdiTextRenderingHint.AntiAliasGridFit;
            g.Clear(GdiColor.Transparent);

            // 在「16 单位」坐标系里绘制，由变换放大到超采样画布。
            //
            // 这一步不能省：早先直接在 64×64 画布上用为 16px 设计的字号绘制，
            // 缩回 16px 后数字只有约 2px 高，几乎看不见（截图核对时才发现）。
            // 加上缩放后，字号与几何尺寸都能按 16 单位直观书写。
            g.ScaleTransform(SuperSample, SuperSample);
            Draw(g, IconSize, readings, dark, displayMode, lowThreshold);
        }

        using var scaled = new GdiBitmap(IconSize, IconSize, GdiPixelFormat.Format32bppArgb);
        using (var g2 = GdiGraphics.FromImage(scaled))
        {
            g2.InterpolationMode = GdiInterpolationMode.HighQualityBicubic;
            g2.PixelOffsetMode = GdiPixelOffsetMode.HighQuality;
            g2.DrawImage(bmp, new GdiRectangle(0, 0, IconSize, IconSize));
        }

        return ToIcon(scaled);
    }

    internal static GdiIcon ToIcon(GdiBitmap bitmap)
    {
        IntPtr h = bitmap.GetHicon();
        try
        {
            // FromHandle 不接管句柄所有权，必须自己克隆一份再销毁原句柄，
            // 否则每次刷新都会泄漏一个 HICON（罗技版就踩过这个坑）。
            using var tmp = GdiIcon.FromHandle(h);
            var copy = (GdiIcon)tmp.Clone();
            return copy;
        }
        finally
        {
            DestroyIcon(h);
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr handle);

    private static void Draw(GdiGraphics g, int size, IReadOnlyList<DeviceReading> readings,
                             bool dark, string displayMode, int lowThreshold)
    {
        // 普通显示在复查期间保留位置，仅异常模式只采信本轮读数。
        var online = readings.Where(r => r.DisplayPercent >= 0 && (displayMode != "alert" || r.IsOnline)).ToList();

        if (online.Count == 0)
        {
            DrawNoData(g, size, readings.Count > 0, dark);
            return;
        }

        if (displayMode == "alert")
        {
            var alert = online.Where(r => r.Percent <= lowThreshold)
                              .OrderBy(r => r.Percent).FirstOrDefault();
            if (alert == null)
            {
                DrawAllGood(g, size, dark);
                return;
            }
            DrawBattery(g, size, alert, dark, online.Count > 1, online.Count);
            return;
        }

        var target = displayMode == "kind"
            ? SelectKindTarget(online)
            : online.OrderBy(r => r.DisplayPercent).First();
        bool showBadge = online.Count > 1;

        DrawBattery(g, size, target, dark, showBadge, online.Count);
    }

    private static void DrawAllGood(GdiGraphics g, int size, bool dark)
    {
        var color = dark ? GdiColor.FromArgb(170, 220, 190) : GdiColor.FromArgb(40, 140, 95);
        using var pen = new GdiPen(color, 2.2f)
        {
            StartCap = GdiLineCap.Round,
            EndCap = GdiLineCap.Round,
            LineJoin = System.Drawing.Drawing2D.LineJoin.Round,
        };
        g.DrawLines(pen, new[]
        {
            new System.Drawing.PointF(3.2f, 8.2f),
            new System.Drawing.PointF(6.6f, 11.6f),
            new System.Drawing.PointF(12.8f, 4.8f),
        });
    }

    private static DeviceReading SelectKindTarget(IReadOnlyList<DeviceReading> online)
    {
        // 分类模式按鼠标、键盘、耳机轮换显示，让托盘不再只偏向电量最低的设备。
        // 同一类别里仍取最低电量，避免分类模式丢掉预警意义。
        int bucket = (int)((Environment.TickCount64 / 15000) % 3);
        DeviceKind[] order = bucket switch
        {
            1 => [DeviceKind.Keyboard, DeviceKind.Headset, DeviceKind.Mouse],
            _ => [DeviceKind.Mouse, DeviceKind.Keyboard, DeviceKind.Headset],
        };
        foreach (var kind in order)
        {
            var match = online.Where(r => r.Kind == kind).OrderBy(r => r.DisplayPercent).FirstOrDefault();
            if (match != null) return match;
        }
        return online.OrderBy(r => r.DisplayPercent).First();
    }

    private static void DrawBattery(GdiGraphics g, int size, DeviceReading r, bool dark,
                                    bool showBadge, int deviceCount)
    {
        var rgb = AppPalette.GetBatteryColor(r.Percent, r.IsCharging);
        var color = GdiColor.FromArgb(rgb.R, rgb.G, rgb.B);

        // 全部坐标以 16 为单位（调用方已按超采样倍数放大）。
        //
        // 字号经过实机截图核对，确保托盘数字清晰：
        //   * 三位数 7.5px —— TextRenderer.MeasureText 会把 "100" 量成 20px，
        //     看似放不下，但 DrawString 居中绘制时实际可用满 16px 宽度，
        //     7.5px 能完整显示 "100"（早先用 8px 时被裁成 "10"，已修正）。
        //   * 两位数 10px、一位数 14px，保证清晰度。
        string text = r.DisplayPercent.ToString();
        float fontSize = text.Length >= 3 ? 7.5f : (text.Length == 2 ? 10.0f : 14.0f);

        using var font = new GdiFont("Segoe UI", fontSize, GdiFontStyle.Bold, System.Drawing.GraphicsUnit.Pixel);
        // 文字区高度 13.5，底部 2.5 留给电量条
        var rect = new GdiRectangleF(0, 0, size, 13.5f);
        using var sf = new GdiStringFormat
        {
            Alignment = GdiStringAlignment.Center,
            LineAlignment = GdiStringAlignment.Center,
            // 不允许自动换行，避免 "100" 被折成两行
            FormatFlags = System.Drawing.StringFormatFlags.NoWrap,
        };
        using var textBrush = new GdiBrush(color);
        g.DrawString(text, font, textBrush, rect, sf);

        // 底部电量条：直观给出剩余比例
        const float barY = 14f;
        const float barH = 2f;
        float frac = Math.Clamp(r.DisplayPercent / 100f, 0f, 1f);
        float full = size * frac;

        using var trackBrush = new GdiBrush(dark
            ? GdiColor.FromArgb(110, 110, 110)
            : GdiColor.FromArgb(200, 200, 200));
        g.FillRectangle(trackBrush, 0f, barY, size, barH);
        if (full > 0.5f)
        {
            using var fillBrush = new GdiBrush(color);
            g.FillRectangle(fillBrush, 0f, barY, full, barH);
        }

        // 多设备时右上角画一个小点，提示「这是最低的那台，还有其它设备」
        if (showBadge && deviceCount > 1)
        {
            const float mark = 3.4f;
            using var markBrush = new GdiBrush(dark
                ? GdiColor.FromArgb(250, 250, 250)
                : GdiColor.FromArgb(45, 45, 45));
            g.FillEllipse(markBrush, size - mark - 0.5f, 0.5f, mark, mark);
        }
    }

    private static void DrawNoData(GdiGraphics g, int size, bool hasDevices, bool dark)
    {
        var color = dark ? GdiColor.FromArgb(190, 190, 190) : GdiColor.FromArgb(110, 110, 110);
        if (!hasDevices)
        {
            using var font = new GdiFont("Segoe UI", 11f, GdiFontStyle.Bold, System.Drawing.GraphicsUnit.Pixel);
            using var brush = new GdiBrush(color);
            using var sf = new GdiStringFormat
            {
                Alignment = GdiStringAlignment.Center,
                LineAlignment = GdiStringAlignment.Center,
            };
            g.DrawString("?", font, brush, new GdiRectangleF(0, -0.5f, size, size), sf);
            return;
        }

        // 有设备但都读不到 → 画一条横线表示离线
        using var pen = new GdiPen(color, 2.0f)
        {
            StartCap = GdiLineCap.Round,
            EndCap = GdiLineCap.Round,
        };
        float y = size / 2f;
        g.DrawLine(pen, size * 0.22f, y, size * 0.78f, y);
    }
}
