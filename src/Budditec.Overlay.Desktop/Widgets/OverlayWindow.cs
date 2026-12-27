using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using Budditec.Overlay.Core.Settings;
using Budditec.Overlay.Desktop.Platform;

namespace Budditec.Overlay.Desktop.Widgets;

/// <summary>
/// A transparent, borderless, always-on-top widget window. Click-through normally. In edit mode it shows a frame:
/// drag the title bar to move it and the edges or corner grip to resize it. Elsewhere clicks pass through to the
/// widgets behind (so a full-screen widget doesn't block the rest), except over content with a tooltip.
/// </summary>
public class OverlayWindow : Window
{
    private const double TitleBarHeight = 24, EdgeSize = 6, GripSize = 18;

    private readonly Border _frame;
    private readonly Border _grip;
    private readonly TextBlock _label;
    private bool _editing;
    private PixelRect[] _inputRegion = [];

    public string WidgetId { get; }

    protected OverlayWindow(string widgetId, string title, WidgetBounds defaultBounds, WidgetBounds? savedBounds)
    {
        WidgetId = widgetId;
        Title = title;
        WindowDecorations = WindowDecorations.None;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;
        Topmost = true;
        ShowInTaskbar = false;
        ShowActivated = false;
        CanResize = true;
        WindowStartupLocation = WindowStartupLocation.Manual;

        var bounds = savedBounds ?? defaultBounds;
        Position = new PixelPoint(bounds.X, bounds.Y);
        Width = bounds.Width;
        Height = bounds.Height;

        _grip = new Border
        {
            IsVisible = false,
            Width = GripSize,
            Height = GripSize,
            Background = new SolidColorBrush(Color.Parse("#CCBDA6FF")),
            CornerRadius = new CornerRadius(4, 0, 4, 0),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
        };
        _frame = new Border
        {
            IsVisible = false,
            // Lets the pointer reach the widget's content (for tooltips); dragging is handled on the window.
            IsHitTestVisible = false,
            Background = new SolidColorBrush(Color.Parse("#40101018")),
            BorderBrush = new SolidColorBrush(Color.Parse("#BDA6FF")),
            BorderThickness = new Thickness(2),
            CornerRadius = new CornerRadius(4),
            Child = new Border
            {
                VerticalAlignment = VerticalAlignment.Top,
                Height = TitleBarHeight - 2,
                Background = new SolidColorBrush(Color.Parse("#E62B2350")),
                CornerRadius = new CornerRadius(2, 2, 0, 0),
                Child = _label = new TextBlock
                {
                    Text = FrameLabel(title),
                    Foreground = Brushes.White,
                    FontSize = 12,
                    Margin = new Thickness(6, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                },
            },
        };
        AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (!_editing || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            switch (ZoneAt(e.GetPosition(this)))
            {
                case (EditZone.Move, _):
                    BeginMoveDrag(e);
                    e.Handled = true;
                    break;
                case (EditZone.Resize, var edge):
                    BeginResizeDrag(edge, e);
                    e.Handled = true;
                    break;
            }
        }, RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent, (_, e) =>
        {
            if (_editing) Cursor = CursorFor(ZoneAt(e.GetPosition(this)));
        }, RoutingStrategies.Tunnel);
        LayoutUpdated += (_, _) => UpdateInputRegion();
        if (OperatingSystem.IsWindows()) Win32Properties.AddWndProcHookCallback(this, PassThroughHitTest);

        Opened += (_, _) => OverlayInterop.SetClickThrough(this, clickThrough: true);
    }

    /// <summary>The widget's content; the edit frame is layered on top of it.</summary>
    protected Control Body
    {
        init => Content = new Panel { Children = { value, _frame, _grip } };
    }

    public bool IsEditing
    {
        get => _editing;
        set
        {
            _editing = value;
            _frame.IsVisible = _grip.IsVisible = value;
            Cursor = null;
            OverlayInterop.SetClickThrough(this, clickThrough: !value);
            _inputRegion = [];
            OnEditingChanged(value);
            UpdateInputRegion();
        }
    }

    private enum EditZone { PassThrough, Move, Resize, Content }

