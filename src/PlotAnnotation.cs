using System;
using System.Drawing;

namespace MotorHost
{
    public enum PlotLabelQuadrant { UpperRight, LowerRight, UpperLeft, LowerLeft }
    public sealed class PlotAnnotation
    {
        public readonly FeedbackSample Sample;
        public PlotLabelQuadrant Quadrant = PlotLabelQuadrant.UpperRight;
        public PlotAnnotation(FeedbackSample sample) { Sample = sample; }
        public static PlotLabelQuadrant Direction(PointF anchor, PointF pointer)
        { return pointer.X >= anchor.X ? (pointer.Y <= anchor.Y ? PlotLabelQuadrant.UpperRight : PlotLabelQuadrant.LowerRight) :
                (pointer.Y <= anchor.Y ? PlotLabelQuadrant.UpperLeft : PlotLabelQuadrant.LowerLeft); }
        public static RectangleF Bounds(PointF anchor, SizeF size, PlotLabelQuadrant quadrant)
        {
            bool left = quadrant == PlotLabelQuadrant.UpperLeft || quadrant == PlotLabelQuadrant.LowerLeft;
            bool above = quadrant == PlotLabelQuadrant.UpperLeft || quadrant == PlotLabelQuadrant.UpperRight;
            return new RectangleF(left ? anchor.X - size.Width : anchor.X, above ? anchor.Y - size.Height : anchor.Y, size.Width, size.Height);
        }
    }
}
