using System.Windows;
using System.Windows.Media;
namespace Fala;

public class Sleeve : FrameworkElement
{
    protected override void OnRender(DrawingContext d)
    {
        double s = Math.Min(ActualWidth / 320, ActualHeight / 220);
        d.PushTransform(new TranslateTransform((ActualWidth - 320 * s) / 2, (ActualHeight - 220 * s) / 2));
        d.PushTransform(new ScaleTransform(s, s));
        static Color C(string hex) => (Color)ColorConverter.ConvertFromString("#" + hex);
        static SolidColorBrush B(string hex) => new(C(hex));
        var center = new Point(209, 110);
        d.DrawEllipse(new LinearGradientBrush(new GradientStopCollection{
            new(C("080B11"),0),new(C("353845"),.28),new(C("0A0B11"),.49),new(C("252832"),.72),new(C("080A10"),1)}, 35), new Pen(B("414552"), 1), center, 104, 104);
        for (int i = 38; i < 104; i += 3)
            d.DrawEllipse(null, new Pen(B("55000000"), 1), center, i, i);
        d.DrawEllipse(B("FE996C"), null, center, 34, 34);
        d.DrawEllipse(null, new Pen(B("B44738"), 1), center, 27, 27);
        d.DrawEllipse(B("171623"), null, center, 5, 5);
        var square = new Rect(5, 2, 216, 216);
        d.PushClip(new RectangleGeometry(square, 10, 10));
        d.DrawRectangle(new LinearGradientBrush(new GradientStopCollection{
            new(C("293165"),0),new(C("94649A"),.27),new(C("FF896B"),.51),new(C("FFD289"),.68)}, 90), null, square);
        var r = new Random(104);
        for (int i = 0; i < 80; i++)
        {
            double a = r.NextDouble() * .85;
            d.DrawEllipse(B("ADFFF1D8"), null, new Point(r.Next(220), r.Next(90)), a, a);
        }
        d.DrawEllipse(B("FFF0BE"), null, new Point(132, 95), 35, 35);
        void Shape(string hex, string path) => d.DrawGeometry(B(hex), null, Geometry.Parse(path));
        Shape("BD6277", "M0,103 L36,86 53,95 79,84 121,110 149,102 184,80 230,96 230,155 0,155Z");
        Shape("754976", "M0,87 L30,99 46,98 85,119 100,116 136,130 162,108 184,104 230,78 230,153 0,153Z");
        Shape("403663", "M0,97 L50,118 70,120 116,142 176,119 193,119 230,105 230,152 0,152Z");
        d.DrawRectangle(new LinearGradientBrush(C("FC9678"), C("5B477D"), 90), null, new Rect(0, 142, 230, 85));
        for (int i = 0; i < 95; i++)
        {
            double y = r.Next(143, 215), x = 129 + r.NextDouble() * (y - 115) - .5 * (y - 115);
            d.DrawRectangle(B("99FFDA94"), null, new Rect(x, y, r.Next(1, 16), .75));
        }
        foreach (int side in new[] { 1, -1 })
        {
            d.PushTransform(new MatrixTransform(side, 0, 0, 1, side == 1 ? 0 : 226, 0));
            for (int x = 0; x < 134; x++)
            {
                int y = (int)(126 + x * .56 + (side == 1 ? 0 : 12) + 5 * Math.Sin(x * .07));
                d.DrawRectangle(B("191B39"), null, new Rect(x, y, 2, 100));
                if (x % 3 == 0)
                {
                    double h = (134 - x) * (.12 + r.NextDouble() * .45);
                    for (int j = 0; j < 5; j++)
                    {
                        double w = h * (.055 + .018 * j), t = y - h + j * h * .16;
                        var g = new StreamGeometry();
                        using (var ctx = g.Open())
                        {
                            ctx.BeginFigure(new Point(x, t), true, true);
                            ctx.LineTo(new Point(x - w, t + h * .42), true, false);
                            ctx.LineTo(new Point(x + w, t + h * .42), true, false);
                        }
                        d.DrawGeometry(B("191B39"), null, g);
                    }
                }
            }
            d.Pop();
        }
        d.Pop();
        d.Pop();
        d.Pop();
    }
}
