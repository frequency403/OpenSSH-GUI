using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using OpenSSH_GUI.ViewModels;

namespace OpenSSH_GUI.Resources.Controls;

/// <summary>
///     Draws the lines of the map between this computer, its keys and the servers. The cards are entries of two lists, and the
///     lines follow their position.
/// </summary>
public class KeyMapLines : Control
{
    private const double DotRadius = 4;

    public static readonly StyledProperty<Control?> ComputerProperty = AvaloniaProperty.Register<KeyMapLines, Control?>(nameof(Computer));
    public static readonly StyledProperty<ItemsControl?> KeyListProperty = AvaloniaProperty.Register<KeyMapLines, ItemsControl?>(nameof(KeyList));
    public static readonly StyledProperty<ItemsControl?> ServerListProperty = AvaloniaProperty.Register<KeyMapLines, ItemsControl?>(nameof(ServerList));
    public static readonly StyledProperty<KeyMapNode?> HighlightedNodeProperty = AvaloniaProperty.Register<KeyMapLines, KeyMapNode?>(nameof(HighlightedNode));

    static KeyMapLines() => AffectsRender<KeyMapLines>(HighlightedNodeProperty);

    public KeyMapLines()
    {
        IsHitTestVisible = false;
        LayoutUpdated += (_, _) => InvalidateVisual();
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    public Control? Computer
    {
        get => GetValue(ComputerProperty);
        set => SetValue(ComputerProperty, value);
    }

    public ItemsControl? KeyList
    {
        get => GetValue(KeyListProperty);
        set => SetValue(KeyListProperty, value);
    }

    public ItemsControl? ServerList
    {
        get => GetValue(ServerListProperty);
        set => SetValue(ServerListProperty, value);
    }

    public KeyMapNode? HighlightedNode
    {
        get => GetValue(HighlightedNodeProperty);
        set => SetValue(HighlightedNodeProperty, value);
    }

    /// <inheritdoc />
    public override void Render(DrawingContext context)
    {
        if (Computer is null || KeyList is null || ServerList is null) return;
        KeyMapKey[] keys = [..KeyList.Items.OfType<KeyMapKey>()];
        var border = FindBrush("BorderBrush");
        foreach (var key in keys)
            if (GetAnchor(Computer, true) is { } start && GetAnchor(KeyList.ContainerFromItem(key), false) is { } end)
                using (context.PushOpacity(key.IsDimmed ? 0.3 : 1))
                    DrawLine(context, start, end, new Pen(border, 1.5), null);

        // The highlighted lines come last, so that no other line covers them.
        foreach (var (key, server) in keys.SelectMany(key => key.Servers.Select(server => (key, server))).OrderBy(link => IsHighlighted(link.key, link.server)))
        {
            KeyMapKey[] keysOfServer = [..keys.Where(other => other.Servers.Contains(server))];
            if (GetAnchor(KeyList.ContainerFromItem(key), true, IndexOf(key.Servers, server), key.Servers.Count) is not { } start
                || GetAnchor(ServerList.ContainerFromItem(server), false, IndexOf(keysOfServer, key), keysOfServer.Length) is not { } end) continue;
            var highlighted = IsHighlighted(key, server);
            var brush = FindBrush(key.Brush!);
            var pen = new Pen(brush, highlighted ? 3 : 2, key.IsOutdatedOn(server) ? new DashStyle([3, 3], 0) : null);
            using (context.PushOpacity(highlighted ? 1 : HighlightedNode is null ? 0.75 : 0.12)) DrawLine(context, start, end, pen, brush);
        }
    }

    private bool IsHighlighted(KeyMapKey key, KeyMapServer server) => HighlightedNode is { } node && (node == key || node == server);

    private IBrush FindBrush(string name) => this.TryFindResource(name, ActualThemeVariant, out var brush) && brush is IBrush found ? found : Brushes.Gray;

    private static int IndexOf<T>(IReadOnlyList<T> items, T item) where T : class
    {
        for (var i = 0; i < items.Count; i++)
            if (items[i] == item)
                return i;
        return 0;
    }

    /// <summary>Returns where a line meets the left or right side of a card. Several lines share the side evenly.</summary>
    private Point? GetAnchor(Control? card, bool right, int index = 0, int count = 1) =>
        card?.TranslatePoint(new Point(right ? card.Bounds.Width : 0, card.Bounds.Height * (index + 1) / (count + 1)), this);

    private static void DrawLine(DrawingContext context, Point start, Point end, IPen pen, IBrush? dots)
    {
        var bend = (end.X - start.X) / 2;
        var geometry = new StreamGeometry();
        using (var line = geometry.Open())
        {
            line.BeginFigure(start, false);
            line.CubicBezierTo(start.WithX(start.X + bend), end.WithX(end.X - bend), end);
            line.EndFigure(false);
        }

        context.DrawGeometry(null, pen, geometry);
        if (dots is null) return;
        context.DrawEllipse(dots, null, start, DotRadius, DotRadius);
        context.DrawEllipse(dots, null, end, DotRadius, DotRadius);
    }
}