    /// <summary>What a point (in window coordinates) does in edit mode.</summary>
    private (EditZone Zone, WindowEdge Edge) ZoneAt(Point p)
    {
        var (w, h) = (Bounds.Width, Bounds.Height);
        if (p.X >= w - GripSize && p.Y >= h - GripSize) return (EditZone.Resize, WindowEdge.SouthEast);
        bool left = p.X < EdgeSize, right = p.X >= w - EdgeSize, top = p.Y < EdgeSize, bottom = p.Y >= h - EdgeSize;
        if (left || right || top || bottom)
            return (EditZone.Resize, (top, bottom, left, right) switch
            {
                (true, _, true, _) => WindowEdge.NorthWest,
                (true, _, _, true) => WindowEdge.NorthEast,
                (_, true, true, _) => WindowEdge.SouthWest,
                (_, true, _, true) => WindowEdge.SouthEast,
                (true, _, _, _) => WindowEdge.North,
                (_, true, _, _) => WindowEdge.South,
                (_, _, true, _) => WindowEdge.West,
                _ => WindowEdge.East,
            });
        if (p.Y < TitleBarHeight) return (EditZone.Move, default);
        return this.InputHitTest(p) is Visual hit && hit.GetSelfAndVisualAncestors().Any(v => v is Control c && ToolTip.GetTip(c) is not null)
            ? (EditZone.Content, default)
            : (EditZone.PassThrough, default);
    }

    private static Cursor? CursorFor((EditZone Zone, WindowEdge Edge) zone) => zone switch
    {
        (EditZone.Move, _) => new Cursor(StandardCursorType.SizeAll),
        (EditZone.Resize, var edge) => new Cursor(edge switch
        {
            WindowEdge.North => StandardCursorType.TopSide,
            WindowEdge.South => StandardCursorType.BottomSide,
            WindowEdge.West => StandardCursorType.LeftSide,
            WindowEdge.East => StandardCursorType.RightSide,
            WindowEdge.NorthWest => StandardCursorType.TopLeftCorner,
            WindowEdge.NorthEast => StandardCursorType.TopRightCorner,
            WindowEdge.SouthWest => StandardCursorType.BottomLeftCorner,
            _ => StandardCursorType.BottomRightCorner,
        }),
        _ => null,
    };

    /// <summary>
    /// Windows: in edit mode, answers "not here" for pass-through points, so Windows offers the click to the
    /// overlay's windows underneath. That only reaches windows of this thread, so not the game, which is fine
    /// while arranging widgets.
    /// </summary>
    private nint PassThroughHitTest(nint hwnd, uint msg, nint wParam, nint lParam, ref bool handled)
    {
        const uint WmNcHitTest = 0x84;
        const nint HtTransparent = -1;
        if (msg != WmNcHitTest || !_editing) return 0;
        var screen = new PixelPoint((short)((long)lParam & 0xFFFF), (short)(((long)lParam >> 16) & 0xFFFF));
        if (ZoneAt(this.PointToClient(screen)).Zone != EditZone.PassThrough) return 0;
        handled = true;
        return HtTransparent;
    }

    /// <summary>
    /// X11: in edit mode, limits the window's input shape to the title bar, edges, grip and tooltip content, so
    /// clicks elsewhere reach whatever is underneath. Other platforms ignore it.
    /// </summary>
    private void UpdateInputRegion()
    {
        if (!_editing || !OperatingSystem.IsLinux()) return;
        var (w, h) = (Bounds.Width, Bounds.Height);
        var rects = new List<Rect>
        {
            new(0, 0, w, TitleBarHeight),
            new(0, 0, EdgeSize, h),
            new(w - EdgeSize, 0, EdgeSize, h),
            new(0, h - EdgeSize, w, EdgeSize),
            new(w - GripSize, h - GripSize, GripSize, GripSize),
        };
        foreach (var c in this.GetVisualDescendants().OfType<Control>())
            if (ToolTip.GetTip(c) is not null && c.IsEffectivelyVisible && c.TranslatePoint(default, this) is { } at)
                rects.Add(new Rect(at, c.Bounds.Size));
        var region = rects.Select(r => PixelRect.FromRect(r, RenderScaling)).ToArray();
        if (region.SequenceEqual(_inputRegion)) return;
        _inputRegion = region;
        OverlayInterop.SetInputRegion(this, region);
    }

    protected virtual void OnEditingChanged(bool editing)
    {
    }

    protected void SetTitle(string title)
    {
        Title = title;
        _label.Text = FrameLabel(title);
    }

    private static string FrameLabel(string title) =>
        $"{title}  (drag here to move, edges to resize, {EditHotkey.Description} to finish)";

    public WidgetBounds CurrentBounds => new(Position.X, Position.Y, (int)Math.Round(Bounds.Width), (int)Math.Round(Bounds.Height));
}
