using System.Collections.ObjectModel;
using Tellie.Data;

namespace Tellie.App.ViewModels;

/// <summary>Keeps the order a category panel was dragged into, on screen and in the database.</summary>
public static class CategoryOrder
{
    public static async Task ApplyAsync(ObservableCollection<CategoryItem> categories, IReadOnlyList<CategoryItem> order, CatalogueRepository cat)
    {
        // The moved ones take, between them, the places they already filled.
        var places = Enumerable.Range(0, categories.Count).Where(i => order.Contains(categories[i])).ToList();
        for (var k = 0; k < places.Count && k < order.Count; k++)
        {
            var from = categories.IndexOf(order[k]);
            if (from != places[k]) categories.Move(from, places[k]);
        }
        await cat.SetCategoryOrderAsync(order.Where(c => c.Category != null).Select(c => c.Category!.Id).ToList());
    }
}
