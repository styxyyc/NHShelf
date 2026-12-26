using System.Globalization;

namespace NativeShelf.Core;

// All demo plates are vector drawings made locally. No network or bundled site art.
internal static class ReviewArt
{
    static readonly string[][] schemes = [
        ["#F6E9D4","#EF633E","#DFBFA0","#B67B62","#274F55","#142F3B"],
        ["#94DBE0","#FFF3BD","#569DBE","#1D6EA2","#12538A","#112E5D"],
        ["#222545","#FFE1B6","#E69850","#B65843","#7B425A","#F7DEC3"],
        ["#FFE3CB","#EA5945","#CF706C","#E4A874","#345844","#172D29"],
        ["#161E32","#E7FEFF","#265774","#8076A1","#24595C","#BDE8F2"],
        ["#FBE1A5","#FA5C29","#F3954F","#1BA397","#176467","#183F40"],
        ["#CEE4CF","#F16F4D","#A0CCB2","#4C9678","#134C52","#143F50"],
        ["#D3D8F1","#FD9277","#97A6D8","#696FB2","#424685","#202458"],
        ["#F4CA90","#E04E34","#F7E3BF","#C37055","#25435B","#202E3B"],
        ["#23434C","#FAD7AB","#82BBAD","#468B88","#205761","#FFEBC6"],
        ["#FAE3E4","#C64661","#E9A1A0","#BA7384","#555264","#252739"],
        ["#ECDDC2","#EC7532","#ADC0BB","#598989","#325E63","#233F42"]
    ];
    static readonly string[] words = ["RIDGES", "RIVIERA", "ORBIT", "FLORA", "NIGHTFALL", "CITRUS", "HARBOR", "ECHO", "FOLDS", "LAGOON", "RIVER", "ANGLES"];
    static Brush B(string s) { var b = (SolidColorBrush)new BrushConverter().ConvertFromString(s)!; b.Freeze(); return b; }
    public static byte[] Draw(int id, int page, bool small)
    {
        int edition = id is >=820025 and <=820120 ? (id-820001)/24 : 0;
        int n = ((id + 7) % 24 + page+edition) % 12;
        var colors = schemes[n].Select(B).ToArray();
        int w = small ? 310 : 900, h = small ? 434 : 1260;
        var drawing = new DrawingVisual();
        var rng = new Random(id + page);
        using (var d = drawing.RenderOpen())
        {
            d.PushTransform(new ScaleTransform(w / 400.0, h / 560.0));
            void Fill(int c, double x, double y, double width, double height) => d.DrawRectangle(colors[c], null, new(x, y, width, height));
            void Circle(int c, double x, double y, double radius) => d.DrawEllipse(colors[c], null, new(x, y), radius, radius);
            void Line(int c, double x, double y, double x2, double y2, double t = 1.5) => d.DrawLine(new(colors[c], t), new(x, y), new(x2, y2));
            void Shape(int c, string data) => d.DrawGeometry(colors[c], null, Geometry.Parse(data));
            void Text(string s, int c, int size, double x, double y, string font = "Georgia", bool bold = false)
            {
                var face = new Typeface(new FontFamily(font), FontStyles.Normal, bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);
                var label = new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, face, size, colors[c], 1);
                d.DrawText(label, new(x, y));
            }
            Fill(0, 0, 0, 400, 560);
            if (n is 2 or 4 or 9)
                for (int i = 0; i < 100; i++) Circle(1, rng.Next(6, 395), rng.Next(0, 490), .25 + rng.NextDouble() * 1.4);
            switch (n)
            {
                case 0:
                case 7:
                    Circle(1, 260, 235, 88);
                    Shape(2, "M0,285 L74,206 102,222 170,152 280,261 387,193 400,198 400,560 0,560Z");
                    Shape(0, "M106,221 L170,152 224,206 169,174 183,208 148,183Z");
                    Shape(3, "M0,248 L61,315 89,288 140,335 233,258 280,308 400,223 400,560 0,560Z");
                    Shape(4, "M0,319 Q180,478 400,272 L400,560 0,560Z");
                    Shape(5, "M0,435 Q189,325 400,465 V560 H0Z");
                    for (int i = 0; i < 45; i++)
                    {
                        int x = rng.Next(400); int y = 400 + (int)Math.Pow((x - 172) / 23.0, 2); int size = rng.Next(15, 79);
                        d.PushTransform(new TranslateTransform(x, y)); d.PushTransform(new ScaleTransform(size / 60.0, size / 60.0));
                        Shape(5, "M0,-60 L10,-12 5,-14 14,6 -14,6 -5,-14 -10,-12Z"); d.Pop(); d.Pop();
                    }
                    break;
                case 1:
                case 6:
                case 10:
                    Circle(1, 289, 186, 69);
                    Shape(2, "M0,294 L86,250 149,257 186,273 270,244 309,229 400,207 V560 H0Z");
                    Fill(3, 0, 295, 400, 280);
                    for (int i = 0; i < 128; i++) { var x = rng.Next(400); var y = rng.Next(301, 560); Line(i % 4 == 0 ? 0 : 2, x, y, x + rng.Next(9, 86), y, 1 + rng.Next(2)); }
                    Shape(4, "M0,204 Q106,210 142,312 L242,344 Q64,369 0,432Z");
                    Shape(5, "M0,275 Q45,268 120,346 L0,376 Z");
                    Shape(1, "M296,302 L296,402 248,402 Z M302,340 L342,402 302,402Z");
                    Shape(5, "M246,409 H347 L331,421 H254 Z");
                    for (int i = 0; i < 4; i++) { d.PushTransform(new TranslateTransform(70 + i * 35, 175 + i % 2 * 15)); Shape(5, "M-12,-5 Q-4,-5 0,0 Q5,-7 14,-5 Q5,-3 0,4 Q-4,-3 -12,-5"); d.Pop(); }
                    break;
                case 2:
                    Circle(1, 198, 312, 134); Circle(2, 180, 330, 125); Circle(3, 164, 337, 110); Circle(4, 154, 342, 98);
                    d.PushTransform(new RotateTransform(-29, 204, 317));
                    for (int j = 0; j < 6; j++) d.DrawEllipse(null, new(colors[1], j == 1 ? 6 : 1), new(207, 310), 239 + j * 7, 21 + j * 6);
                    d.Pop(); Circle(1, 322, 160, 17); Circle(2, 63, 472, 23); break;
                case 3:
                case 5:
                    for (int i = 0; i < 4; i++)
                    {
                        d.PushTransform(new TranslateTransform(62 + 98 * i, 172 + ((i + 1) % 2) * 91));
                        d.PushTransform(new RotateTransform(i * 19 - 32));
                        Line(5, 0, 0, 0, 419, 4);
                        for (int j = 0; j < 3; j++)
                        {
                            d.PushTransform(new TranslateTransform(0, 120 + j * 80));
                            d.PushTransform(new ScaleTransform(j % 2 == 1 ? -1 : 1, 1));
                            Shape(j == 1 ? 5 : 4, "M0,0 Q0,-60 91,-73 Q73,-10 0,0Z"); d.Pop(); d.Pop();
                        }
                        if (n == 3)
                        {
                            for (int j = 0; j < 8; j++) { d.PushTransform(new RotateTransform(j * 45)); d.DrawEllipse(colors[i % 2 == 1 ? 2 : 1], null, new(0, 38), 19, 39); d.Pop(); }
                            Circle(3, 0, 0, 25); Circle(5, 0, 0, 13);
                        }
                        else { Circle(1, 0, 0, 58); Circle(2, -12, -8, 43); Shape(4, "M0,-52 Q-20,-111 -78,-92 Q-53,-40 0,-52"); }
                        d.Pop(); d.Pop();
                    }
                    break;
                case 4:
                case 9:
                    Circle(1, 225, 211, 104); Shape(3, "M0,220 L117,284 192,234 271,301 371,225 400,247 V560 H0Z");
                    Shape(2, "M0,252 L99,322 202,286 300,338 400,286 V560 H0Z"); Fill(4, 0, 352, 400, 208);
                    for (int i = 0; i < 80; i++) { var x = rng.Next(400); var y = rng.Next(362, 550); Line(Math.Abs(x - 214) < 63 ? 1 : 2, x, y, x + rng.Next(4, 60), y, 1.6); }
                    Fill(0, 0, 338, 400, 13); for (int i = 0; i < 5; i++) { Fill(0, i * 82 + 27, 340, 13, 116); Fill(0, 24 + i * 81, 301, 76, 33); for (int j = 0; j < 5; j++) Fill(1, 29 + i * 81 + j * 14, 306, 9, 15); }
                    break;
                default:
                    Circle(1, 295, 206, 88);
                    for (int i = 0; i < 5; i++)
                    {
                        int x = i * 96 - 20; int y = 166 + rng.Next(165);
                        Fill(i % 2 == 0 ? 2 : 4, x, y, 96, 400); Fill(3, x + 64, y, 32, 400);
                        for (int j = 0; j < 6; j++) { Fill(5, x + 13, y + 19 + 46 * j, 14, 28); Fill(5, x + 39, y + 19 + 46 * j, 14, 28); }
                    }
                    Shape(5, "M0,510 L400,432 V560 H0Z"); break;
            }
            d.PushOpacity(.095);
            for (int k = 0; k < 3400; k++) Fill(k % 2 == 0 ? 5 : 0, rng.Next(400), rng.Next(560), rng.Next(1, 4), 1);
            d.Pop();
            Text("S T U D I O    J O U R N A L", 5, 12, 27, 24, "Segoe UI", true);
            Text((n + 1).ToString("D2"), 5, 15, 350, 20, "Segoe UI", true);
            Line(5, 27, 49, 372, 49, 1);
            Text(words[n], 5, n == 4 ? 49 : 57, 24, 59, n % 2 == 0 ? "Georgia" : "Segoe UI", true);
            if (page > 0) { Fill(0, 149, 502, 102, 39); Text("PAGE  " + page.ToString("D2"), 5, 15, 165, 510, "Segoe UI", true); }
            d.Pop();
        }
        var bitmap = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32); bitmap.Render(drawing);
        var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bitmap));
        using var output = new MemoryStream(); enc.Save(output); return output.ToArray();
    }
}
