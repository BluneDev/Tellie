using Tellie.Core.Models;

namespace Tellie.App.ViewModels;

/// <summary>One entry of the playlist drop-down; a null id is "All playlists".</summary>
public sealed record PlaylistOption(long? Id, string Name, bool Chosen);

/// <summary>The drop-down above the category lists: all playlists together, or one of them.</summary>
public static class PlaylistPick
{
    /// <summary>
    /// The playlists a page lists and the drop-down's entries. Only playlists with something on the page are offered, and none
    /// when there is just one. A choice that has nothing here (or was removed) lists them all, so no page is left empty.
    /// </summary>
    public static (List<Provider> Shown, IReadOnlyList<PlaylistOption> Options) Apply(IReadOnlyList<Provider> on, Func<Provider, bool> has, long? picked)
    {
        var choices = on.Where(has).ToList();
        if (choices.Count < 2) return (on.ToList(), Array.Empty<PlaylistOption>());
        var chosen = choices.FirstOrDefault(p => p.Id == picked);
        var options = choices.Select(p => new PlaylistOption(p.Id, p.Name, p == chosen))
            .Prepend(new PlaylistOption(null, "All playlists", chosen == null)).ToList();
        return (chosen == null ? on.ToList() : new List<Provider> { chosen }, options);
    }

    /// <summary>What the closed drop-down reads.</summary>
    public static string Label(IReadOnlyList<PlaylistOption> options) => "Playlist: " + options.First(o => o.Chosen).Name + "  ▾";
}
