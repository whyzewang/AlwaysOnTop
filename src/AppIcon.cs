using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace AlwaysOnTop
{
    /// <summary>
    /// 应用图标：红色圆形 + 加粗白色 T。
    /// 优先使用 exe 内嵌的 app.ico，资源不可用时按相同设计绘制。
    /// </summary>
    internal static class AppIcon
    {
        private const string ResourceName = "AlwaysOnTop.app.ico";

        public static Icon Load(Size size)
        {
            try
            {
                Assembly assembly = Assembly.GetExecutingAssembly();
                using (Stream stream = assembly.GetManifestResourceStream(ResourceName))
                {
                    if (stream != null)
                    {
                        return new Icon(stream, size);
                    }
                }
            }
            catch
            {
                // 资源不可用时退回运行时绘制。
            }

            return Draw(size.Width);
        }

        private static Icon Draw(int size)
        {
            Bitmap bitmap = new Bitmap(size, size);
            using (Graphics g = Graphics.FromImage(bitmap))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);

                int margin = Math.Max(1, (int)(size * 0.04f));
                int diameter = size - 2 * margin;

                using (SolidBrush red = new SolidBrush(Color.FromArgb(232, 17, 35)))
                {
                    g.FillEllipse(red, margin, margin, diameter, diameter);
                }

                int barWidth = Math.Max(2, (int)(diameter * 0.56f));
                int barHeight = Math.Max(2, (int)(diameter * 0.17f));
                int barX = margin + (diameter - barWidth) / 2;
                int barY = margin + (int)(diameter * 0.27f);

                int stemWidth = Math.Max(2, (int)(diameter * 0.17f));
                int stemHeight = Math.Max(2, (int)(diameter * 0.47f));
                int stemX = margin + (diameter - stemWidth) / 2;

                g.FillRectangle(Brushes.White, barX, barY, barWidth, barHeight);
                g.FillRectangle(Brushes.White, stemX, barY, stemWidth, stemHeight);
            }

            IntPtr handle = bitmap.GetHicon();
            bitmap.Dispose();
            return Icon.FromHandle(handle);
        }
    }
}
