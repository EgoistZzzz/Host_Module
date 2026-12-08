using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace MotorHost
{
    public sealed partial class MainForm
    {
        static void CheckAnnotationCorners(FeedbackPlot plot)
        {
            PlotAnnotation[] selected = plot.Annotations;
            for (int i = 0; i < selected.Length; i++)
            {
                Point anchor; if (!plot.TryGetSampleLocation(selected[i].Sample, out anchor)) continue;
                RectangleF box = plot.AnnotationBounds(i);
                if (Math.Min(Math.Abs(box.Left - anchor.X), Math.Abs(box.Right - anchor.X)) > 1.01 ||
                    Math.Min(Math.Abs(box.Top - anchor.Y), Math.Abs(box.Bottom - anchor.Y)) > 1.01)
                    throw new Exception("数据卡片的角离开了数据点");
            }
        }
        void VerifyMultiPlotInteractionForSmoke(string directory)
        {
            Size original = ClientSize; int oldWindow = curves.WindowSeconds;
            curves.SetMode(MotionMode.Position); curves.WindowSeconds = 10; curves.SetExpanded(true);
            curves.SetManualScaling(true); curves.SyncXAxes = false;
            var feedback = new Feedback { Mode = 3, Profile = SelectedProtocol };
            for (int i = 0; i <= 100; i++)
            {
                feedback.Position = (i - 50) / 25f; feedback.Speed = (i - 50) / 100f; feedback.Iq = (i - 50) / 250f;
                curves.AddFeedback(200 + i * .1, feedback);
            }
            curves.RefreshPlots(); curves.SetPaused(true);
            FeedbackPlot angle = curves.GetPlot(0), speed = curves.GetPlot(1), iq = curves.GetPlot(2);
            angle.View.X = new PlotAxisRange(0, 10); angle.View.Y = new PlotAxisRange(-5, 5);
            foreach (int index in new int[] { 20, 50, 80 })
            {
                Point point; if (!angle.TryGetSampleLocation(angle.Samples[index], out point)) throw new Exception("多选样本不可见");
                ClickPointForSmoke(angle, point, 0);
            }
            if (angle.Annotations.Length != 3 || speed.Annotations.Length != 0 || iq.Annotations.Length != 0)
                throw new Exception("未保留三个独立数据标记");
            Point first; angle.TryGetSampleLocation(angle.Samples[20], out first);
            ClickPointForSmoke(angle, first, 0); if (angle.Annotations.Length != 2) throw new Exception("重复点击未取消单个标记");
            ClickPointForSmoke(angle, first, 0); if (angle.Annotations.Length != 3) throw new Exception("重新添加标记失败");
            CheckAnnotationCorners(angle);
            PlotAnnotation middle = null; int middleIndex = -1;
            for (int i = 0; i < angle.Annotations.Length; i++)
                if (Math.Abs(angle.Annotations[i].Sample.Seconds - 5) < .001) { middle = angle.Annotations[i]; middleIndex = i; }
            if (middle == null) throw new Exception("中间标记丢失");
            RectangleF card = angle.AnnotationBounds(middleIndex); Point anchorPoint; angle.TryGetSampleLocation(middle.Sample, out anchorPoint);
            Point body = Point.Round(new PointF(card.Left + card.Width * .6f, card.Top + card.Height * .5f));
            foreach (FeedbackPlot plot in new FeedbackPlot[] { speed, iq })
            { Point point; if (!plot.TryGetSampleLocation(plot.Samples[50], out point) || !plot.SelectPointAt(point)) throw new Exception("清除标签检查缺少跨图标记"); }
            int historyCount = curves.History.Count, displayCount = curves.DisplayCount;
            var savedViews = new PlotAxisRange[] { angle.View.X, angle.View.Y, speed.View.X, speed.View.Y, iq.View.X, iq.View.Y };
            if (!angle.BeginAnnotationDrag(body)) throw new Exception("清除标签前未进入卡片拖动");
            var clearButton = (Button)curves.Controls.Find("clearDataLabels", true)[0]; clearButton.PerformClick();
            foreach (FeedbackPlot plot in new FeedbackPlot[] { angle, speed, iq })
                if (plot.Annotations.Length != 0 || plot.Capture || plot.IsDraggingAnnotation) throw new Exception("一键清除未删除全部曲线标签或未释放捕获");
            var afterViews = new PlotAxisRange[] { angle.View.X, angle.View.Y, speed.View.X, speed.View.Y, iq.View.X, iq.View.Y };
            for (int i = 0; i < savedViews.Length; i++)
                if (savedViews[i].Minimum != afterViews[i].Minimum || savedViews[i].Maximum != afterViews[i].Maximum)
                    throw new Exception("清除标签改变了坐标范围");
            if (!curves.Paused || curves.History.Count != historyCount || curves.DisplayCount != displayCount)
                throw new Exception("清除标签改变了数据或暂停状态");
            clearButton.PerformClick();
            curves.SaveImage(Path.Combine(directory, "labels-cleared-export.png"));
            SaveScreenshot(Path.Combine(directory, "labels-cleared.png"));
            foreach (int index in new int[] { 20, 50, 80 })
            { Point point; angle.TryGetSampleLocation(angle.Samples[index], out point); angle.SelectPointAt(point); }
            for (int i = 0; i < angle.Annotations.Length; i++)
                if (Math.Abs(angle.Annotations[i].Sample.Seconds - 5) < .001) { middle = angle.Annotations[i]; middleIndex = i; }
            card = angle.AnnotationBounds(middleIndex); angle.TryGetSampleLocation(middle.Sample, out anchorPoint);
            body = Point.Round(new PointF(card.Left + card.Width * .6f, card.Top + card.Height * .5f));
            var flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(FeedbackPlot).GetMethod("OnMouseDown", flags).Invoke(angle, new object[] { new MouseEventArgs(MouseButtons.Left, 1, body.X, body.Y, 0) });
            if (!angle.IsDraggingAnnotation || angle.IsPanning) throw new Exception("拖动卡片错误地开始平移曲线");
            PlotAxisRange beforeX = angle.View.X, beforeY = angle.View.Y;
            foreach (PlotLabelQuadrant quadrant in Enum.GetValues(typeof(PlotLabelQuadrant)))
            {
                RectangleF desired = PlotAnnotation.Bounds(anchorPoint, card.Size, quadrant);
                Point pointer = Point.Round(new PointF(desired.Left + desired.Width * .6f, desired.Top + desired.Height * .5f));
                typeof(FeedbackPlot).GetMethod("OnMouseMove", flags).Invoke(angle, new object[] { new MouseEventArgs(MouseButtons.Left, 0, pointer.X, pointer.Y, 0) });
                if (middle.Quadrant != quadrant) throw new Exception("卡片未移动到指定象限：" + quadrant);
                CheckAnnotationCorners(angle);
                RectangleF displayed = angle.AnnotationBounds(angle.Annotations.Length - 1);
                if (PlotAnnotation.Direction(anchorPoint, new PointF(displayed.Left + displayed.Width / 2, displayed.Top + displayed.Height / 2)) != quadrant)
                    throw new Exception("中央数据卡片未显示在所选象限");
                if (angle.View.X.Minimum != beforeX.Minimum || angle.View.Y.Minimum != beforeY.Minimum || angle.Annotations.Length != 3)
                    throw new Exception("卡片拖动修改了曲线范围或其他标记");
                SaveScreenshot(Path.Combine(directory, "annotation-" + quadrant + ".png"));
            }
            typeof(FeedbackPlot).GetMethod("OnMouseMove", flags).Invoke(angle, new object[] { new MouseEventArgs(MouseButtons.Left, 0, body.X, body.Y, 0) });
            if (middle.Quadrant != PlotAnnotation.Direction(anchorPoint, body)) throw new Exception("拖回起始位置后卡片方向未恢复");
            typeof(FeedbackPlot).GetMethod("OnMouseUp", flags).Invoke(angle, new object[] { new MouseEventArgs(MouseButtons.Left, 1, body.X, body.Y, 0) });
            if (angle.Capture || angle.IsDraggingAnnotation) throw new Exception("卡片拖动未释放鼠标捕获");
            WheelForSmoke(angle, PlotZoomRegion.PlotArea, 120); DragForSmoke(angle, PlotZoomRegion.XAxis, -20, 0); CheckAnnotationCorners(angle);
            curves.SaveImage(Path.Combine(directory, "multiple-annotations-export.png"));
            ClientSize = new Size(1100, 700); CheckAnnotationCorners(angle); SaveScreenshot(Path.Combine(directory, "multiple-annotations-small.png")); ClientSize = original;
            curves.AddFeedback(220, feedback); curves.RefreshPlots();
            if (angle.Annotations.Length != 3) throw new Exception("暂停快照标记丢失");
            curves.SetPaused(false); if (angle.Annotations.Length != 3) throw new Exception("仍保留的真实采样点标记被移除");
            bool draggingBeforeExpiry = false;
            for (int i = 0; i < angle.Annotations.Length; i++)
            {
                RectangleF box = angle.AnnotationBounds(i);
                if (!box.IsEmpty && angle.BeginAnnotationDrag(Point.Round(new PointF(box.Left + box.Width * .6f, box.Top + box.Height * .5f))))
                { draggingBeforeExpiry = true; break; }
            }
            if (!draggingBeforeExpiry) throw new Exception("缓存过期检查未开始卡片拖动");
            curves.AddFeedback(342, feedback); curves.RefreshPlots();
            if (angle.Annotations.Length != 0 || angle.Capture || angle.IsDraggingAnnotation) throw new Exception("缓存过期后仍保留旧标记或拖动捕获");

            curves.Clear(); curves.SetManualScaling(false); curves.SyncXAxes = false;
            for (int i = 0; i <= 20; i++) { feedback.Position = i; feedback.Speed = i / 10f; curves.AddFeedback(i, feedback); }
            curves.RefreshPlots(); WheelForSmoke(angle, PlotZoomRegion.XAxis, 120);
            if (angle.View.AutoX || !angle.View.AutoY || !speed.View.AutoX) throw new Exception("直接X滚轮未保留独立Y自动状态");
            double fixedEnd = angle.EndSeconds;
            feedback.Position = 21; curves.AddFeedback(21, feedback); curves.RefreshPlots();
            if (angle.EndSeconds != fixedEnd || speed.EndSeconds != 21) throw new Exception("自定义X被覆盖或其他X停止跟随");
            DoubleClickAxisForSmoke(angle, PlotZoomRegion.XAxis);
            feedback.Position = 22; curves.AddFeedback(22, feedback); curves.RefreshPlots();
            if (!angle.View.AutoX || angle.EndSeconds != 22) throw new Exception("双击X仅一次适配，未持续恢复跟随");
            WheelForSmoke(angle, PlotZoomRegion.YAxis, 120); PlotAxisRange heldY = angle.View.Y;
            feedback.Position = 100; curves.AddFeedback(23, feedback); curves.RefreshPlots();
            if (angle.View.AutoY || !angle.View.AutoX || angle.View.Y.Minimum != heldY.Minimum || angle.View.Y.Maximum != heldY.Maximum || angle.EndSeconds != 23)
                throw new Exception("单独Y缩放影响了X自动跟随");
            DoubleClickAxisForSmoke(angle, PlotZoomRegion.YAxis); feedback.Position = 200; curves.AddFeedback(24, feedback); curves.RefreshPlots();
            if (!angle.View.AutoY || angle.View.Y.Maximum <= 200 || angle.EndSeconds != 24) throw new Exception("双击Y未恢复持续自动适配");
            WheelForSmoke(angle, PlotZoomRegion.XAxis, 120); heldY = angle.View.Y; fixedEnd = angle.EndSeconds;
            WheelForSmoke(angle, PlotZoomRegion.YAxis, 120); DoubleClickAxisForSmoke(angle, PlotZoomRegion.YAxis);
            if (angle.View.AutoX || !angle.View.AutoY || angle.EndSeconds != fixedEnd) throw new Exception("双击Y改变了自定义X状态");
            curves.SyncXAxes = true; DoubleClickAxisForSmoke(angle, PlotZoomRegion.XAxis);
            feedback.Position = 25; curves.AddFeedback(25, feedback); curves.RefreshPlots();
            if (!speed.View.AutoX || !iq.View.AutoX || angle.EndSeconds != 25 || speed.EndSeconds != 25 || iq.EndSeconds != 25)
                throw new Exception("同步X恢复自动失败");
            Point samplePoint; if (!angle.TryGetSampleLocation(angle.Samples[angle.Samples.Length - 1], out samplePoint)) throw new Exception("恢复自动后点不可见");
            angle.SelectPointAt(samplePoint); int labelsBeforeDoubleClick = angle.Annotations.Length;
            if (labelsBeforeDoubleClick != 1) throw new Exception("右边界上的最新实际样本无法选择");
            WheelForSmoke(angle, PlotZoomRegion.PlotArea, 120); DoubleClickAxisForSmoke(angle, PlotZoomRegion.PlotArea);
            if (curves.ManualScaling || angle.Annotations.Length != labelsBeforeDoubleClick || !speed.View.AutoY)
                throw new Exception("绘图区双击未恢复全部自动或误清标记");
            curves.SetPaused(true); feedback.Position = 1000; curves.AddFeedback(100, feedback);
            DoubleClickAxisForSmoke(angle, PlotZoomRegion.PlotArea);
            if (angle.EndSeconds != 25) throw new Exception("暂停时自动恢复使用了冻结快照以外的数据");
            curves.SetPaused(false); if (angle.EndSeconds != 100 || angle.View.Y.Maximum <= 1000) throw new Exception("继续显示未恢复自动跟随");
            SaveScreenshot(Path.Combine(directory, "per-axis-auto-restored.png"));
            curves.Clear(); curves.SetManualScaling(false); curves.SyncXAxes = true; curves.WindowSeconds = oldWindow; curves.SetExpanded(false); ClientSize = original;
            File.WriteAllText(Path.Combine(directory, "multi-annotation-auto-check.txt"),
                "PASS: additive point selection and individual toggle; one-click clear removes all plot labels and cancels card drag without changing cached/display data, ranges or pause; independent anchored cards in all four quadrants, drag without pan and capture release; anchors survive zoom/pan/resize/PNG; frozen snapshots and expiry; direct wheel from auto; independent persistent X/Y auto restore; X sync; plot double-click restores all axes and preserves labels; pause/resume. No physical port opened.");
        }
    }
}
