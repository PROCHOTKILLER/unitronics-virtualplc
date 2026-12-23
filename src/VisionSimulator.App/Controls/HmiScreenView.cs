using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using VisionSimulator.Core.Hmi;
using VisionSimulator.Core.Project;

namespace VisionSimulator.App.Controls;

/// <summary>Draws a snapshot of an HMI display and passes touches on as commands.</summary>
/// <remarks>
/// [ARCHITECTURE AND ADR]
/// The control has a logical size equal to the panel resolution from the snapshot; scaling (also at 125/150% DPI) is done
/// by the surrounding <c>Viewbox</c>. A touch goes to <see cref="PressCommand"/> / <see cref="ReleaseCommand"/>, a value
/// entry to <see cref="EditCommand"/> (variable with keypad and trend: click, other numeric variables: double-click), and
/// a click on an element without a function to <see cref="ProbeCommand"/> (diagnostics). The parameter is
/// <see cref="HmiRenderItem"/>; the control does not know the controller memory.
/// </remarks>
public sealed class HmiScreenView : FrameworkElement
{
    public static readonly DependencyProperty EditCommandProperty = DependencyProperty.Register(
        nameof(EditCommand), typeof(ICommand), typeof(HmiScreenView), new PropertyMetadata(null));

    public static readonly DependencyProperty ProbeCommandProperty = DependencyProperty.Register(
        nameof(ProbeCommand), typeof(ICommand), typeof(HmiScreenView), new PropertyMetadata(null));

