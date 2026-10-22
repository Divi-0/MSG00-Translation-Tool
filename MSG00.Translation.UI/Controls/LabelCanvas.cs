using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Input;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using MSG00.Translation.Application.Features.Graphics;

namespace MSG00.Translation.UI.Controls
{
    /// <param name="Before">the area of the label before the drag</param>
    public sealed record LabelDrag(TextLabel Label, PixelRect Before);

    /// <summary>
    /// The graphics preview, enlarged without smoothing, with the areas of the text labels on top. Drag on an empty
    /// spot draws a new area (<see cref="DrawCommand"/>), drag inside an area moves it, drag at its bottom right corner
    /// resizes it; with the color picker (<see cref="IsPicking"/>) or Ctrl+click a click picks a pixel (<see cref="PickCommand"/>).
    /// </summary>
    public class LabelCanvas : Control
    {
        public static readonly StyledProperty<Bitmap?> SourceProperty = AvaloniaProperty.Register<LabelCanvas, Bitmap?>(nameof(Source));

        public static readonly StyledProperty<int> ZoomProperty = AvaloniaProperty.Register<LabelCanvas, int>(nameof(Zoom), 3);

        public static readonly StyledProperty<IEnumerable<TextLabel>?> LabelsProperty =
            AvaloniaProperty.Register<LabelCanvas, IEnumerable<TextLabel>?>(nameof(Labels));

        public static readonly StyledProperty<TextLabel?> SelectedLabelProperty =
            AvaloniaProperty.Register<LabelCanvas, TextLabel?>(nameof(SelectedLabel), defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);

        public static readonly StyledProperty<bool> ShowAreasProperty = AvaloniaProperty.Register<LabelCanvas, bool>(nameof(ShowAreas), true);

        /// <summary>rows below it are not shown by the DS (backgrounds: 192); 0 = none</summary>
        public static readonly StyledProperty<int> VisibleHeightProperty = AvaloniaProperty.Register<LabelCanvas, int>(nameof(VisibleHeight));

        /// <summary>parameter: the new area as <see cref="PixelRect"/></summary>
        public static readonly StyledProperty<ICommand?> DrawCommandProperty = AvaloniaProperty.Register<LabelCanvas, ICommand?>(nameof(DrawCommand));

        /// <summary>after a label was moved or resized with the mouse; parameter: <see cref="LabelDrag"/> with its area before</summary>
        public static readonly StyledProperty<ICommand?> DraggedCommandProperty = AvaloniaProperty.Register<LabelCanvas, ICommand?>(nameof(DraggedCommand));

        /// <summary>parameter: the pixel as <see cref="PixelPoint"/></summary>
        public static readonly StyledProperty<ICommand?> PickCommandProperty = AvaloniaProperty.Register<LabelCanvas, ICommand?>(nameof(PickCommand));

        /// <summary>color picker tool: a click picks the pixel (<see cref="PickCommand"/>) instead of drawing or moving</summary>
        public static readonly StyledProperty<bool> IsPickingProperty = AvaloniaProperty.Register<LabelCanvas, bool>(nameof(IsPicking));

        /// <summary>"x, y" of the pixel under the mouse</summary>
        public static readonly StyledProperty<string> PointerInfoProperty =
            AvaloniaProperty.Register<LabelCanvas, string>(nameof(PointerInfo), string.Empty, defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);

        private static readonly IPen AreaPen = new Pen(new SolidColorBrush(Color.FromArgb(200, 0, 255, 255)), 1, DashStyle.Dash);
        private static readonly IPen SelectedPen = new Pen(Brushes.Yellow, 1);
        private static readonly IPen ScreenEndPen = new Pen(new SolidColorBrush(Color.FromArgb(160, 255, 0, 255)), 1, DashStyle.Dot);

        private enum DragMode { None, Draw, Move, Resize }

        private DragMode _drag;
        private PixelPoint _start;
        private PixelPoint _current;
        private PixelPoint _labelStart;
        private PixelSize _sizeStart;

        public LabelCanvas()
        {
            // focus on click, so Ctrl+Z / Ctrl+Y go to the editor and not to a text box of the label panel
            Focusable = true;
            Cursor = new Cursor(StandardCursorType.Cross);
        }

        protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
        {
            base.OnPropertyChanged(change);
            if (change.Property == IsPickingProperty)
            {
                Cursor = new Cursor(IsPicking ? StandardCursorType.Hand : StandardCursorType.Cross);
            }
        }

        static LabelCanvas()
        {
            AffectsRender<LabelCanvas>(SourceProperty, ZoomProperty, LabelsProperty, SelectedLabelProperty, ShowAreasProperty, VisibleHeightProperty);
            AffectsMeasure<LabelCanvas>(SourceProperty, ZoomProperty);
        }

        public Bitmap? Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }

        public int Zoom { get => GetValue(ZoomProperty); set => SetValue(ZoomProperty, value); }

        public IEnumerable<TextLabel>? Labels { get => GetValue(LabelsProperty); set => SetValue(LabelsProperty, value); }

        public TextLabel? SelectedLabel { get => GetValue(SelectedLabelProperty); set => SetValue(SelectedLabelProperty, value); }

        public bool ShowAreas { get => GetValue(ShowAreasProperty); set => SetValue(ShowAreasProperty, value); }

        public int VisibleHeight { get => GetValue(VisibleHeightProperty); set => SetValue(VisibleHeightProperty, value); }

        public ICommand? DrawCommand { get => GetValue(DrawCommandProperty); set => SetValue(DrawCommandProperty, value); }

        public ICommand? DraggedCommand { get => GetValue(DraggedCommandProperty); set => SetValue(DraggedCommandProperty, value); }

        public ICommand? PickCommand { get => GetValue(PickCommandProperty); set => SetValue(PickCommandProperty, value); }

        public bool IsPicking { get => GetValue(IsPickingProperty); set => SetValue(IsPickingProperty, value); }

        public string PointerInfo { get => GetValue(PointerInfoProperty); set => SetValue(PointerInfoProperty, value); }

        private int Scale => Math.Max(1, Zoom);

        protected override Size MeasureOverride(Size availableSize) =>
            Source is { } source ? new Size(source.PixelSize.Width * Scale, source.PixelSize.Height * Scale) : default;

