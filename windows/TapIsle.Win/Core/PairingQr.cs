using System;
using System.Drawing;
using QRCoder;

namespace TapIsle.Core
{
    internal static class PairingQr
    {
        public static Bitmap Create(string text, int pixelsPerModule = 5, int maxSide = 0)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            try
            {
                using (var generator = new QRCodeGenerator())
                using (var data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.M))
                using (var code = new QRCode(data))
                {
                    // Snap module edges to pixels, including the four-module quiet zone.
                    int count = data.ModuleMatrix.Count;
                    if (maxSide >= count)
                    {
                        var image = new Bitmap(maxSide, maxSide);
                        int Edge(int i) => (i * maxSide + count / 2) / count;
                        using (var g = Graphics.FromImage(image))
                        {
                            g.Clear(Color.White);
                            for (int y = 0; y < count; y++)
                                for (int x = 0; x < count; x++)
                                    if (data.ModuleMatrix[y][x])
                                        g.FillRectangle(Brushes.Black, Edge(x), Edge(y), Edge(x+1)-Edge(x), Edge(y+1)-Edge(y));
                        }
                        return image;
                    }
                    if (maxSide > 0) return null;
                    return code.GetGraphic(pixelsPerModule, Color.Black, Color.White, true);
                }
            }
            catch
            {
                return null;
            }
        }
    }
}
