﻿using Android.Content;
using Android.Views;
using SkiaSharp;
using SkiaSharp.Views.Android;
using System.Numerics;
using UILayout;

namespace AndroidPlayer
{
    /// <summary>
    /// An Android view showing a SkiaLayout, the Skia LayoutWindow's counterpart on Android. Skia draws on the CPU
    /// (SKCanvasView).
    ///
    /// - Sizes are layout units: the view's pixels follow the display's density (1 = 160 dpi), snapped by the layout to
    ///   an image density.
    /// - Touches go to the layout (the first finger).
    /// - The layout is updated once per display frame (Choreographer) on the UI thread while the view is attached, and
    ///   drawn when something is dirty. The whole view is drawn: Android doesn't keep what was drawn before.
    /// </summary>
    public class LayoutView : SKCanvasView, Choreographer.IFrameCallback
    {
        // The scale drawn at (the layout's TotalScale, when last applied)
        float scale;
        int pixelsWidth, pixelsHeight;
        long lastFrameNanos;
        bool attached;

        /// <summary>
        /// Creates the view with <paramref name="layout"/> attached: once this returns, the layout can build its
        /// elements (for example its RootUIElement), and not before: elements take the theme's images and fonts, which
        /// load here.
        /// </summary>
        public LayoutView(Context context, SkiaLayout layout)
            : base(context)
        {
            SkiaLayout = layout ?? throw new ArgumentNullException(nameof(layout));

            // The layout snaps it (with its own zoom) to an image density; then its images load at that density
            layout.DisplayScale = context.Resources?.DisplayMetrics?.Density ?? 1;

            layout.LoadImages();

            scale = layout.TotalScale;

            Touch += OnTouch;
        }

        /// <summary>The layout drawn in the view.</summary>
        public SkiaLayout SkiaLayout { get; }

        /// <summary>What shows where the layout draws nothing (black by default).</summary>
        public UIColor ClearColor { get; set; } = UIColor.Black;

        protected override void OnAttachedToWindow()
        {
            base.OnAttachedToWindow();

            attached = true;
            lastFrameNanos = 0;

            Choreographer.Instance?.PostFrameCallback(this);
        }

        protected override void OnDetachedFromWindow()
        {
            attached = false;

            Choreographer.Instance?.RemoveFrameCallback(this);

            base.OnDetachedFromWindow();
        }

        public void DoFrame(long frameTimeNanos)
        {
            if (!attached)
                return;

            float secondsElapsed = (lastFrameNanos == 0) ? 0 : (float)((frameTimeNanos - lastFrameNanos) / 1e9);

            lastFrameNanos = frameTimeNanos;

            // The app changed its zoom (SkiaLayout.Scale): the layout gets new bounds in units
            if (SkiaLayout.TotalScale != scale)
            {
                scale = SkiaLayout.TotalScale;

                SetLayoutBounds();
            }

            SkiaLayout.Update(secondsElapsed);

            if (SkiaLayout.HaveDirty)
                Invalidate();

            Choreographer.Instance?.PostFrameCallback(this);
        }

        protected override void OnPaintSurface(SKPaintSurfaceEventArgs e)
        {
            base.OnPaintSurface(e);

            if ((e.Info.Width != pixelsWidth) || (e.Info.Height != pixelsHeight))
            {
                pixelsWidth = e.Info.Width;
                pixelsHeight = e.Info.Height;

                SetLayoutBounds();
            }

            SKCanvas canvas = e.Surface.Canvas;

            canvas.Clear(ClearColor.NativeColor);
            canvas.SetMatrix(SKMatrix.CreateScale(scale, scale));

            SkiaLayout.GraphicsContext.Canvas = canvas;

            SkiaLayout.AddDirtyRect(SkiaLayout.Bounds);

            SkiaLayout.GraphicsContext.BeginDraw();
            SkiaLayout.Draw();
            SkiaLayout.GraphicsContext.EndDraw();

            SkiaLayout.GraphicsContext.Canvas = null;
        }

        // The view's size in pixels, the layout's bounds in units
        void SetLayoutBounds()
        {
            if ((pixelsWidth <= 0) || (pixelsHeight <= 0))
                return;

            SkiaLayout.SetBounds(new RectF(0, 0, pixelsWidth / scale, pixelsHeight / scale));
            SkiaLayout.UpdateLayout();
            SkiaLayout.AddDirtyRect(SkiaLayout.Bounds);
        }

        void OnTouch(object? sender, TouchEventArgs e)
        {
            MotionEvent? motionEvent = e.Event;

            e.Handled = true;

            if (motionEvent == null)
                return;

            ETouchState state;

            switch (motionEvent.ActionMasked)
            {
                case MotionEventActions.Down:
                    state = ETouchState.Pressed;
                    break;

                case MotionEventActions.Move:
                    state = ETouchState.Moved;
                    break;

                case MotionEventActions.Up:
                case MotionEventActions.Cancel:
                    state = ETouchState.Released;
                    break;

                default:
                    return;
            }

            Vector2 position = new Vector2(motionEvent.GetX() / scale, motionEvent.GetY() / scale);

            SkiaLayout.HandleTouch(new Touch { Position = position, TouchState = state });
        }
    }
}
