using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Tellie.App.Controls;

/// <summary>
/// The app's few movements, in one place so they feel alike: things ease in when they appear, lists glide instead
/// of jumping, changed text fades through. All of it is off when Windows' own animation setting is off.
/// </summary>
public static class Motion
{
    public static bool Enabled => SystemParameters.ClientAreaAnimation;

    // Every movement takes the same time, so the app moves as one thing. (The focus highlight appearing is shorter, so keys feel instant.)
    /// <summary>Set from Settings > Appearance > Animation Speed.</summary>
    public static int Standard { get; set; } = 560;
    public static int Quick => Standard; // kept as names for what each is for
    public static int Entrance => Standard;

    public static IEasingFunction Ease { get; } = new CubicEase { EasingMode = EasingMode.EaseOut };

    private static Duration Ms(int ms) => new(TimeSpan.FromMilliseconds(ms));

    private static DoubleAnimation Animation(double from, double to, int ms) => new(from, to, Ms(ms)) { EasingFunction = Ease };

    // Fades ease at both ends: easing out alone reaches most of the way at once, which reads as a flash.
    private static DoubleAnimation Fade(double from, double to, int ms) => new(from, to, Ms(ms)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };

    // ---- Appearing: c:Motion.Appear="True", optionally with a distance to slide in from ------------------------------

