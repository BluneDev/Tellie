using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Tellie.App.Controls;
using Tellie.App.ViewModels;

namespace Tellie.App.Views;

/// <summary>Rows of cards: what is part watched, your channels and today's sport.</summary>
public sealed class HomeView : UserControl, ITvPage
{
    private readonly StackPanel _rows = new();
    private HomeViewModel? _vm;

    public HomeView()
    {
        Focusable = false;
        var page = new Grid();
        page.SetResourceReference(Panel.BackgroundProperty, "TvPage");
        var scroll = new ScrollViewer { Content = _rows, Margin = new Thickness(47, 70, 0, 10), Focusable = false };
        scroll.SetResourceReference(StyleProperty, "TvScroll");
        page.Children.Add(scroll);
        Content = page;
        DataContextChanged += (_, _) => { if (DataContext is HomeViewModel vm && _vm == null) { _vm = vm; vm.Changed += Draw; Draw(); } };
        IsVisibleChanged += (_, _) => { if (IsVisible) _ = _vm?.ReloadAsync(); }; // what was watched since last time
    }

    private void Draw()
    {
        if (_vm == null) return;
        // The card under the highlight is found again after the rows are rebuilt.
        var at = _rows.IsKeyboardFocusWithin && Keyboard.FocusedElement is FrameworkElement { Tag: string key } ? key : null;
        _rows.Children.Clear();
        Button? again = null, first = null;
        if (_vm.Loaded && _vm.Rows.Count == 0)
            _rows.Children.Add(Tv.Muted("Nothing here yet. Watch something, or add channels to Favourites.", 15).With(margin: new Thickness(3, 4, 0, 0)));
        foreach (var row in _vm.Rows)
        {
            _rows.Children.Add(Tv.Text(row.Title, 15, FontWeights.SemiBold).With(margin: new Thickness(3, 6, 0, 8)));
            var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 10, 6, 10) }; // room for the highlighted card to grow
            foreach (var card in row.Cards)
            {
                var button = Card(card, row.Posters);
                button.Tag = row.Title + "|" + card.Title;
                first ??= button;
                if ((string)button.Tag == at) again = button;
                line.Children.Add(button);
            }
            _rows.Children.Add(new ScrollViewer { Content = line, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false, Margin = new Thickness(0, 0, 0, 8) });
        }
        if (at != null && (again ?? first) is { } back) Tv.FocusLater(back);
    }

    /// <summary>A programme still to come offers what can be done with it; anything else opens.</summary>
    private static void Press(HomeCard card)
    {
        if (card.Choices is not { } choices) { _ = card.Open(); return; }
        TvMenu.Show(card.Title, choices.Select(c => new MenuEntry(c.Label, () => _ = c.Run())).ToArray());
    }

    private static Button Card(HomeCard card, bool poster)
    {
        var (width, height) = poster ? (112.0, 168.0) : (176.0, 92.0);
        var picture = new Grid { Width = width, Height = height };
        picture.SetResourceReference(Panel.BackgroundProperty, "TvCard");
        picture.Children.Add(LogoImage.For(card.Image, poster ? 240 : 320, poster ? System.Windows.Media.Stretch.UniformToFill : System.Windows.Media.Stretch.Uniform)
            .With(margin: new Thickness(poster ? 0 : 14)));
        if (card.Progress > 0)
        {
            var bar = new Border { Height = 3, Width = width * card.Progress, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Bottom };
            bar.SetResourceReference(Border.BackgroundProperty, "TvAccent");
            picture.Children.Add(bar);
        }
        var title = Tv.Text(card.Title, 12, FontWeights.SemiBold).With(margin: new Thickness(2, 6, 2, 0));
        var detail = Tv.Muted(card.Detail, 11).With(margin: new Thickness(2, 1, 2, 2));
        title.TextTrimming = detail.TextTrimming = TextTrimming.CharacterEllipsis;
        var content = Tv.Column(picture, title, detail);
        content.Width = width;
        var button = Tv.Button("TvFrame", content, () => Press(card), new Thickness(3, 0, 3, 0));
        button.ToolTip = card.Title;
        return button;
    }

    public void FocusDefault()
    {
        if (Tv.Descendant<Button>(_rows) is { } first) Tv.FocusLater(first);
    }
}
