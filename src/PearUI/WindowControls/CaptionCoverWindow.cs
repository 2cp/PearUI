using System.Runtime.InteropServices;
using System.Windows.Media;
using PearUI.Native;
using PearUI.Shell;

namespace PearUI.WindowControls;

/// <summary>
/// Covers the Windows caption buttons of the active window when the app draws them itself
/// (Chrome, Edge, VS Code, File Explorer, Store apps…), painted in the title bar's own color so the
/// title bar looks clean. Clicks on the hidden buttons are blocked; use the macOS buttons instead.
/// </summary>
public sealed class CaptionCoverWindow : OverlayWindow
{
    /// <summary>Standard Windows 11 caption buttons: 3 × 46 DIP wide, ~32 DIP tall.</summary>
    public const double CoverW = 140;

    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Win32.POINT p);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
    [DllImport("gdi32.dll")] private static extern uint GetPixel(IntPtr dc, int x, int y);

    // The colour lives on a border, not on the window, so its top-right corner can be rounded like the window's own.
    private readonly System.Windows.Controls.Border _fill = new();
    private bool _haveColour;
    private IntPtr _lastTarget;

    public CaptionCoverWindow()
    {
        Title = "PearUI Caption Cover";
        Width = CoverW;
        Height = TitleBarMetrics.DefaultDip;
        Background = Brushes.Transparent;
        WrapContent = false;
        Content = _fill;
    }

    /// <summary>
    /// Positions over the target's top-right corner, as tall as its title bar (<paramref name="barPx"/>, measured by
    /// <see cref="TitleBarMetrics"/>), and repaints with the sampled title-bar color. Returns false when the title bar could not be read
    /// because something else is in front of it (the Alt+Tab switcher, a menu): try again shortly.
    /// </summary>
    public bool Cover(Win32.RECT frame, double scale, IntPtr target, int barPx)
    {
        int w = (int)Math.Ceiling(CoverW * scale);
        int x = frame.Right - w - 1, y = frame.Top + 1;
        int h = Math.Max(1, barPx - 1);   // from just under the window's top border down to the bottom of the bar, never into the app

        // The colour belongs to one window: another window is sampled afresh, never painted with the previous one's colour.
        if (target != _lastTarget) { _lastTarget = target; _haveColour = false; }
        // While a mouse button is down (dragging or resizing) the pixels underneath are in flux: keep the colour and just follow.
        bool dragging = System.Windows.Forms.Control.MouseButtons != System.Windows.Forms.MouseButtons.None && _haveColour;

        // Sample the title bar just left of the buttons (outside the cover itself), but only where the window really is on top:
        // the Alt+Tab switcher would hand us its dimmed, blurred colour, and the cover would keep it.
        int sx = x - (int)(6 * scale), sy = y + (int)(Math.Min(4 * scale, h / 3.0));
        bool onTop = dragging || Win32.GetAncestor(WindowFromPoint(new Win32.POINT { X = sx, Y = sy }), 2 /*GA_ROOT*/) == target;
        if (!dragging && onTop && SampleBar(sx, y, h, scale) is Color color)
        {
            _fill.Background = new SolidColorBrush(color);
            _haveColour = true;
        }
        // Nothing sampled for this window yet: a cover in some other colour would be a block of the wrong colour. Wait for the sample.
        if (!_haveColour)
        {
            if (IsVisible) Hide();
            return false;
        }
        // Windows 11 rounds a window's corners (not a maximised one's): the cover reaches the top-right corner, so it is rounded too.
        _fill.CornerRadius = Win32.IsZoomed(target) ? new System.Windows.CornerRadius(0) : new System.Windows.CornerRadius(0, 8, 0, 0);
        if (!IsVisible) Show();
        PlacePx(x, y, w, h);
        return onTop;
    }

    /// <summary>
    /// The bar's colour from several points (two columns, three rows in its upper part), the one most of them agree on: a single
    /// pixel can land on a glyph, a tab edge or a 1-pixel highlight line and paint the whole cover in the wrong colour.
    /// </summary>
    private static Color? SampleBar(int x, int top, int barH, double scale)
    {
        var points = new List<Color>();
        foreach (int dx in new[] { 0, -(int)(14 * scale) })
            foreach (double f in new[] { 0.2, 0.35, 0.5 })
                if (Sample(x + dx, top + (int)(barH * f)) is Color c) points.Add(c);
        if (points.Count == 0) return null;
        static bool Near(Color a, Color b) => Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B) <= 9;
        return points.OrderByDescending(p => points.Count(q => Near(p, q))).First();
    }


    private static Color? Sample(int x, int y)
    {
        IntPtr dc = GetDC(IntPtr.Zero);
        try
        {
            uint p = GetPixel(dc, x, y);
            if (p == 0xFFFFFFFF) return null; // CLR_INVALID
            return Color.FromRgb((byte)(p & 0xFF), (byte)((p >> 8) & 0xFF), (byte)((p >> 16) & 0xFF));
        }
        finally { ReleaseDC(IntPtr.Zero, dc); }
    }
}
