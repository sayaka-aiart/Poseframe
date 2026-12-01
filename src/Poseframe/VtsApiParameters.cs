using System;
using System.Collections.Generic;
using System.Linq;

namespace Poseframe
{
    internal sealed class VtsApiParameter
    {
        public string Name { get; }
        public Func<double[][], double> Value { get; }
        public double Min { get; }
        public double Max { get; }

        public VtsApiParameter(string name, Func<double[][], double> value, double min = 0, double max = 1)
        {
            Name = name; Value = value; Min = min; Max = max;
        }
    }

    internal static class VtsApiParameters
    {
        public static readonly VtsApiParameter[] Standard = BuildStandard();
        public static readonly VtsApiParameter[] Raw = BuildRaw();

        private static VtsApiParameter[] BuildStandard()
        {
            double Shape(double[][] pose, string id) => pose[(int)Track.Face][Channels.At(Track.Face, id)] / 100;
            double Gaze(double[][] pose, string id) => pose[(int)Track.Gaze][Channels.At(Track.Gaze, id)];
            double Smile(double[][] p) => .5 + .25 * (Shape(p, "mouthSmile_L") + Shape(p, "mouthSmile_R")
                - Shape(p, "mouthFrown_L") - Shape(p, "mouthFrown_R"));
            double MouthOpen(double[][] p) => Math.Max(Shape(p, "jawOpen"), .45 * Shape(p, "mouthFunnel")) * (1 - Shape(p, "mouthClose"));
            double Brow(double[][] p, string side) => .6 * Shape(p, "browInnerUp") + .4 * Shape(p, "browOuterUp" + side) - Shape(p, "browDown" + side);
            double EyeOpen(double[][] p, string side) => (1 - Shape(p, "eyeBlink" + side)) *
                (1 - .55 * Shape(p, "eyeSquint" + side) + .5 * Shape(p, "eyeWide" + side));
            double Eye(double[][] p, bool left, bool horizontal)
            {
                string side = left ? "_L" : "_R";
                string eye = left ? "left" : "right";
                double rotation = horizontal ? Gaze(p, eye + "Y") / 26 : -Gaze(p, eye + "X") / 23;
                double shape = horizontal
                    ? (Gaze(p, "eyeLookOut" + side) - Gaze(p, "eyeLookIn" + side)) * (left ? .01 : -.01)
                    : (Gaze(p, "eyeLookUp" + side) - Gaze(p, "eyeLookDown" + side)) * .01;
                return Math.Max(-1, Math.Min(1, Math.Abs(shape) > Math.Abs(rotation) ? shape : rotation));
            }
            return new[]
            {
                // VTS names the rotations by their effect on screen: yaw, pitch up, tilt right.
                new VtsApiParameter("FaceAngleX", p => p[1][1]),
                new VtsApiParameter("FaceAngleY", p => -p[1][0]),
                new VtsApiParameter("FaceAngleZ", p => -p[1][2]),
                new VtsApiParameter("FacePositionX", p => p[1][3] * 50),
                new VtsApiParameter("FacePositionY", p => p[1][4] * 50),
                new VtsApiParameter("FacePositionZ", p => -p[1][5] * 50),
                new VtsApiParameter("MouthOpen", MouthOpen),
                new VtsApiParameter("VoiceVolumePlusMouthOpen", MouthOpen),
                new VtsApiParameter("MouthSmile", Smile),
                new VtsApiParameter("VoiceFrequencyPlusMouthSmile", Smile),
                new VtsApiParameter("MouthX", p => Shape(p, "mouthLeft") - Shape(p, "mouthRight")),
                new VtsApiParameter("EyeOpenLeft", p => EyeOpen(p, "_L")),
                new VtsApiParameter("EyeOpenRight", p => EyeOpen(p, "_R")),
                new VtsApiParameter("EyeLeftX", p => Eye(p, true, true)),
                new VtsApiParameter("EyeLeftY", p => Eye(p, true, false)),
                new VtsApiParameter("EyeRightX", p => Eye(p, false, true)),
                new VtsApiParameter("EyeRightY", p => Eye(p, false, false)),
                new VtsApiParameter("BrowLeftY", p => Brow(p, "_L")),
                new VtsApiParameter("BrowRightY", p => Brow(p, "_R")),
                new VtsApiParameter("Brows", p => (Brow(p, "_L") + Brow(p, "_R")) / 2),
                new VtsApiParameter("TongueOut", p => Shape(p, "tongueOut")),
                new VtsApiParameter("CheekPuff", p => Channels.StandardFaceValue(p[(int)Track.Face], Channels.CheekPuff) / 100)
            };
        }

        private static VtsApiParameter[] BuildRaw()
        {
            var values = new List<VtsApiParameter>();
            foreach (Track track in Channels.Tracks)
            {
                var channels = Channels.All[(int)track];
                for (int i = 0; i < channels.Length; i++)
                {
                    int index = i;
                    var channel = channels[i];
                    bool shape = channel.Unit == "%";
                    string name;
                    if (shape) name = VtsTrackingPacket.ShapeName(channel.Id);
                    else if (track == Track.Head)
                        name = (i < 3 ? "HeadRotation" : "HeadPosition") + "XYZ"[i % 3];
                    else
                        name = (i < 3 ? "EyeLeftRotation" : "EyeRightRotation") + "XYZ"[i % 3];

                    double Read(double[][] pose)
                    {
                        var lane = pose[(int)track];
                        if (track == Track.Face && (index == Channels.CheekPuffLeft || index == Channels.CheekPuffRight))
                            return Channels.SideCheekPuff(lane, index) / 100;
                        if (track == Track.Face && index == Channels.CheekPuff)
                            return Channels.StandardFaceValue(lane, index) / 100;
                        return lane[index] / (shape ? 100 : 1);
                    }
                    values.Add(new VtsApiParameter("Poseframe" + name, Read,
                        shape ? 0 : channel.Min, shape ? 1 : channel.Max));
                }
            }
            return values.ToArray();
        }
    }
}
