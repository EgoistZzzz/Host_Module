using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace MotorHost
{
    internal sealed class EmptyPlotArt
    {
        internal static readonly EmptyPlotArt Can = new EmptyPlotArt("CanWaiting.png", 40);
        internal static readonly EmptyPlotArt Usart = new EmptyPlotArt("UsartEmpty.png", 64);
        readonly Lazy<Bitmap> image;
        readonly int captionHeight;

        EmptyPlotArt(string name, int captionHeight)
        {
            this.captionHeight = captionHeight;
            image = new Lazy<Bitmap>(() => {
                using (var stream = typeof(EmptyPlotArt).Assembly.GetManifestResourceStream("MotorHost." + name))
                {
                    if (stream == null) return null;
                    using (var source = Image.FromStream(stream)) return new Bitmap(source);
                }
            });
        }

        // Center the artwork and its caption together without stretching the character.
        internal int Draw(Graphics g, Control owner)
        {
            int dpi = DisplayLayout.DpiFor(owner);
            int caption = DisplayLayout.Pixels(captionHeight, dpi);
            int margin = DisplayLayout.Pixels(16, dpi);
            int space = Math.Min(DisplayLayout.Pixels(254, dpi), owner.Height - caption - 2 * margin);
            var art = image.Value;
            int width = 0, height = 0;
            if (art != null && Math.Min(space, owner.Width - 2 * margin) >= DisplayLayout.Pixels(64, dpi))
            {
                double scale = Math.Min((owner.Width - 2.0 * margin) / art.Width, (double)space / art.Height);
                width = (int)Math.Round(art.Width * scale);
                height = (int)Math.Round(art.Height * scale);
            }
            int top = Math.Max(0, (owner.Height - height - caption) / 2);
            if (height > 0)
            {
                var state = g.Save();
                try
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.DrawImage(art, new Rectangle((owner.Width - width) / 2, top, width, height));
                }
                finally { g.Restore(state); }
            }
            return top + height + DisplayLayout.Pixels(12, dpi);
        }
    }
}
