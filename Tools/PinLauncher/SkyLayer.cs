using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace PinLauncher
{
    /// <summary>Static star field plus, every few seconds, one meteor crossing the sky (the "fire fall").
    /// The render loop only runs while a meteor is on screen; nothing animates when Windows animations are off.</summary>
    internal sealed class SkyLayer : FrameworkElement
    {
        private readonly List<Star> stars = new List<Star>();
        private readonly Random rng = new Random(1962);
        private readonly DispatcherTimer spawnTimer = new DispatcherTimer();
        private Meteor meteor;
        private TimeSpan last;
        private bool rendering;
        private DrawingGroup starCache;
        private Size starSize;

        public SkyLayer()
        {
            for (int i = 0; i < 170; i++)
            {
                stars.Add(new Star
                {
                    X = rng.NextDouble(),
                    Y = Math.Pow(rng.NextDouble(), 1.35) * 0.82,   // denser near the top, none on the planet
                    R = rng.NextDouble() < 0.08 ? 1.3 : 0.55 + (rng.NextDouble() * 0.5),
                    A = 0.18 + (rng.NextDouble() * 0.6),
                    Tint = rng.Next(10),
                });
            }

            spawnTimer.Tick += (s, e) => Spawn();
            Loaded += (s, e) =>
            {
                if (!SystemParameters.ClientAreaAnimation) return;
                spawnTimer.Interval = TimeSpan.FromSeconds(2.2);
                spawnTimer.Start();
            };
            Unloaded += (s, e) =>
            {
                spawnTimer.Stop();
                StopLoop();
            };
        }

        /// <summary>Forces a meteor at a given progress (used by the off-screen preview renderer).</summary>
        public void Freeze(double progress)
        {
            spawnTimer.Stop();
            Spawn();
            if (meteor != null) meteor.T = meteor.Duration * progress;
            StopLoop();
            InvalidateVisual();
        }

        private void Spawn()
        {
            spawnTimer.Interval = TimeSpan.FromSeconds(6 + (rng.NextDouble() * 7));
            if (ActualWidth < 10 || meteor != null) return;
            var w = ActualWidth;
            var startX = w * (0.25 + (rng.NextDouble() * 0.55));
            meteor = new Meteor
            {
                X0 = startX,
                Y0 = -20,
                Dx = -(260 + (rng.NextDouble() * 220)),
                Dy = 230 + (rng.NextDouble() * 140),
                Duration = 1.15 + (rng.NextDouble() * 0.5),
                T = 0,
            };
            if (!rendering)
            {
                rendering = true;
                last = TimeSpan.Zero;
                CompositionTarget.Rendering += OnFrame;
            }
        }

        private void StopLoop()
        {
            if (!rendering) return;
            rendering = false;
            CompositionTarget.Rendering -= OnFrame;
        }

        private void OnFrame(object sender, EventArgs e)
        {
            var now = ((RenderingEventArgs)e).RenderingTime;
            if (last == TimeSpan.Zero) last = now;
            var dt = Math.Min(0.05, (now - last).TotalSeconds);
            last = now;
            if (meteor != null)
            {
                meteor.T += dt;
                if (meteor.T > meteor.Duration)
                {
                    meteor = null;
                    StopLoop();
                }
            }

            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            var size = new Size(ActualWidth, ActualHeight);
            if (starCache == null || size != starSize)
            {
                starSize = size;
                starCache = BuildStars(size);
            }

            dc.DrawDrawing(starCache);
            if (meteor == null) return;

            var p = meteor.T / meteor.Duration;
            var ease = 1 - Math.Pow(1 - p, 1.6);
            var head = new Point(meteor.X0 + (meteor.Dx * ease), meteor.Y0 + (meteor.Dy * ease));
            var fade = p < 0.15 ? p / 0.15 : (p > 0.75 ? (1 - p) / 0.25 : 1);
            var len = 170 * fade;
            var dir = new Vector(meteor.Dx, meteor.Dy);
            dir.Normalize();
            var tail = head - (dir * len);

            var trail = new LinearGradientBrush
            {
                MappingMode = BrushMappingMode.Absolute,
                StartPoint = tail,
                EndPoint = head,
                GradientStops =
                {
                    new GradientStop(Color.FromArgb(0, 255, 181, 71), 0),
                    new GradientStop(Color.FromArgb((byte)(150 * fade), 255, 181, 71), 0.7),
                    new GradientStop(Color.FromArgb((byte)(255 * fade), 255, 244, 225), 1),
                },
            };
            dc.DrawLine(new Pen(trail, 2.2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, tail, head);

            var glow = new RadialGradientBrush(Color.FromArgb((byte)(170 * fade), 255, 205, 140), Color.FromArgb(0, 255, 181, 71));
            dc.DrawEllipse(glow, null, head, 9, 9);
        }

        private DrawingGroup BuildStars(Size size)
        {
            var g = new DrawingGroup();
            using (var dc = g.Open())
            {
                foreach (var s in stars)
                {
                    var c = s.Tint == 0 ? Color.FromRgb(94, 240, 224) : s.Tint == 1 ? Color.FromRgb(199, 168, 255) : Color.FromRgb(243, 239, 255);
                    var brush = new SolidColorBrush(Color.FromArgb((byte)(255 * s.A), c.R, c.G, c.B));
                    brush.Freeze();
                    dc.DrawEllipse(brush, null, new Point(s.X * size.Width, s.Y * size.Height), s.R, s.R);
                }
            }

            g.Freeze();
            return g;
        }

        private sealed class Star
        {
            public double X, Y, R, A;
            public int Tint;
        }

        private sealed class Meteor
        {
            public double X0, Y0, Dx, Dy, Duration, T;
        }
    }
}
