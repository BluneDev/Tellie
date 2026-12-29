using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Tellie.App.Views;

/// <summary>A yes/no question or a one-line prompt, drawn like the original's menu over a dimmed screen.</summary>
public partial class InputDialog : Window
{
    private readonly bool _secret;
    public string Value => _secret ? Secret.Password : Box.Text;

    public InputDialog(string title, string message, string? initial, bool secret, string yes, string? no, bool showInput)
    {
        InitializeComponent();
        _secret = secret;
        Heading.Text = title; Body.Text = message; Body.Visibility = string.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
        if (string.IsNullOrEmpty(message)) Heading.SetResourceReference(System.Windows.Controls.TextBlock.ForegroundProperty, "TvText"); // the question itself: not dimmed
        Yes.Content = yes;
        if (no == null) No.Visibility = Visibility.Collapsed; else No.Content = no;
        FrameworkElement focus = Yes;
        // A question on its own is a narrow box with everything down its middle; one asking for text keeps the room to type.
        if (!showInput)
        {
            Panel.Width = 300;
            Heading.TextAlignment = Body.TextAlignment = TextAlignment.Center;
            Yes.HorizontalContentAlignment = No.HorizontalContentAlignment = HorizontalAlignment.Center;
        }
        if (showInput)
        {
            focus = secret ? Secret : Box;
            focus.Visibility = Visibility.Visible;
            if (!secret) { Box.Text = initial ?? ""; Box.SelectAll(); }
        }
        Loaded += (_, _) => { CoverOwner(); focus.Focus(); };
    }

    /// <summary>Lies over the owner, dimming it, with the panel at the owner's screen scale.</summary>
    private void CoverOwner()
    {
        if (Owner?.Content is not FrameworkElement content || !content.IsLoaded || Owner.WindowState == WindowState.Minimized) return;
        var toDip = PresentationSource.FromVisual(content)?.CompositionTarget?.TransformFromDevice ?? Matrix.Identity;
        var origin = toDip.Transform(content.PointToScreen(new Point(0, 0)));
        Left = origin.X; Top = origin.Y; Width = content.ActualWidth; Height = content.ActualHeight;
        var scale = Math.Max(1, Math.Min(content.ActualWidth / 960, content.ActualHeight / 540));
        Panel.LayoutTransform = new ScaleTransform(scale, scale);
    }

    private void Yes_Click(object s, RoutedEventArgs e) => DialogResult = true;
    private void No_Click(object s, RoutedEventArgs e) => DialogResult = false;
    private void Box_KeyDown(object s, KeyEventArgs e) { if (e.Key == Key.Enter) DialogResult = true; }

    private void Window_PreviewKeyDown(object s, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { e.Handled = true; DialogResult = false; }
    }
}
