using System.Runtime.InteropServices;

namespace ShuangpinIme.Windows.Native;

internal static unsafe partial class GdiPlus
{
    public const int SmoothingModeAntiAlias = 4;
    public const int TextRenderingHintAntiAliasGridFit = 3;
    public const int TextRenderingHintClearTypeGridFit = 5;
    public const int UnitPixel = 2;
    public const int FontStyleRegular = 0;
    public const int FontStyleBold = 1;
    public const int StringAlignmentNear = 0;
    public const int StringAlignmentCenter = 1;
    public const int StringAlignmentFar = 2;
    public const int StringFormatFlagsNoWrap = 0x00001000;

    [StructLayout(LayoutKind.Sequential)]
    public struct GdiplusStartupInput
    {
        public uint GdiplusVersion;
        public nint DebugEventCallback;
        public int SuppressBackgroundThread;
        public int SuppressExternalCodecs;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RectF
    {
        public float X;
        public float Y;
        public float Width;
        public float Height;

        public RectF(float x, float y, float width, float height)
        {
            X = x; Y = y; Width = width; Height = height;
        }
    }

    public static uint Argb(byte a, byte r, byte g, byte b) =>
        ((uint)a << 24) | ((uint)r << 16) | ((uint)g << 8) | b;

    [LibraryImport("gdiplus.dll")]
    public static partial int GdiplusStartup(out nuint token, in GdiplusStartupInput input, nint output);

    [LibraryImport("gdiplus.dll")]
    public static partial void GdiplusShutdown(nuint token);

    [LibraryImport("gdiplus.dll")]
    public static partial int GdipCreateFromHDC(nint hdc, out nint graphics);

    [LibraryImport("gdiplus.dll")]
    public static partial int GdipDeleteGraphics(nint graphics);

    [LibraryImport("gdiplus.dll")]
    public static partial int GdipSetSmoothingMode(nint graphics, int smoothingMode);

    [LibraryImport("gdiplus.dll")]
    public static partial int GdipSetTextRenderingHint(nint graphics, int mode);

    [LibraryImport("gdiplus.dll")]
    public static partial int GdipGraphicsClear(nint graphics, uint color);

    [LibraryImport("gdiplus.dll")]
    public static partial int GdipCreateSolidFill(uint color, out nint brush);

    [LibraryImport("gdiplus.dll")]
    public static partial int GdipDeleteBrush(nint brush);

    [LibraryImport("gdiplus.dll")]
    public static partial int GdipCreatePen1(uint color, float width, int unit, out nint pen);

    [LibraryImport("gdiplus.dll")]
    public static partial int GdipDeletePen(nint pen);

    [LibraryImport("gdiplus.dll")]
    public static partial int GdipCreatePath(int brushMode, out nint path);

    [LibraryImport("gdiplus.dll")]
    public static partial int GdipDeletePath(nint path);

    [LibraryImport("gdiplus.dll")]
    public static partial int GdipAddPathArc(nint path, float x, float y, float width, float height, float startAngle, float sweepAngle);

    [LibraryImport("gdiplus.dll")]
    public static partial int GdipClosePathFigure(nint path);

    [LibraryImport("gdiplus.dll")]
    public static partial int GdipFillPath(nint graphics, nint brush, nint path);

    [LibraryImport("gdiplus.dll")]
    public static partial int GdipDrawPath(nint graphics, nint pen, nint path);

    [LibraryImport("gdiplus.dll")]
    public static partial int GdipDrawLine(nint graphics, nint pen, float x1, float y1, float x2, float y2);

    [LibraryImport("gdiplus.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int GdipCreateFontFamilyFromName(string name, nint fontCollection, out nint fontFamily);

    [LibraryImport("gdiplus.dll")]
    public static partial int GdipDeleteFontFamily(nint fontFamily);

    [LibraryImport("gdiplus.dll")]
    public static partial int GdipCreateFont(nint fontFamily, float emSize, int style, int unit, out nint font);

    [LibraryImport("gdiplus.dll")]
    public static partial int GdipDeleteFont(nint font);

    [LibraryImport("gdiplus.dll")]
    public static partial int GdipCreateStringFormat(int formatAttributes, ushort language, out nint format);

    [LibraryImport("gdiplus.dll")]
    public static partial int GdipDeleteStringFormat(nint format);

    [LibraryImport("gdiplus.dll")]
    public static partial int GdipSetStringFormatAlign(nint format, int align);

    [LibraryImport("gdiplus.dll")]
    public static partial int GdipSetStringFormatLineAlign(nint format, int align);

    [LibraryImport("gdiplus.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int GdipDrawString(
        nint graphics, string str, int length, nint font, in RectF layoutRect, nint stringFormat, nint brush);

    [LibraryImport("gdiplus.dll", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int GdipMeasureString(
        nint graphics, string str, int length, nint font, in RectF layoutRect, nint stringFormat,
        out RectF boundingBox, out int codepointsFitted, out int linesFilled);

    public static float MeasureTextWidth(nint g, string text, nint font)
    {
        if (string.IsNullOrEmpty(text)) return 0f;
        GdipCreateStringFormat(StringFormatFlagsNoWrap, 0, out var fmt);
        var layout = new RectF(0, 0, 4096f, 256f);
        GdipMeasureString(g, text, text.Length, font, layout, fmt, out var box, out _, out _);
        GdipDeleteStringFormat(fmt);
        return MathF.Ceiling(box.Width);
    }

    public static nint CreateRoundedRectPath(float x, float y, float w, float h, float radius)
    {
        GdipCreatePath(0, out var path);
        float d = MathF.Min(radius * 2f, MathF.Min(w, h));
        if (d < 1f) d = 1f;
        GdipAddPathArc(path, x, y, d, d, 180f, 90f);
        GdipAddPathArc(path, x + w - d, y, d, d, 270f, 90f);
        GdipAddPathArc(path, x + w - d, y + h - d, d, d, 0f, 90f);
        GdipAddPathArc(path, x, y + h - d, d, d, 90f, 90f);
        GdipClosePathFigure(path);
        return path;
    }

    public static void FillRoundedRect(nint g, uint color, float x, float y, float w, float h, float radius)
    {
        var path = CreateRoundedRectPath(x, y, w, h, radius);
        GdipCreateSolidFill(color, out var brush);
        GdipFillPath(g, brush, path);
        GdipDeleteBrush(brush);
        GdipDeletePath(path);
    }

    public static void DrawRoundedRect(nint g, uint color, float strokeWidth, float x, float y, float w, float h, float radius)
    {
        var path = CreateRoundedRectPath(x, y, w, h, radius);
        GdipCreatePen1(color, strokeWidth, UnitPixel, out var pen);
        GdipDrawPath(g, pen, path);
        GdipDeletePen(pen);
        GdipDeletePath(path);
    }

    public static void DrawText(nint g, string text, nint font, uint color, RectF rect, int hAlign, int vAlign)
    {
        if (string.IsNullOrEmpty(text)) return;
        GdipCreateSolidFill(color, out var brush);
        GdipCreateStringFormat(StringFormatFlagsNoWrap, 0, out var fmt);
        GdipSetStringFormatAlign(fmt, hAlign);
        GdipSetStringFormatLineAlign(fmt, vAlign);
        GdipDrawString(g, text, text.Length, font, rect, fmt, brush);
        GdipDeleteStringFormat(fmt);
        GdipDeleteBrush(brush);
    }
}
