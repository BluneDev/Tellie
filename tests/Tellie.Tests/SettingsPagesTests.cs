using Tellie.App.Infrastructure;
using Tellie.App.ViewModels;

namespace Tellie.Tests;

public class SettingsPagesTests
{
    private static readonly System.Reflection.PropertyInfo[] Props = typeof(SettingsViewModel).GetProperties();

    [Fact]
    public void Every_row_names_a_property_of_the_settings_view_model_with_the_right_type()
    {
        foreach (var group in SettingsPages.Groups)
            foreach (var row in group.Rows)
            {
                var p = Props.FirstOrDefault(x => x.Name == row.Property);
                Assert.True(p != null, $"{group.Title}: no property {row.Property}");
                if (row.Kind == SettingKind.Action) { Assert.True(typeof(System.Windows.Input.ICommand).IsAssignableFrom(p!.PropertyType), $"{row.Property} must be a command"); continue; }
                Assert.True(p!.CanRead && p.CanWrite, $"{row.Property} must be read-write");
                switch (row.Kind)
                {
                    case SettingKind.Toggle: Assert.Equal(typeof(bool), p.PropertyType); break;
                    case SettingKind.Number: Assert.Equal(typeof(int), p.PropertyType); Assert.True(row.Max > row.Min && row.Step > 0, row.Property); break;
                    case SettingKind.Choice: Assert.True(p.PropertyType.IsEnum, row.Property); break;
                }
            }
    }

    [Fact]
    public void Group_keys_and_titles_are_unique_and_playlists_come_first()
    {
        Assert.Equal("playlists", SettingsPages.Groups[0].Key);
        Assert.Equal(SettingsPages.Groups.Count, SettingsPages.Groups.Select(g => g.Key).Distinct().Count());
        Assert.Equal(SettingsPages.Groups.Count, SettingsPages.Groups.Select(g => g.Title).Distinct().Count());
    }

    [Fact]
    public void A_number_steps_within_its_limits()
    {
        var row = new SettingRow(SettingKind.Number, "Buffer", "BufferSeconds", Min: 0, Max: 30, Step: 5);
        Assert.Equal(5, row.Next(0, +1));
        Assert.Equal(0, row.Next(0, -1));
        Assert.Equal(30, row.Next(30, +1));
        Assert.Equal(30, row.Next(28, +1));
    }

    [Fact]
    public void A_choice_wraps_round_its_values()
    {
        var values = new object[] { "a", "b", "c" };
        Assert.Equal("b", SettingRow.NextChoice(values, "a", +1));
        Assert.Equal("a", SettingRow.NextChoice(values, "c", +1));
        Assert.Equal("c", SettingRow.NextChoice(values, "a", -1));
    }
}
