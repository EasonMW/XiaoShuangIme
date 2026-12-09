using ShuangpinIme.Windows.Native;
using static ShuangpinIme.Windows.Native.GdiPlus;
using static ShuangpinIme.Windows.Native.Win32;

namespace ShuangpinIme.Windows.Rendering;

/// <summary>
/// Dynamically renders crisp high-DPI Win32 HICONs for the system tray ("中" / "英" / "双").
/// </summary>
internal static unsafe class TrayIconGenerator
{
    public static nint CreateStatusIcon(string text, uint bgColor, uint borderColor, bool showAmberDot, int size = 32)
    {
        nint screenDc = GetDC(0);
        nint memDc = CreateCompatibleDC(screenDc);
        var bmi = new BITMAPINFO
        {
            bmiHeader = new BITMAPINFOHEADER
            {
                biSize = (uint)sizeof(BITMAPINFOHEADER),
                biWidth = size,
                biHeight = -size,
                biPlanes = 1,
                biBitCount = 32,
                biCompression = BI_RGB
            }
        };

        nint hColorBmp = CreateDIBSection(screenDc, bmi, DIB_RGB_COLORS, out _, 0, 0);
        nint oldBmp = SelectObject(memDc, hColorBmp);
        nint hMaskBmp = CreateBitmap(size, size, 1, 1, 0);

        try
        {
            GdipCreateFromHDC(memDc, out nint g);
            GdipCreateFontFamilyFromName("Microsoft YaHei UI", 0, out nint family);
            if (family == 0) GdipCreateFontFamilyFromName("Segoe UI", 0, out family);
            GdipCreateFont(family, size * 0.60f, FontStyleBold, UnitPixel, out nint font);

            try
            {
                GdipSetSmoothingMode(g, SmoothingModeAntiAlias);
                GdipSetTextRenderingHint(g, TextRenderingHintAntiAliasGridFit);
                GdipGraphicsClear(g, 0x00000000);

                float pad = size * 0.06f;
                float box = size - pad * 2f;
                float radius = size * 0.22f;

                FillRoundedRect(g, bgColor, pad, pad, box, box, radius);
                DrawRoundedRect(g, borderColor, MathF.Max(1f, size * 0.04f), pad, pad, box, box, radius);

                var rect = new RectF(0, size * 0.02f, size, size);
                DrawText(g, text, font, Argb(255, 255, 255, 255), rect, StringAlignmentCenter, StringAlignmentCenter);

                if (showAmberDot)
                {
                    float dot = size * 0.20f;
                    FillRoundedRect(g, Argb(255, 251, 191, 36), size - dot - pad * 1.4f, pad * 1.4f, dot, dot, dot * 0.5f);
                }
            }
            finally
            {
                if (font != 0) GdipDeleteFont(font);
                if (family != 0) GdipDeleteFontFamily(family);
                GdipDeleteGraphics(g);
            }

            SelectObject(memDc, oldBmp);

            var iconInfo = new ICONINFO
            {
                fIcon = 1,
                hbmMask = hMaskBmp,
                hbmColor = hColorBmp
            };
            return CreateIconIndirect(iconInfo);
        }
        finally
        {
            DeleteObject(hColorBmp);
            DeleteObject(hMaskBmp);
            DeleteDC(memDc);
            ReleaseDC(0, screenDc);
        }
    }
}