    public static readonly DependencyProperty ScreenProperty = DependencyProperty.Register(
        nameof(Screen),
        typeof(HmiScreen),
        typeof(HmiScreenView),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnScreenChanged));

    public static readonly DependencyProperty PressCommandProperty = DependencyProperty.Register(
        nameof(PressCommand), typeof(ICommand), typeof(HmiScreenView), new PropertyMetadata(null));

    public static readonly DependencyProperty ReleaseCommandProperty = DependencyProperty.Register(
        nameof(ReleaseCommand), typeof(ICommand), typeof(HmiScreenView), new PropertyMetadata(null));

    private const double FallbackBackgroundLuminance = 0.5;
    private const uint ActiveBorderArgb = 0xFF00E676;
    private const uint IdleBorderArgb = 0xFF7A8696;
    private const uint KeypadBorderArgb = 0xFF2563EB;
    private const uint BargraphSurfaceArgb = 0xFFB8C2CE;
    private const double TextMargin = 2;
    private const double MinimumTextScale = 0.75;
    private const double TextScaleReserve = 0.99;
    private const double SegmentGap = 2;
    private const double MinimumSegmentLength = 2;
    private const double TrendLabelSize = 10;
    private const string FallbackFamily = "Segoe UI";

    private static readonly Typeface DefaultTypeface = CreateTypeface(FallbackFamily, FontWeights.Normal, FontStyles.Normal);
    private static readonly Typeface DefaultButtonTypeface = CreateTypeface(FallbackFamily, FontWeights.SemiBold, FontStyles.Normal);

    private readonly Dictionary<uint, SolidColorBrush> _brushes = [];
    private readonly Dictionary<HmiFont, Typeface> _typefaces = [];
    private HmiRenderItem? _pressed;

    public HmiScreenView()
    {
        ClipToBounds = true;
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;
    }

    public HmiScreen? Screen
    {
        get => (HmiScreen?)GetValue(ScreenProperty);
        set => SetValue(ScreenProperty, value);
    }

    public ICommand? PressCommand
    {
        get => (ICommand?)GetValue(PressCommandProperty);
        set => SetValue(PressCommandProperty, value);
    }

    public ICommand? ReleaseCommand
    {
        get => (ICommand?)GetValue(ReleaseCommandProperty);
        set => SetValue(ReleaseCommandProperty, value);
    }

    public ICommand? EditCommand
    {
        get => (ICommand?)GetValue(EditCommandProperty);
        set => SetValue(EditCommandProperty, value);
    }

    public ICommand? ProbeCommand
    {
        get => (ICommand?)GetValue(ProbeCommandProperty);
        set => SetValue(ProbeCommandProperty, value);
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var size = SizeOf(Screen);
        return new Size(size.Width, size.Height);
    }

    private static HmiScreenSize SizeOf(HmiScreen? screen) => screen?.Size ?? HmiScreenSize.Default;

    // [PERFORMANCE]
    // The snapshot changes with every value change on the display, but the size changes only when the project changes;
    // the window layout is recalculated only in the second case.
    private static void OnScreenChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (SizeOf((HmiScreen?)e.OldValue) != SizeOf((HmiScreen?)e.NewValue))
        {
            ((HmiScreenView)d).InvalidateMeasure();
        }
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);

        var screen = Screen;
        var size = SizeOf(screen);
        var surface = new Rect(0, 0, size.Width, size.Height);
        drawingContext.DrawRectangle(BrushFor(screen?.BackgroundArgb ?? HmiColor.DefaultBackground), null, surface);
        if (screen is null)
        {
            return;
        }

        var pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        foreach (var item in screen.Items)
        {
            DrawItem(drawingContext, item, screen.BackgroundArgb, pixelsPerDip);
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);

        var point = e.GetPosition(this);
        if (HitItem(point, static i => i.TouchAddress is not null) is { } touch)
        {
            _pressed = touch;
            CaptureMouse();
            Execute(PressCommand, touch);
            InvalidateVisual();
            e.Handled = true;
            return;
        }

        if (HitItem(point, static i => IsEditable(i)) is { } edit
            && (edit.IsKeypadEntry || edit.Kind == HmiElementKind.Trend || e.ClickCount >= 2))
        {
            // [WARNINGS AND CONSEQUENCES]
            // The modal window is opened after the mouse event is handled, so that it does not take over an unfinished click.
            Dispatcher.InvokeAsync(() => Execute(EditCommand, edit));
            e.Handled = true;
            return;
        }

        var probe = HitItem(point, static i => i.Kind == HmiElementKind.TouchButton) ?? HitItem(point, static _ => true);
        if (probe is not null)
        {
            Execute(ProbeCommand, probe);
        }
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        ReleasePressed();
        ReleaseMouseCapture();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        ReleasePressed();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Cursor = HitItem(e.GetPosition(this), static i => i.TouchAddress is not null || IsEditable(i)) is null
            ? null
            : Cursors.Hand;
    }

    private static bool IsEditable(HmiRenderItem item) => item.EditAddress is not null || item.AsciiVector is not null;

    private void ReleasePressed()
    {
        var pressed = _pressed;
        _pressed = null;
        if (pressed is not null)
        {
            Execute(ReleaseCommand, pressed);
            InvalidateVisual();
        }
    }

    private static void Execute(ICommand? command, object parameter)
    {
        if (command?.CanExecute(parameter) == true)
        {
            command.Execute(parameter);
        }
    }

    /// <summary>The topmost (last in the list) element under the point that matches the predicate.</summary>
    private HmiRenderItem? HitItem(Point point, Func<HmiRenderItem, bool> predicate)
    {
        var items = Screen?.Items;
        if (items is null)
        {
            return null;
        }

        for (var i = items.Count - 1; i >= 0; i--)
        {
            var item = items[i];
            if (predicate(item) && ItemRect(item).Contains(point))
            {
                return item;
            }
        }

        return null;
    }

    private static Rect ItemRect(HmiRenderItem item) => new(item.X, item.Y, item.Width, item.Height);

    private void DrawItem(DrawingContext dc, HmiRenderItem item, uint backgroundArgb, double pixelsPerDip)
    {
        var rect = ItemRect(item);
        var isPressed = _pressed is not null && _pressed.ElementId == item.ElementId;
        var fill = item.FillArgb;
        var border = item.ForegroundArgb;
        double borderThickness = 1;

        switch (item.Kind)
        {
            case HmiElementKind.TouchButton:
                if (isPressed)
                {
                    fill = Blend(OpaqueOr(fill, backgroundArgb), 0xFF000000, 0.25);
                }
                else if (item.IsActive)
                {
                    fill = Blend(OpaqueOr(fill, backgroundArgb), 0xFFFFFFFF, 0.35);
                    border = ActiveBorderArgb;
                    borderThickness = 2;
                }

                break;
            case HmiElementKind.BitIndicator:
            case HmiElementKind.BinaryIndicator:
                if (item.HasStateStyle)
                {
                    // [INTENT AND RATIONALE]
                    // The project gives the colors of every state, so the display must look as on the controller, without
                    // our own markings.
                    border = HmiColor.Transparent;
                }
                else if (item.IsActive)
                {
                    fill = Blend(OpaqueOr(fill, backgroundArgb), 0xFFFFFFFF, 0.45);
                    border = ActiveBorderArgb;
                    borderThickness = 2;
                }
                else
                {
                    border = IdleBorderArgb;
                }

                break;
            case HmiElementKind.NumericVariable:
            case HmiElementKind.TextList:
            case HmiElementKind.AsciiText:
            case HmiElementKind.Trend:
            case HmiElementKind.StaticText:
            case HmiElementKind.Unknown:
                border = HmiColor.Transparent;
                break;
            case HmiElementKind.Bargraph when item.Bargraph is not null:
                fill = item.ForegroundArgb;
                border = HmiColor.Transparent;
                break;
        }

        if (item.TouchAddress is not null && item.Kind != HmiElementKind.TouchButton && isPressed)
        {
            fill = Blend(OpaqueOr(fill, backgroundArgb), 0xFF000000, 0.25);
        }

        if (item.IsKeypadEntry)
        {
            border = KeypadBorderArgb;
        }

        var pen = border >> 24 == 0 ? null : PenFor(border, borderThickness);
        if (fill >> 24 != 0 || pen is not null)
        {
            dc.DrawRectangle(fill >> 24 == 0 ? null : BrushFor(fill), pen, rect);
        }

        if (item.Trend is { } trend)
        {
            DrawTrend(dc, trend, rect, pixelsPerDip);
            return;
        }

        if (item.Bargraph is { } bargraph)
        {
            DrawSegments(dc, bargraph, rect);
        }
        else if (item.Kind == HmiElementKind.Bargraph && item.Ratio is { } ratio && rect.Width > 2 && rect.Height > 2)
        {
            var bar = new Rect(rect.X + 1, rect.Y + 1, (rect.Width - 2) * ratio, rect.Height - 2);
            if (bar.Width > 0)
            {
                dc.DrawRectangle(BrushFor(item.ForegroundArgb), null, bar);
            }
        }

        DrawText(dc, item, rect, fill, pixelsPerDip);
    }

    // [ALGORITHM AND MATH]
    // The bar length is divided into equal sections of a whole number of pixels: an LED and a fixed gap. The remainder of
    // the division stays at the end in the housing color, so all LEDs have the same size.
    private void DrawSegments(DrawingContext dc, HmiBargraphView bargraph, Rect rect)
    {
        var count = bargraph.SegmentArgb.Count;
        var across = bargraph.Direction == HmiBargraphDirection.Right ? rect.Height : rect.Width;
        var along = bargraph.Direction == HmiBargraphDirection.Right ? rect.Width : rect.Height;
        var thickness = across - (2 * SegmentGap);
        if (count == 0 || thickness <= 0)
        {
            return;
        }

        var pitch = Math.Max(Math.Floor((along - SegmentGap) / count), MinimumSegmentLength + SegmentGap);
        var length = pitch - SegmentGap;
        dc.PushClip(new RectangleGeometry(rect));
        for (var n = 0; n < count; n++)
        {
            var offset = SegmentGap + (n * pitch);
            var segment = bargraph.Direction switch
            {
                HmiBargraphDirection.Right => new Rect(rect.X + offset, rect.Y + SegmentGap, length, thickness),
                HmiBargraphDirection.Down => new Rect(rect.X + SegmentGap, rect.Y + offset, thickness, length),
                _ => new Rect(rect.X + SegmentGap, rect.Bottom - offset - length, thickness, length),
            };
            dc.DrawRectangle(BrushFor(bargraph.SegmentArgb[n]), null, segment);
        }

        dc.Pop();
    }

    // [INTENT AND RATIONALE]
    // Above the chart are the name of the front curve and the recording state, on the left the limits of its axis. Points
    // use the spacing from the project, so the chart fills from the left at the same rate as on the panel.
    private void DrawTrend(DrawingContext dc, HmiTrendView trend, Rect rect, double pixelsPerDip)
    {
        dc.PushClip(new RectangleGeometry(rect));

        var maximum = Label(trend.FrontMaximum, trend.FrontArgb, pixelsPerDip);
        var minimum = Label(trend.FrontMinimum, trend.FrontArgb, pixelsPerDip);
        var name = Label(trend.FrontName, trend.FrontArgb, pixelsPerDip);
        var state = Label(trend.IsRunning ? "Run" : "Stop", trend.TextArgb, pixelsPerDip);

        var labelWidth = Math.Max(maximum.Width, minimum.Width);
        var left = Math.Round(rect.X + labelWidth + (2 * TextMargin));
        var top = Math.Round(rect.Y + name.Height + TextMargin);
        var available = rect.Right - left - TextMargin;
        var plotWidth = trend.PointCount > 1 && trend.PointDistance > 0
            ? Math.Min(available, (trend.PointCount - 1) * trend.PointDistance)
            : available;
        var plotHeight = rect.Bottom - top - TextMargin;
        dc.DrawText(name, new Point(left, rect.Y));
        dc.DrawText(state, new Point(rect.Right - state.Width - TextMargin, rect.Y));

        if (plotWidth > 1 && plotHeight > 1)
        {
            var plot = new Rect(left, top, plotWidth, plotHeight);
            dc.DrawText(maximum, new Point(left - maximum.Width - TextMargin, plot.Top));
            dc.DrawText(minimum, new Point(left - minimum.Width - TextMargin, plot.Bottom - minimum.Height));
            if (trend.ShowGrid)
            {
                DrawGrid(dc, trend, plot);
            }

            dc.DrawLine(PenFor(trend.AxisArgb, 1), plot.BottomLeft, plot.BottomRight);
            dc.DrawLine(PenFor(trend.FrontArgb, 1), plot.TopLeft, plot.BottomLeft);

            var distance = trend.PointDistance > 0 ? trend.PointDistance : plotWidth / Math.Max(1, trend.PointCount - 1);
            dc.PushClip(new RectangleGeometry(plot));
            foreach (var line in trend.Lines)
            {
                DrawCurve(dc, line, plot, distance, trend.DrawLines);
            }

            dc.Pop();
        }

        dc.Pop();
    }

    private void DrawGrid(DrawingContext dc, HmiTrendView trend, Rect plot)
    {
        var pen = PenFor(trend.GridArgb, 1);
        for (var n = 1; n <= trend.TicksX; n++)
        {
            var x = Math.Round(plot.X + (plot.Width * n / trend.TicksX));
            dc.DrawLine(pen, new Point(x, plot.Top), new Point(x, plot.Bottom));
        }

        for (var n = 0; n < trend.TicksY; n++)
        {
            var y = Math.Round(plot.Y + (plot.Height * n / trend.TicksY));
            dc.DrawLine(pen, new Point(plot.Left, y), new Point(plot.Right, y));
        }
    }

    private void DrawCurve(DrawingContext dc, HmiTrendLine line, Rect plot, double distance, bool drawLines)
    {
        var pen = PenFor(line.Argb, 1);
        var brush = BrushFor(line.Argb);
        Point? previous = null;
        for (var n = 0; n < line.Points.Count; n++)
        {
            // [ERROR HANDLING AND EDGE CASES]
            // A missing sample breaks the line; the points on both sides of the gap are not connected.
            if (line.Points[n] is not { } level)
            {
                previous = null;
                continue;
            }

            var point = new Point(plot.X + (n * distance), plot.Bottom - (level * plot.Height));
            if (drawLines && previous is { } start)
            {
                dc.DrawLine(pen, start, point);
            }
            else
            {
                dc.DrawRectangle(brush, null, new Rect(point.X - 0.5, point.Y - 0.5, 1, 1));
            }

            previous = point;
        }
    }

    private FormattedText Label(string text, uint argb, double pixelsPerDip) => new(
        text,
        CultureInfo.CurrentUICulture,
        FlowDirection.LeftToRight,
        DefaultTypeface,
        TrendLabelSize,
        BrushFor(argb),
        pixelsPerDip);

    private void DrawText(DrawingContext dc, HmiRenderItem item, Rect rect, uint fill, double pixelsPerDip)
    {
        if (item.Text.Length == 0)
        {
            return;
        }

        // [INTENT AND RATIONALE]
        // Text has the color from the project, also when it is hard to read: the display must show what the controller
        // shows. The exception is the bar graph, where the simulator adds the value and the bar has the same color as the
        // text.
        var foreground = item.Kind == HmiElementKind.Bargraph
            ? ReadableOn(OpaqueOr(fill, BargraphSurfaceArgb), item.ForegroundArgb)
            : item.ForegroundArgb;

        // [ERROR HANDLING AND EDGE CASES]
        // A project without a font table: the size is chosen to fit the element height.
        var typeface = item.Font is { } font
            ? TypefaceFor(font)
            : item.Kind == HmiElementKind.TouchButton ? DefaultButtonTypeface : DefaultTypeface;
        var fontSize = item.Font?.Size ?? Math.Clamp(rect.Height * 0.55, 9, 11);

        var textWidth = Math.Max(1, rect.Width - (2 * TextMargin));
        var textHeight = Math.Max(1, rect.Height);
        var formatted = new FormattedText(
            item.Text,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            typeface,
            fontSize,
            BrushFor(foreground),
            pixelsPerDip);

        // [ALGORITHM AND MATH]
        // A Windows typeface has slightly different character widths and line spacing than the controller font, so text
        // that fits in the element on the panel may stick out by a few pixels here. It is scaled down proportionally, to
        // 75% at most; longer text is wrapped and trimmed.
        var scale = Math.Min(textWidth / Math.Max(1, formatted.Width), textHeight / Math.Max(1, formatted.Height));
        if (item.Font is not null && scale < 1)
        {
            formatted.SetFontSize(fontSize * Math.Max(MinimumTextScale, scale * TextScaleReserve));
        }

        var (column, row) = ((int)item.Alignment % 3, (int)item.Alignment / 3);
        formatted.MaxTextWidth = textWidth;
        formatted.MaxTextHeight = textHeight;
        formatted.Trimming = TextTrimming.CharacterEllipsis;
        formatted.TextAlignment = column switch
        {
            0 => TextAlignment.Left,
            1 => TextAlignment.Center,
            _ => TextAlignment.Right,
        };

        var top = rect.Y + (Math.Max(0, rect.Height - formatted.Height) * row / 2);
        dc.PushClip(new RectangleGeometry(rect));
        dc.DrawText(formatted, new Point(rect.X + TextMargin, top));
        dc.Pop();
    }

    private Typeface TypefaceFor(HmiFont font)
    {
        if (!_typefaces.TryGetValue(font, out var typeface))
        {
            // [ERROR HANDLING AND EDGE CASES]
            // "MS Sans Serif" is a bitmap font that WPF does not support; its outline equivalent is "Microsoft Sans Serif".
            // When a typeface is not installed in the system, the next one in the list is used.
            var family = font.Family.Equals("MS Sans Serif", StringComparison.OrdinalIgnoreCase) ? "Microsoft Sans Serif" : font.Family;
            typeface = CreateTypeface(
                family.Length == 0 ? FallbackFamily : $"{family}, {FallbackFamily}",
                font.IsBold ? FontWeights.Bold : FontWeights.Normal,
                font.IsItalic ? FontStyles.Italic : FontStyles.Normal);
            _typefaces[font] = typeface;
        }

        return typeface;
    }

    private static Typeface CreateTypeface(string families, FontWeight weight, FontStyle style) =>
        new(new FontFamily(families), style, weight, FontStretches.Normal);

    private SolidColorBrush BrushFor(uint argb)
    {
        if (!_brushes.TryGetValue(argb, out var brush))
        {
            brush = new SolidColorBrush(ToColor(argb));
            brush.Freeze();
            _brushes[argb] = brush;
        }

        return brush;
    }

    private Pen PenFor(uint argb, double thickness)
    {
        var pen = new Pen(BrushFor(argb), thickness);
        pen.Freeze();
        return pen;
    }

    private static Color ToColor(uint argb) =>
        Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

    private static double Luminance(uint argb) =>
        (0.299 * ((argb >> 16) & 0xFF) + 0.587 * ((argb >> 8) & 0xFF) + 0.114 * (argb & 0xFF)) / 255.0;

    // [ALGORITHM AND MATH]
    // If the text color and the background have similar luminance (difference below 0.35), the text becomes white or
    // black depending on the background luminance.
    private static uint ReadableOn(uint backgroundArgb, uint foregroundArgb)
    {
        var background = Luminance(backgroundArgb);
        if (Math.Abs(background - Luminance(foregroundArgb)) >= 0.35)
        {
            return foregroundArgb;
        }

        return background < FallbackBackgroundLuminance ? 0xFFFFFFFF : 0xFF000000;
    }

    private static uint OpaqueOr(uint argb, uint fallbackArgb) => argb >> 24 == 0 ? fallbackArgb : argb;

    private static uint Blend(uint from, uint to, double amount)
    {
        static uint Channel(uint a, uint b, double t, int shift) =>
            (uint)Math.Round((((a >> shift) & 0xFF) * (1 - t)) + (((b >> shift) & 0xFF) * t));

        return 0xFF000000u
            | (Channel(from, to, amount, 16) << 16)
            | (Channel(from, to, amount, 8) << 8)
            | Channel(from, to, amount, 0);
    }
}
