using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using static Poseframe.Drawing;

namespace Poseframe
{
    // The visible facial features and the wire packet are driven by the same sampled channels.
    public sealed class FacePreview : Grid
    {
        private const double CameraDistance = 10;
        private readonly PerspectiveCamera camera = new PerspectiveCamera(new Point3D(0, -.22, CameraDistance), new Vector3D(0, 0, -1), new Vector3D(0, 1, 0), 35);
        private readonly Model3DGroup face = new Model3DGroup();
        private readonly Model3DGroup features = new Model3DGroup();
        private readonly AxisAngleRotation3D pitch = new AxisAngleRotation3D(new Vector3D(1, 0, 0), 0),
            yaw = new AxisAngleRotation3D(new Vector3D(0, 1, 0), 0), roll = new AxisAngleRotation3D(new Vector3D(0, 0, 1), 0);
        private readonly TranslateTransform3D shift = new TranslateTransform3D();
        private readonly MeshGeometry3D skin;
        private readonly Point3D[] baseSkin;
        private double[] expression, eyes;
        private double mouthOpen, jawSide, jawForward, puffL, puffR, cheekL, cheekR;
        private static readonly double[] Levels = { -1, -.94, -.78, -.55, -.29, 0, .26, .52, .78, .96, 1.08, 1.14 };
        private static readonly double[] Widths = { .018, .195, .385, .505, .605, .67, .695, .709, .66, .515, .312, .018 };
        private static readonly double[] Depths = { .023, .24, .421, .523, .58, .624, .653, .681, .65, .54, .36, .025 };
        private static readonly double[] Centers = { .18, .14, .06, .016, -.022, -.052, -.081, -.108, -.134, -.14, -.13, -.12 };
        private static readonly Dictionary<string, Material> Materials = new Dictionary<string, Material>();
        public FacePreview()
        {
            Children.Add(new Stage());
            var viewport = new Viewport3D { Camera = camera, IsHitTestVisible = false, ClipToBounds = true };
            Children.Add(viewport);
            var scene = new Model3DGroup();
            scene.Children.Add(new AmbientLight(Color.FromRgb(48, 59, 59)));
            scene.Children.Add(new DirectionalLight(Color.FromRgb(168, 178, 166), new Vector3D(.75, -.74, -1.02)));
            scene.Children.Add(new DirectionalLight(Color.FromRgb(40, 65, 66), new Vector3D(-.85, .20, -.45)));
            scene.Children.Add(new DirectionalLight(Color.FromRgb(81, 116, 101), new Vector3D(-.75, -.25, .85)));
            // A stationary bust makes the head's translation and tilt easy to read.
            scene.Children.Add(Model(Rings(new[] { (-1.94, 1.29, .49, -.15), (-1.76, 1.24, .49, -.15), (-1.58, 1.06, .44, -.15), (-1.46, .74, .40, -.13), (-1.35, .45, .36, -.11), (-1.19, .315, .32, -.10), (-.72, .295, .31, -.09) }), "#547973"));
            skin = Mesh(60, 48, (u, v) => HeadPoint(-1 + v * 2.14, (u - .5) * 2 * Math.PI));
            baseSkin = new Point3D[skin.Positions.Count]; skin.Positions.CopyTo(baseSkin, 0);
            face.Children.Add(Model(skin, "#B4C9BB"));
            foreach (int side in new[] { -1, 1 })
            {
                face.Children.Add(Model(Ellipsoid(side * .654, -.015, -.025, .116, .201, .125), "#9BB3A5"));
                face.Children.Add(Model(Ellipsoid(side * .718, -.012, .051, .047, .117, .042), "#758F84"));
            }
            face.Children.Add(features);
            var transform = new Transform3DGroup();
            transform.Children.Add(new RotateTransform3D(pitch, 0, -.70, 0));
            transform.Children.Add(new RotateTransform3D(yaw, 0, -.70, 0));
            transform.Children.Add(new RotateTransform3D(roll, 0, -.70, 0));
            transform.Children.Add(shift); face.Transform = transform; scene.Children.Add(face);
            viewport.Children.Add(new ModelVisual3D { Content = scene });
            SizeChanged += (s, e) =>
            {
                double width = 3.22 * Math.Max(1, ActualWidth) / Math.Max(1, ActualHeight);
                camera.FieldOfView = 2 * Math.Atan(width / (2 * CameraDistance)) * 180 / Math.PI;
            };
        }
        private static Material MaterialFor(string color)
        {
            if (!Materials.TryGetValue(color, out var m))
            { m = new DiffuseMaterial(Brush(color)); m.Freeze(); Materials.Add(color, m); }
            return m;
        }
        private static GeometryModel3D Model(MeshGeometry3D mesh, string color)
        {
            var mat = MaterialFor(color);
            return new GeometryModel3D(mesh, mat) { BackMaterial = mat };
        }
        private static MeshGeometry3D Mesh(int columns, int rows, Func<double, double, Point3D> point)
        {
            var vertices = new Point3DCollection((columns + 1) * (rows + 1));
            var indices = new Int32Collection(columns * rows * 6);
            for (int j = 0; j <= rows; j++)
                for (int i = 0; i <= columns; i++)
                {
                    vertices.Add(point(i / (double)columns, j / (double)rows));
                    if (i == 0 || j == 0) continue;
                    int d = j * (columns + 1) + i, c = d - 1, b = d - columns - 1, a = b - 1;
                    indices.Add(a); indices.Add(b); indices.Add(d); indices.Add(a); indices.Add(d); indices.Add(c);
                }
            indices.Freeze(); return new MeshGeometry3D { Positions = vertices, TriangleIndices = indices };
        }
        private static MeshGeometry3D Ellipsoid(double x, double y, double z, double a, double b, double c)
        {
            return Mesh(24, 14, (u, v) =>
            {
                double theta = 2 * Math.PI * (u - .5), lat = (v - .5) * Math.PI;
                return new Point3D(x + a * Math.Sin(theta) * Math.Cos(lat), y + b * Math.Sin(lat), z + c * Math.Cos(theta) * Math.Cos(lat));
            });
        }
        private static MeshGeometry3D Rings((double y, double rx, double rz, double z)[] rings)
        {
            return Mesh(44, rings.Length - 1, (u, v) =>
            {
                var r = rings[(int)Math.Round(v * (rings.Length - 1))]; double a = (u - .5) * Math.PI * 2;
                return new Point3D(r.rx * Math.Sin(a), r.y, r.z + r.rz * Math.Cos(a));
            });
        }
        private static void Profile(double y, out double width, out double depth, out double center)
        {
            int i = 1; while (i < Levels.Length - 1 && Levels[i] < y) i++;
            double t = Math.Max(0, Math.Min(1, (y - Levels[i - 1]) / (Levels[i] - Levels[i - 1])));
            width = Widths[i - 1] + (Widths[i] - Widths[i - 1]) * t;
            depth = Depths[i - 1] + (Depths[i] - Depths[i - 1]) * t;
            center = Centers[i - 1] + (Centers[i] - Centers[i - 1]) * t;
        }
        private static double Bump(double x, double y, double cx, double cy, double rx, double ry)
            => Math.Exp(-((x - cx) * (x - cx) / (rx * rx) + (y - cy) * (y - cy) / (ry * ry)));
        private static double Relief(double x, double y)
        {
            double ax = Math.Abs(x);
            return .188 * Bump(x, y, 0, .012, .092, .34) + .245 * Bump(x, y, 0, -.16, .131, .11)
                + .073 * Bump(ax, y, .112, -.19, .065, .051) - .088 * Bump(ax, y, .275, .155, .187, .113)
                + .080 * Bump(ax, y, .28, .315, .21, .09) + .095 * Bump(ax, y, .39, -.080, .21, .16)
                + .068 * Bump(x, y, 0, -.44, .265, .17) + .100 * Bump(x, y, 0, -.77, .26, .135);
        }
        private static Point3D HeadPoint(double y, double a)
        {
            Profile(y, out double w, out double d, out double center);
            double x = w * Math.Sin(a), cs = Math.Cos(a);
            return new Point3D(x, y, center + d * cs + Relief(x, y) * Math.Max(0, cs));
        }
        private Point3D Warp(Point3D p)
        {
            double lower = Math.Max(0, Math.Min(1, (-p.Y - .27) / .66));
            double front = Math.Max(0, Math.Min(1, p.Z / .4));
            double cheek = Bump(Math.Abs(p.X), p.Y, .44, -.12, .23, .22) * front;
            double cheekUp = p.X >= 0 ? cheekL : cheekR;
            double mix = Math.Max(0, Math.Min(1, (p.X + .22) / .44));
            double puff = puffR + (puffL - puffR) * mix;
            return new Point3D(p.X + lower * jawSide + Math.Sign(p.X) * puff * .057 * cheek,
                p.Y - lower * mouthOpen * .105 + cheekUp * .033 * cheek, p.Z + lower * jawForward * .10 + cheek * (puff * .08 + cheekUp * .042));
        }
        private Point3D OnFace(double x, double y, double lift)
        {
            Profile(y, out double w, out double d, out double center);
            double cs = Math.Sqrt(Math.Max(0, 1 - x * x / (w * w)));
            return Warp(new Point3D(x, y, center + (d + Relief(x, y)) * cs + lift));
        }
        private double F(string id) => expression[Channels.At(Track.Face, id)] * .01;
        private double G(string id) => eyes[Channels.At(Track.Gaze, id)];
        private static bool Same(double[] a, double[] b)
        {
            if (a == null || b == null) return false;
            for (int i = 0; i < a.Length; i++) if (Math.Abs(a[i] - b[i]) > .0001) return false;
            return true;
        }
        public void Display(double[][] pose)
        {
            var h = pose[1]; pitch.Angle = h[0]; yaw.Angle = h[1]; roll.Angle = h[2];
            shift.OffsetX = h[3] * 7; shift.OffsetY = h[4] * 7; shift.OffsetZ = h[5] * 7;
            if (Same(expression, pose[0]) && Same(eyes, pose[2])) return;
            bool faceChanged = !Same(expression, pose[0]);
            expression = pose[0]; eyes = pose[2];
            if (faceChanged)
            {
                mouthOpen = F("jawOpen"); jawSide = (F("jawLeft") - F("jawRight")) * .12; jawForward = F("jawForward");
                puffL = Channels.SideCheekPuff(expression, Channels.CheekPuffLeft) * .01;
                puffR = Channels.SideCheekPuff(expression, Channels.CheekPuffRight) * .01;
                cheekL = F("cheekSquint_L"); cheekR = F("cheekSquint_R");
                var points = new Point3DCollection(baseSkin.Length);
                foreach (var p in baseSkin) points.Add(Warp(p));
                skin.Positions = points;
            }
            features.Children.Clear();
            BuildEye(-1); BuildEye(1); BuildMouth();
            foreach (int s in new[] { -1, 1 })
            {
                double sneer = F("noseSneer" + (s == 1 ? "_L" : "_R"));
                Patch("#71857A", s * .083, -.226 + sneer * .027, .033, .012, .019);
            }
        }
        private void Ribbon(string color, Func<double, double> x, Func<double, double> bottom, Func<double, double> top, double lift)
        {
            features.Children.Add(Model(Mesh(22, 2, (u, v) =>
            {
                double t = 2 * u - 1, lo = bottom(t), hi = top(t);
                return OnFace(x(t), lo + (hi - lo) * v, lift);
            }), color));
        }
        private void Patch(string color, double x, double y, double rx, double ry, double lift)
        {
            Ribbon(color, t => x + t * rx, t => y - ry * Math.Sqrt(Math.Max(0, 1 - t * t)), t => y + ry * Math.Sqrt(Math.Max(0, 1 - t * t)), lift);
        }
        private void BuildEye(int side)
        {
            string suffix = side > 0 ? "_L" : "_R", eye = side > 0 ? "left" : "right";
            double blink = F("eyeBlink" + suffix), squint = F("eyeSquint" + suffix), wide = F("eyeWide" + suffix), browDown = F("browDown" + suffix);
            double cx = side * .278, half = .158, cy = .146;
            double opened = (1 - blink) * (1 - .58 * squint) * (1 + .65 * wide);
            double Arc(double t) => Math.Max(0, 1 - t * t);
            double Center(double t) => cy + side * t * .020 + F("cheekSquint" + suffix) * .013;
            double Upper(double t) => Center(t) + .065 * opened * Arc(t);
            double Lower(double t) => Center(t) - .050 * opened * Arc(t);
            double X(double t) => cx + t * half;
            Ribbon("#E7ECE1", X, Lower, Upper, .020);
            double lookX = G(eye + "Y") / 26, lookY = -G(eye + "X") / 23;
            double shapeX = side * (G("eyeLookOut" + suffix) - G("eyeLookIn" + suffix)) * .015, shapeY = (G("eyeLookUp" + suffix) - G("eyeLookDown" + suffix)) * .015;
            if (Math.Abs(shapeX) > Math.Abs(lookX)) lookX = shapeX;
            if (Math.Abs(shapeY) > Math.Abs(lookY)) lookY = shapeY;
            double pupilX = cx + .063 * Math.Max(-1, Math.Min(1, lookX));
            double pupilY = cy + .035 * Math.Max(-1, Math.Min(1, lookY));
            void Iris(string color, double ix, double iy, double radius, double lift)
            {
                double Bound(double t, bool high)
                {
                    double at = (ix + t * radius - cx) / half, dy = Math.Sqrt(Math.Max(0, 1 - t * t)) * radius;
                    return Math.Max(Lower(at), Math.Min(Upper(at), iy + (high ? dy : -dy)));
                }
                Ribbon(color, t => ix + t * radius, t => Bound(t, false), t => Bound(t, true), lift);
            }
            if (opened > .045)
            {
                Iris("#315A55", pupilX, pupilY, .055, .031); Iris("#172F2E", pupilX, pupilY, .029, .038);
                double twist = G(eye + "Z") * Math.PI / 180;
                Iris("#ECF5E6", pupilX - .014 * Math.Cos(twist), pupilY + .018 + .014 * Math.Sin(twist), .010, .044);
            }
            Ribbon("#47655C", X, t => Upper(t) - .004 * Arc(t), t => Upper(t) + .016 * Arc(t), .049);
            Ribbon("#879D8F", X, t => Lower(t) - .007 * Arc(t), Lower, .027);
            double Brow(double t) => .343 + side * t * .015 + .036 * Arc(t) + F("browInnerUp") * .112 * (1 - side * t) / 2 +
                F("browOuterUp" + suffix) * .12 * (1 + side * t) / 2 - browDown * .096 * (1 - side * t * .63);
            Ribbon("#48665B", t => cx + t * .177, t => Brow(t) - .020 * Arc(t), t => Brow(t) + .017 * Arc(t), .026);
        }
        private void BuildMouth()
        {
            double pucker = F("mouthPucker"), funnel = F("mouthFunnel"), close = F("mouthClose");
            double centerX = .12 * (F("mouthLeft") - F("mouthRight"));
            double lowerRoll = F("mouthRollLower"), upperRoll = F("mouthRollUpper");
            double Arc(double t) => Math.Max(0, 1 - t * t);
            string S(double t) => t >= 0 ? "_L" : "_R";
            double Width(double t) => .223 + .073 * F("mouthSmile" + S(t)) + .053 * F("mouthStretch" + S(t)) - .094 * pucker - .067 * funnel;
            double X(double t) => centerX + t * Width(t);
            double Mid(double t) => -.449 + (.095 * F("mouthSmile" + S(t)) - .078 * F("mouthFrown" + S(t)) + .028 * F("mouthDimple" + S(t))) * t * t;
            double Upper(double t) => Mid(t) + Arc(t) * ((.015 + .040 * funnel + .021 * pucker + .025 * mouthOpen) * (1 - close) + .024 * F("mouthUpperUp" + S(t)) + .019 * F("mouthShrugUpper"));
            double Lower(double t) => Math.Min(Upper(t), Mid(t) - Arc(t) * ((.009 + .145 * mouthOpen + .053 * funnel + .023 * pucker) * (1 - close) * (1 - .75 * F("mouthPress" + S(t))) + .032 * F("mouthLowerDown" + S(t)) - .030 * F("mouthShrugLower")));
            Ribbon("#463D3C", X, Lower, Upper, .026);
            if (mouthOpen > .21) Ribbon("#D9D5BC", X, t => Upper(t) - Math.Min((Upper(t) - Lower(t)) * .20, .023) * Arc(t), Upper, .030);
            double tongue = F("tongueOut");
            if (tongue > .005) Ribbon("#BF8D84", t => centerX + .087 * t, t => Lower(t * .4) - .068 * tongue * Arc(t), t => Lower(t * .4) + .028 * tongue * Arc(t), .041);
            Ribbon("#AA8278", X, Upper, t => Upper(t) + Arc(t) * (.023 + .012 * Math.Abs(Math.Sin(t * 4))) * (1 - .85 * upperRoll), .038);
            Ribbon("#C49C8E", X, t => Lower(t) - Arc(t) * .040 * (1 - .85 * lowerRoll), Lower, .038);
        }
        private sealed class Stage : FrameworkElement
        {
            private static readonly RadialGradientBrush Light = new RadialGradientBrush(Color.FromRgb(49, 72, 69), Color.FromRgb(23, 38, 40)) { RadiusX = .72, RadiusY = .86 };
            protected override void OnRender(DrawingContext dc)
            {
                double w = ActualWidth, h = ActualHeight; if (w < 2 || h < 2) return;
                dc.DrawRectangle(Light, null, new Rect(0, 0, w, h));
                for (double x = w / 2 % 27; x < w; x += 27)
                    for (double y = h / 2 % 27; y < h; y += 27) dc.DrawEllipse(Brush("#4A615C"), null, new Point(x, y), .78, .78);
                double length = Math.Min(15, Math.Min(w, h) / 6);
                foreach (int sx in new[] { -1, 1 }) foreach (int sy in new[] { -1, 1 })
                {
                    double x = sx < 0 ? 15 : w - 15, y = sy < 0 ? 15 : h - 15;
                    dc.DrawLine(Pen("#607771"), new Point(x, y), new Point(x - sx * length, y));
                    dc.DrawLine(Pen("#607771"), new Point(x, y), new Point(x, y - sy * length));
                }
                double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
                var a = new Point(32, h - 32);
                dc.DrawLine(Pen("#80CDB0", 1.4), a, new Point(a.X, a.Y - 20));
                dc.DrawLine(Pen("#D3A280", 1.4), a, new Point(a.X + 19, a.Y));
                dc.DrawLine(Pen("#AEA3D6", 1.4), a, new Point(a.X - 8, a.Y + 7));
                Label(dc, "Y", a.X - 3, a.Y - 32, 10, "#B8DCCB", dpi, true); Label(dc, "X", a.X + 22, a.Y - 6, 10, "#D2BAA5", dpi, true);
            }
        }
    }
}