        public override void Render(DrawingContext context)
        {
            if (Source is not { } source)
            {
                return;
            }

            context.FillRectangle(new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x20)), new Rect(Bounds.Size));
            using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = Avalonia.Media.Imaging.BitmapInterpolationMode.None }))
            {
                context.DrawImage(source, new Rect(0, 0, source.PixelSize.Width * Scale, source.PixelSize.Height * Scale));
            }

            if (VisibleHeight > 0 && VisibleHeight < source.PixelSize.Height)
            {
                context.DrawLine(ScreenEndPen, new Point(0, VisibleHeight * Scale + 0.5), new Point(source.PixelSize.Width * Scale, VisibleHeight * Scale + 0.5));
            }

            if (ShowAreas)
            {
                foreach (var label in Labels ?? [])
                {
                    context.DrawRectangle(null, label == SelectedLabel ? SelectedPen : AreaPen, ScreenRect(label.X, label.Y, label.W, label.H));
                }

                if (SelectedLabel is { } selected)
                {
                    // resize handle
                    var r = ScreenRect(selected.X, selected.Y, selected.W, selected.H);
                    context.FillRectangle(Brushes.Yellow, new Rect(r.Right - 3, r.Bottom - 3, 6, 6));
                }
            }

            if (_drag == DragMode.Draw)
            {
                var area = DrawnArea();
                context.DrawRectangle(null, SelectedPen, ScreenRect(area.X, area.Y, area.Width, area.Height));
            }
        }

        protected override void OnPointerPressed(PointerPressedEventArgs e)
        {
            base.OnPointerPressed(e);
            if (Source == null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
            {
                return;
            }

            Focus();
            var position = e.GetPosition(this);
            var pixel = ToPixel(position);
            if (IsPicking || e.KeyModifiers.HasFlag(KeyModifiers.Control))
            {
                if (PickCommand?.CanExecute(pixel) == true)
                {
                    PickCommand.Execute(pixel);
                }

                return;
            }

            _start = _current = pixel;
            if (SelectedLabel is { } selected && ShowAreas)
            {
                var r = ScreenRect(selected.X, selected.Y, selected.W, selected.H);
                if (Math.Abs(position.X - r.Right) <= 4 && Math.Abs(position.Y - r.Bottom) <= 4)
                {
                    _drag = DragMode.Resize;
                    _sizeStart = new PixelSize(selected.W, selected.H);
                    e.Pointer.Capture(this);
                    return;
                }
            }

            var hit = ShowAreas ? (Labels ?? []).LastOrDefault(x => pixel.X >= x.X && pixel.X < x.X + x.W && pixel.Y >= x.Y && pixel.Y < x.Y + x.H) : null;
            if (hit != null)
            {
                SelectedLabel = hit;
                _drag = DragMode.Move;
                _labelStart = new PixelPoint(hit.X, hit.Y);
            }
            else
            {
                _drag = DragMode.Draw;
            }

            e.Pointer.Capture(this);
        }

        protected override void OnPointerMoved(PointerEventArgs e)
        {
            base.OnPointerMoved(e);
            if (Source == null)
            {
                return;
            }

            var pixel = ToPixel(e.GetPosition(this));
            PointerInfo = $"x {pixel.X}, y {pixel.Y}";
            if (pixel == _current)
            {
                return;
            }

            _current = pixel;
            switch (_drag)
            {
                case DragMode.Move when SelectedLabel is { } label:
                    label.X = _labelStart.X + pixel.X - _start.X;
                    label.Y = _labelStart.Y + pixel.Y - _start.Y;
                    break;
                case DragMode.Resize when SelectedLabel is { } label:
                    label.W = _sizeStart.Width + pixel.X - _start.X;
                    label.H = _sizeStart.Height + pixel.Y - _start.Y;
                    break;
                case DragMode.Draw:
                    InvalidateVisual();
                    break;
            }
        }

        protected override void OnPointerReleased(PointerReleasedEventArgs e)
        {
            base.OnPointerReleased(e);
            if (_drag is DragMode.Move or DragMode.Resize && SelectedLabel is { } label)
            {
                var before = _drag == DragMode.Move
                    ? new PixelRect(_labelStart.X, _labelStart.Y, label.W, label.H)
                    : new PixelRect(label.X, label.Y, _sizeStart.Width, _sizeStart.Height);
                var drag = new LabelDrag(label, before);
                if (before != new PixelRect(label.X, label.Y, label.W, label.H) && DraggedCommand?.CanExecute(drag) == true)
                {
                    DraggedCommand.Execute(drag);
                }
            }

            if (_drag == DragMode.Draw)
            {
                var area = DrawnArea();
                if (area.Width >= 2 && area.Height >= 2 && DrawCommand?.CanExecute(area) == true)
                {
                    DrawCommand.Execute(area);
                }
                else
                {
                    SelectedLabel = null;
                }
            }

            _drag = DragMode.None;
            e.Pointer.Capture(null);
            InvalidateVisual();
        }

        protected override void OnPointerExited(PointerEventArgs e)
        {
            base.OnPointerExited(e);
            PointerInfo = string.Empty;
        }

        /// <summary>the pixels from the press to the current position, both included</summary>
        private PixelRect DrawnArea()
        {
            var (x0, x1) = (Math.Min(_start.X, _current.X), Math.Max(_start.X, _current.X));
            var (y0, y1) = (Math.Min(_start.Y, _current.Y), Math.Max(_start.Y, _current.Y));
            return new PixelRect(x0, y0, x1 - x0 + 1, y1 - y0 + 1);
        }

        private PixelPoint ToPixel(Point position)
        {
            var size = Source!.PixelSize;
            return new PixelPoint(Math.Clamp((int)(position.X / Scale), 0, size.Width - 1), Math.Clamp((int)(position.Y / Scale), 0, size.Height - 1));
        }

        /// <summary>outline of pixels x..x+w-1, drawn on the pixel edges</summary>
        private Rect ScreenRect(int x, int y, int w, int h) => new(x * Scale + 0.5, y * Scale + 0.5, w * Scale - 1, h * Scale - 1);
    }
}
