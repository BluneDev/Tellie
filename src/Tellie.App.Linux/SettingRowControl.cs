using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Tellie.App.Infrastructure;
using Tellie.App.ViewModels;

namespace Tellie.App.Linux;

/// <summary>One settings row. Left and right change the value, Enter and Space turn a switch or step on; a click does the same.</summary>
public sealed class SettingRowControl : Border
{
    private readonly SettingsViewModel _vm;
    private readonly SettingRow _row;
    private readonly PropertyInfo _property;
    private readonly TextBlock _value = new() { FontSize = 16, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };

    public SettingRowControl(SettingsViewModel vm, SettingRow row)
    {
        _vm = vm; _row = row;
        _property = typeof(SettingsViewModel).GetProperty(row.Property) ?? throw new ArgumentException("No setting " + row.Property);
        Focusable = true;
        Padding = new Thickness(16, 11);
        Margin = new Thickness(0, 0, 0, 4);
        CornerRadius = new CornerRadius(8);
        Classes.Add("setting");
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        var label = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var name = new TextBlock { Text = row.Label, FontSize = 16 };
        name.Bind(TextBlock.ForegroundProperty, name.GetResourceObservable("TextBrush"));
        label.Children.Add(name);
        if (row.Note != null)
        {
            var note = new TextBlock { Text = row.Note, FontSize = 12 };
            note.Bind(TextBlock.ForegroundProperty, note.GetResourceObservable("Dim"));
            label.Children.Add(note);
        }
        grid.Children.Add(label);
        Grid.SetColumn(_value, 1);
        grid.Children.Add(_value);
        Child = grid;
        _value.Bind(TextBlock.ForegroundProperty, _value.GetResourceObservable("Accent"));
        Refresh();
        PointerPressed += (_, e) => { Focus(); Change(+1); e.Handled = true; };
    }

    public SettingRow Row => _row;

    public void Refresh()
    {
        var v = _property.GetValue(_vm);
        _value.Text = _row.Kind switch
        {
            SettingKind.Toggle => (bool)v! ? "On" : "Off",
            SettingKind.Number => "◀  " + v + _row.Unit + "  ▶",
            SettingKind.Action => "▶",
            _ => "◀  " + Pretty(v?.ToString() ?? "") + "  ▶",
        };
    }

    private static string Pretty(string s) => System.Text.RegularExpressions.Regex.Replace(s, "(?<=[a-z])(?=[A-Z])", " ");

    /// <summary>Moves the value one step: a switch flips, a number steps, a choice goes to the next.</summary>
    public void Change(int direction)
    {
        var v = _property.GetValue(_vm);
        switch (_row.Kind)
        {
            case SettingKind.Action: (v as System.Windows.Input.ICommand)?.Execute(null); return;
            case SettingKind.Toggle: _property.SetValue(_vm, !(bool)v!); break;
            case SettingKind.Number: _property.SetValue(_vm, _row.Next((int)v!, direction)); break;
            default:
                var all = Enum.GetValues(_property.PropertyType).Cast<object>().ToList();
                _property.SetValue(_vm, SettingRow.NextChoice(all, v!, direction));
                break;
        }
        Refresh();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Left when _row.Kind is SettingKind.Choice or SettingKind.Number: Change(-1); e.Handled = true; break;
            case Key.Right when _row.Kind is SettingKind.Choice or SettingKind.Number: Change(+1); e.Handled = true; break;
            case Key.Enter or Key.Space: Change(+1); e.Handled = true; break;
            default: base.OnKeyDown(e); break;
        }
    }
}