    public static readonly DependencyProperty AppearProperty = DependencyProperty.RegisterAttached("Appear", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnAppearSet));
    public static readonly DependencyProperty FromXProperty = DependencyProperty.RegisterAttached("FromX", typeof(double), typeof(Motion), new PropertyMetadata(0.0));
    public static readonly DependencyProperty FromYProperty = DependencyProperty.RegisterAttached("FromY", typeof(double), typeof(Motion), new PropertyMetadata(0.0));

    public static void SetAppear(DependencyObject d, bool value) => d.SetValue(AppearProperty, value);
    public static bool GetAppear(DependencyObject d) => (bool)d.GetValue(AppearProperty);
    public static void SetFromX(DependencyObject d, double value) => d.SetValue(FromXProperty, value);
    public static double GetFromX(DependencyObject d) => (double)d.GetValue(FromXProperty);
    public static void SetFromY(DependencyObject d, double value) => d.SetValue(FromYProperty, value);
    public static double GetFromY(DependencyObject d) => (double)d.GetValue(FromYProperty);

    private static void OnAppearSet(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element || e.NewValue is not true) return;
        element.IsVisibleChanged += (_, a) => { if (a.NewValue is true) Enter(element); };
    }

    private static void Enter(FrameworkElement element)
    {
        if (!Enabled) return;
        // Inside something that is itself fading in, a second fade only makes it uneven.
        if (!IsArriving(VisualTreeHelper.GetParent(element)))
        {
            Arriving.AddOrUpdate(element, Environment.TickCount64 + Entrance + 40);
            FadeIn(element, 0, Entrance);
        }
        double x = GetFromX(element), y = GetFromY(element);
        if (x == 0 && y == 0) return;
        var move = new TranslateTransform();
        element.RenderTransform = move;
        move.BeginAnimation(TranslateTransform.XProperty, Animation(x, 0, Entrance));
        move.BeginAnimation(TranslateTransform.YProperty, Animation(y, 0, Entrance));
    }

    // When each element that is fading in will have finished.
    private static readonly ConditionalWeakTable<UIElement, object> Arriving = new();

    private static bool IsArriving(DependencyObject? at)
    {
        for (; at is Visual; at = VisualTreeHelper.GetParent(at))
            if (at is UIElement u && Arriving.TryGetValue(u, out var until) && Environment.TickCount64 < (long)until) return true;
        return false;
    }

    private static void FadeIn(UIElement element, double from, int ms)
    {
        // Where it rests, not what it shows part way through another fade: fading to that, it then jumped to full.
        var rest = (double)element.GetAnimationBaseValue(UIElement.OpacityProperty);
        var clock = Release(Fade(from * rest, rest, ms)).CreateClock();
        element.ApplyAnimationClock(UIElement.OpacityProperty, clock);
        // From this frame, not the next: one frame at full strength before the fade starts is a flash.
        clock.Controller?.SeekAlignedToLastTick(TimeSpan.Zero, TimeSeekOrigin.BeginTime);
    }

    // Lets go of the property when finished, so code that sets it afterwards is obeyed.
    private static DoubleAnimation Release(DoubleAnimation a) { a.FillBehavior = FillBehavior.Stop; return a; }

    // ---- Leaving ---------------------------------------------------------------------------------------------------

    private static readonly ConditionalWeakTable<UIElement, object> Leaving = new();
    private static readonly ConditionalWeakTable<UIElement, object> Entering = new();

    /// <summary>Shows an element, cancelling a fade-out that is under way.</summary>
    public static void Show(UIElement element)
    {
        Leaving.Remove(element);
        element.BeginAnimation(UIElement.OpacityProperty, null);
        element.IsHitTestVisible = true;
        element.Visibility = Visibility.Visible;
    }

    /// <summary>Shows an element the way [Hide] leaves it: faded in, from where it is if it was part way out. Already showing, it stays.</summary>
    public static void Reveal(UIElement element, int? milliseconds = null)
    {
        // Already showing: leave it. This is called on every mouse move, and Show would cancel a fade-in that is still under way.
        if (element.Visibility == Visibility.Visible && !Leaving.TryGetValue(element, out _)) return;
        var from = element.Visibility == Visibility.Visible ? element.Opacity : 0;
        Show(element);
        if (!Enabled) return;
        // A plain animation, not FadeIn: that one starts its clock at the last frame, and after a while with nothing moving the
        // last frame is long ago, so it ran to the end at once and the element just appeared.
        element.Opacity = from;
        var ticket = new object();
        Entering.AddOrUpdate(element, ticket);
        var fade = Fade(from, 1, (milliseconds ?? Entrance));
        fade.Completed += (_, _) =>
        {
            if (!Entering.TryGetValue(element, out var current) || current != ticket) return;
            Entering.Remove(element);
            element.BeginAnimation(UIElement.OpacityProperty, null);
            element.Opacity = 1;
        };
        element.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    /// <summary>Fades an element away, then collapses it.</summary>
    public static void Hide(UIElement element)
    {
        if (element.Visibility != Visibility.Visible) return;
        if (!Enabled) { element.Visibility = Visibility.Collapsed; return; }
        Entering.Remove(element);
        var ticket = new object();
        Leaving.AddOrUpdate(element, ticket);
        element.IsHitTestVisible = false;
        var fade = Fade(element.Opacity, 0, Standard);
        fade.Completed += (_, _) =>
        {
            if (!Leaving.TryGetValue(element, out var current) || current != ticket) return;
            Show(element);
            element.Visibility = Visibility.Collapsed;
        };
        element.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    /// <summary>Fades in something that turns up after the screen around it, such as a picture that had to be fetched.</summary>
    public static void Arrive(UIElement element)
    {
        if (!Enabled || !element.IsVisible || IsArriving(element)) return;
        FadeIn(element, 0, Entrance);
    }

    /// <summary>A short fade through, for content that has just been replaced.</summary>
    public static void Pulse(UIElement element)
    {
        if (!Enabled || !element.IsVisible || IsArriving(element)) return;
        FadeIn(element, 0.3, Entrance); // not from nothing, which reads as a blink
    }

    // ---- Gliding lists ---------------------------------------------------------------------------------------------

    private static readonly ConditionalWeakTable<FrameworkElement, TranslateTransform> Glides = new();
    private static bool _installed;

    /// <summary>Makes every ScrollViewer glide, however it was scrolled (keys, wheel or code).</summary>
    public static void Install()
    {
        if (_installed) return;
        _installed = true;
        EventManager.RegisterClassHandler(typeof(ScrollViewer), ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(OnScrolled));
    }

    private static void OnScrolled(object sender, ScrollChangedEventArgs e)
    {
        if (!Enabled || sender is not ScrollViewer scroll || e.OriginalSource != scroll) return;
        if (scroll.CanContentScroll || scroll.TemplatedParent is TextBoxBase or PasswordBox || DragScroll.Active || HoldReorder.Active) return;
        // Content arriving or the window resizing also moves the offset; that is not a scroll.
        if (e.ExtentHeightChange != 0 || e.ExtentWidthChange != 0 || e.ViewportHeightChange != 0 || e.ViewportWidthChange != 0) return;
        if (scroll.Content is not FrameworkElement content || (e.HorizontalChange == 0 && e.VerticalChange == 0)) return;

        if (!Glides.TryGetValue(content, out var shift))
        {
            if (content.RenderTransform != Transform.Identity) return; // something else is moving it
            shift = new TranslateTransform();
            Glides.Add(content, shift);
            content.RenderTransform = shift;
        }
        // The content is already at its new place; draw it where it was and let it travel there.
        Travel(shift, TranslateTransform.XProperty, shift.X + e.HorizontalChange, scroll.ViewportWidth);
        Travel(shift, TranslateTransform.YProperty, shift.Y + e.VerticalChange, scroll.ViewportHeight);
    }

    private static void Travel(TranslateTransform shift, DependencyProperty axis, double from, double limit)
    {
        if (from == 0) return;
        shift.BeginAnimation(axis, Animation(Math.Clamp(from, -limit, limit), 0, Standard));
    }
}
