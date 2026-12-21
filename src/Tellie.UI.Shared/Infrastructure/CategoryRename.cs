using Tellie.Core.Models;
using Tellie.Data;

namespace Tellie.App.Infrastructure;

/// <summary>Asks for a category's new name and keeps it.</summary>
public static class CategoryRename
{
    /// <summary>What to show from now on, or null when nothing was changed.</summary>
    public static async Task<string?> AskAsync(long id, string current, CatalogueRepository catalogue)
    {
        var typed = Dialogs.Prompt("Rename category", "Leave empty to go back to the playlist's name.", current);
        if (typed == null || typed.Trim() == current) return null;
        await catalogue.RenameCategoryAsync(id, typed);
        var all = await Task.WhenAll(Enum.GetValues<Kind>().Select(k => catalogue.GetCategoriesAsync(null, k, includeHidden: true)));
        return all.SelectMany(c => c).FirstOrDefault(c => c.Id == id)?.DisplayName;
    }
}
