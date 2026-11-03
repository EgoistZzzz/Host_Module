using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace MotorHost
{
    /// <summary>
    /// Shared colors and border geometry for the host UI. Styles
    /// use these values so updates propagate
    /// consistently across cards, buttons, inputs, and badges.
    /// </summary>
    internal static class UiTheme
    {
        // ── Surface ramp (neutral, cool-tinted) ──────────────────────────
        public static readonly Color AppBackground   = Color.FromArgb(242, 245, 249);
        public static readonly Color Surface         = Color.White;
        public static readonly Color SurfaceHover    = Color.FromArgb(246, 249, 252);
        public static readonly Color SurfaceDisabled = Color.FromArgb(244, 248, 251);

        // ── Borders ─────────────────────────────────────────────────────
        public static readonly Color Border          = Color.FromArgb(197, 211, 231);
        public static readonly Color BorderHover     = Color.FromArgb(200, 213, 228);
        public static readonly Color BorderFocus     = Color.FromArgb(59, 130, 246);

        // ── Text ─────────────────────────────────────────────────────────
        public static readonly Color Ink             = Color.FromArgb(30, 43, 62);
        public static readonly Color InkSecondary    = Color.FromArgb(72, 86, 108);
        public static readonly Color Muted           = Color.FromArgb(103, 118, 139);
        public static readonly Color OnAccent        = Color.White;

        // ── Accent (primary blue) ────────────────────────────────────────
        public static readonly Color Accent          = Color.FromArgb(37, 99, 216);
        public static readonly Color AccentSoft      = Color.FromArgb(224, 235, 254);
        public static readonly Color AccentSubtle    = Color.FromArgb(238, 246, 255);

        // ── Semantic ─────────────────────────────────────────────────────
        public static readonly Color Success        = Color.FromArgb(0, 144, 132);
        public static readonly Color Warning        = Color.FromArgb(217, 119, 6);
        public static readonly Color Danger         = Color.FromArgb(194, 61, 69);
        public static readonly Color NeutralDark    = Color.FromArgb(83, 112, 151);

        // ── Connection badges ───────────────────────────────────────────
        public static readonly Color CanBadgeBg     = Color.FromArgb(223, 234, 247);
        public static readonly Color CanBadgeFg     = Color.FromArgb(45, 87, 155);
        public static readonly Color UsartBadgeBg   = Color.FromArgb(209, 235, 228);
        public static readonly Color UsartBadgeFg   = Color.FromArgb(18, 112, 98);

        // ── Radii ────────────────────────────────────────────────────────
        public const int RadiusCard   = 0;
        public const int RadiusInput  = 0;
        public const int RadiusButton = 0;
        public const int RadiusBadge  = 0;

        /// <summary>
        /// Fill a rounded rectangle path.  Caller disposes the brush/pen.
        /// </summary>
        public static GraphicsPath RoundedPath(Rectangle bounds, int radius)
        {
            int r = Math.Max(0, Math.Min(radius, Math.Min(bounds.Width, bounds.Height) / 2));
            var path = new GraphicsPath();
            if (r == 0) { path.AddRectangle(bounds); return path; }
            int d = r * 2;
            path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
            path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
            path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

    }
}
