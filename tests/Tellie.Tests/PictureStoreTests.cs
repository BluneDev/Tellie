using Tellie.App.Infrastructure;

namespace Tellie.Tests;

public class PictureStoreTests
{
    private static PictureStore<string> Store(long budget = 100, int count = 10) => new(s => s.Length, budget, count);

    [Fact]
    public void A_picture_added_is_found_again_and_a_failed_one_is_remembered()
    {
        var store = Store();
        store.Add("a", "1234567890");
        store.Add("gone", null);
        Assert.True(store.TryGet("a", out var a));
        Assert.Equal("1234567890", a);
        Assert.True(store.TryGet("gone", out var gone));
        Assert.Null(gone);
        Assert.False(store.TryGet("never", out _));
    }

    [Fact]
    public void Everything_is_let_go_once_the_pictures_take_more_room_than_allowed()
    {
        var store = Store(budget: 25);
        store.Add("a", new string('a', 10));
        store.Add("b", new string('b', 10));
        store.Add("c", new string('c', 10));
        Assert.False(store.TryGet("a", out _));
        Assert.False(store.TryGet("b", out _));
        Assert.True(store.TryGet("c", out _));
        store.Add("d", new string('d', 10)); // counted from the fresh start, so there is room
        Assert.True(store.TryGet("c", out _));
        Assert.True(store.TryGet("d", out _));
    }

    [Fact]
    public void The_same_picture_added_twice_is_counted_once()
    {
        var store = Store(budget: 25);
        store.Add("a", new string('a', 10));
        store.Add("b", new string('b', 10));
        store.Add("b", new string('b', 10));
        Assert.True(store.TryGet("a", out _));
    }

    [Fact]
    public void There_is_still_a_limit_on_how_many_are_held()
    {
        var store = Store(budget: 1000, count: 2);
        store.Add("a", "a");
        store.Add("b", "b");
        store.Add("c", "c");
        Assert.False(store.TryGet("a", out _));
        Assert.True(store.TryGet("c", out _));
    }
}
