using System.Numerics;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI.ViewManagement;

namespace Pdf26.Views;

/// <summary>
/// The look of the main toolbar, which has icons only: each button's name is its tooltip, and the icon the mouse is over glows - the
/// glow follows the outline of the glyph itself (a blurred drop shadow, in the system accent colour, whose shape is the glyph's own
/// alpha mask) and is progressive, not a switch: it builds up over a third of a second when the mouse comes onto the button, is
/// faint at the button's edge and grows as the pointer nears the middle of the icon (following the pointer as it moves), and dies away
/// slowly when the mouse leaves. It is a composition visual inserted behind the icon in the button's template, so the buttons keep
/// the stock style - hover and pressed states, the checked colour of a toggle, keyboard focus - and it works the same for every button
/// the toolbar will have.
/// </summary>
public static class ToolbarGlow
{
    /// <summary>How long the glow takes to build up when the mouse comes onto the button, to follow it moving about on it, and to die away when it leaves: slow enough to be seen as a progression, not a switch.</summary>
    private static readonly TimeSpan BuildUp = TimeSpan.FromMilliseconds(380);
    private static readonly TimeSpan Follow = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan DieAway = TimeSpan.FromMilliseconds(520);

    /// <summary>The glow's strength at the edge of the button; it grows to 1 over the icon's centre.</summary>
    private const float EdgeStrength = 0.12f;

    /// <summary>The layers of the glow, from a tight, strong one hugging the strokes to a wide, fainter one around them - (blur radius in pixels, opacity). One drop shadow alone is too faint on a thin line.</summary>
    private static readonly (float Blur, float Opacity)[] Layers = { (3f, 1f), (7f, 1f), (14f, 0.8f) };

    /// <summary>Gives every button of <paramref name="bar"/> its tooltip and its glow.</summary>
    public static void Attach(CommandBar bar)
    {
        foreach (var command in bar.PrimaryCommands)
        {
            if (command is AppBarButton or AppBarToggleButton)
            {
                var button = (ButtonBase)command;
                SetTooltip(button);
                if (button.IsLoaded)
                {
                    InstallGlow(button);
                }
                else
                {
                    // A collapsed button gets its template (and so its icon's place in the tree) only when it is first shown.
                    button.Loaded += OnButtonLoaded;
                }
            }
        }
    }

    private static void OnButtonLoaded(object sender, RoutedEventArgs e)
    {
        var button = (ButtonBase)sender;
        button.Loaded -= OnButtonLoaded;
        InstallGlow(button);
    }

    /// <summary>The button's name, unless the XAML already gave it a tooltip of its own (undo and redo say what they would undo, for example).</summary>
    private static void SetTooltip(ButtonBase button)
    {
        if (ToolTipService.GetToolTip(button) is not null)
        {
            return;
        }

        var label = button switch
        {
            AppBarButton b => b.Label,
            AppBarToggleButton t => t.Label,
            _ => string.Empty,
        };
        if (string.IsNullOrEmpty(label))
        {
            return;
        }

        // The shortcut is part of the name for the one button that has one (it is on the button as an accelerator).
        ToolTipService.SetToolTip(button, button is AppBarToggleButton { KeyboardAccelerators.Count: > 0 } ? $"{label} (Ctrl+F)" : label);
    }

