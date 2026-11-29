using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace Poseframe
{
    internal static class Drawing
    {
        private static readonly Dictionary<string, SolidColorBrush> Brushes = new Dictionary<string, SolidColorBrush>();
        private static readonly Dictionary<(string, double), Pen> Pens = new Dictionary<(string, double), Pen>();
        internal static readonly string[] Lanes = { "#86E1BF", "#F2B27F", "#AEA7EB" };
        internal static readonly Typeface Sans = new Typeface(new FontFamily("Inter, Yu Gothic UI, Meiryo UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        internal static readonly Typeface Mono = new Typeface("Consolas");
        internal static SolidColorBrush Brush(string color)
        {
            if (!Brushes.TryGetValue(color, out var b))
            { b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color)); b.Freeze(); Brushes.Add(color, b); }
            return b;
        }
        internal static Pen Pen(string color, double width = 1)
        {
            var key = (color, width);
            if (!Pens.TryGetValue(key, out var p))
            { p = new Pen(Brush(color), width); p.Freeze(); Pens.Add(key, p); }
            return p;
        }
        internal static StreamGeometry Path(Point[] points, bool closed = true)
        {
            var path = new StreamGeometry();
            using (var g = path.Open())
            {
                g.BeginFigure(points[0], closed, closed);
                for (int i = 1; i < points.Length; i++) g.LineTo(points[i], true, false);
            }
            path.Freeze(); return path;
        }
        internal static void Label(DrawingContext dc, string text, double x, double y, double size, string color, double dpi, bool mono = false)
        {
            var ft = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, mono ? Mono : Sans, size, Brush(color), dpi);
            dc.DrawText(ft, new Point(x, y));
        }
    }
}