    private static void InstallGlow(ButtonBase button)
    {
        var icon = button switch
        {
            AppBarButton b => b.Icon,
            AppBarToggleButton t => t.Icon,
            _ => null,
        };
        if (icon is null || FindSlot(icon) is not { } slot)
        {
            return;
        }

        // Behind the icon (first child of the template's panel), in the icon's own cell, covering it.
        var host = new Border { IsHitTestVisible = false };
        Grid.SetRow(host, Grid.GetRow(slot.Child));
        Grid.SetColumn(host, Grid.GetColumn(slot.Child));
        Grid.SetRowSpan(host, Grid.GetRowSpan(slot.Child));
        Grid.SetColumnSpan(host, Grid.GetColumnSpan(slot.Child));
        slot.Panel.Children.Insert(0, host);

        ContainerVisual? glow = null;
        var failed = false;

        // Built on the first hover, not at load: the glyph's mask can only be taken once the icon has been laid out and drawn.
        bool EnsureGlow()
        {
            if (glow is not null)
            {
                return true;
            }

            if (failed)
            {
                return false;
            }

            glow = BuildGlow(host, icon);
            failed = glow is null;
            return glow is not null;
        }

        var lastTarget = -1f;

        // The animation starts from wherever the opacity is now (no first key frame), so a change of mind midway is smooth.
        void Fade(float to, TimeSpan duration)
        {
            if (glow is null || Math.Abs(to - lastTarget) < 0.02f)
            {
                return;
            }

            lastTarget = to;
            var compositor = glow.Compositor;
            var animation = compositor.CreateScalarKeyFrameAnimation();
            animation.InsertKeyFrame(1f, to, compositor.CreateCubicBezierEasingFunction(new Vector2(0.25f, 0f), new Vector2(0.1f, 1f)));
            animation.Duration = duration;
            glow.StartAnimation("Opacity", animation);
        }

        // The strength follows the pointer: faint at the edge of the button, full over the middle of the icon.
        float Strength(PointerRoutedEventArgs e)
        {
            var center = new Point(host.ActualWidth / 2, host.ActualHeight / 2);
            var at = e.GetCurrentPoint(host).Position;
            var radius = Math.Max(24.0, Math.Min(host.ActualWidth, host.ActualHeight) / 2 + 8);
            var t = Math.Clamp(1 - Math.Sqrt(Math.Pow(at.X - center.X, 2) + Math.Pow(at.Y - center.Y, 2)) / radius, 0, 1);
            var smooth = t * t * (3 - 2 * t);
            return (float)(EdgeStrength + (1 - EdgeStrength) * smooth);
        }

        bool GlowsNow() => button.IsEnabled && button is ICommandBarElement { IsInOverflow: false };

        void FadeAway()
        {
            Fade(0f, DieAway);
            lastTarget = 0f;
        }

        button.PointerEntered += (_, e) =>
        {
            if (GlowsNow() && EnsureGlow())
            {
                Fade(Strength(e), BuildUp);
            }
        };
        button.PointerMoved += (_, e) =>
        {
            if (glow is not null && GlowsNow())
            {
                Fade(Strength(e), Follow);
            }
        };
        button.PointerExited += (_, _) => FadeAway();
        button.PointerCanceled += (_, _) => FadeAway();
        button.PointerCaptureLost += (_, _) => FadeAway();
        button.IsEnabledChanged += (_, _) =>
        {
            if (!button.IsEnabled)
            {
                FadeAway();
            }
        };
    }

    /// <summary>
    /// The glow: a container of drop-shadow sprites whose mask is the glyph's alpha mask, placed over the glyph's rectangle in
    /// <paramref name="host"/>'s coordinates, hung on <paramref name="host"/> and invisible (opacity 0) until faded in. Null when the
    /// icon has no text inside to take a mask from (nothing to follow, so no glow).
    /// </summary>
    private static ContainerVisual? BuildGlow(FrameworkElement host, IconElement icon)
    {
        if (FindTextBlock(icon) is not { } text || text.ActualWidth <= 0 || text.ActualHeight <= 0 || host.ActualWidth <= 0)
        {
            return null;
        }

        CompositionBrush mask;
        Point topLeft;
        Point bottomRight;
        try
        {
            mask = text.GetAlphaMask();
            var toHost = text.TransformToVisual(host);
            topLeft = toHost.TransformPoint(new Point(0, 0));
            bottomRight = toHost.TransformPoint(new Point(text.ActualWidth, text.ActualHeight));
        }
        catch (Exception)
        {
            return null;
        }

        var compositor = ElementCompositionPreview.GetElementVisual(host).Compositor;
        var accent = new UISettings().GetColorValue(UIColorType.Accent);
        var container = compositor.CreateContainerVisual();
        container.Opacity = 0;

        foreach (var (blur, opacity) in Layers)
        {
            var shadow = compositor.CreateDropShadow();
            shadow.Mask = mask;
            shadow.Color = accent;
            shadow.BlurRadius = blur;
            shadow.Opacity = opacity;
            shadow.Offset = Vector3.Zero;

            var sprite = compositor.CreateSpriteVisual();
            sprite.Offset = new Vector3((float)topLeft.X, (float)topLeft.Y, 0);
            sprite.Size = new Vector2((float)(bottomRight.X - topLeft.X), (float)(bottomRight.Y - topLeft.Y));
            sprite.Shadow = shadow;
            container.Children.InsertAtTop(sprite);
        }

        ElementCompositionPreview.SetElementChildVisual(host, container);
        return container;
    }

    /// <summary>The text an icon is drawn with (a glyph is a character): the first <see cref="TextBlock"/> in the icon's own visual tree.</summary>
    private static TextBlock? FindTextBlock(DependencyObject root)
    {
        if (root is TextBlock self)
        {
            return self;
        }

        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            if (FindTextBlock(VisualTreeHelper.GetChild(root, i)) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>The panel of the button's template that holds the icon, and the icon's own child of it (the Viewbox the template puts it in).</summary>
    private static (Panel Panel, FrameworkElement Child)? FindSlot(IconElement icon)
    {
        DependencyObject child = icon;
        var parent = VisualTreeHelper.GetParent(child);
        while (parent is not null)
        {
            if (parent is Grid grid && child is FrameworkElement element)
            {
                return (grid, element);
            }

            child = parent;
            parent = VisualTreeHelper.GetParent(child);
        }

        return null;
    }
}
