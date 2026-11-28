using Microsoft.AspNetCore.Components;
using PrintServer.WebUi;

namespace PrintServer.UnitTests.WebUi;

internal static class TestText
{
    /// <summary>The page text for an address: <c>/</c> is English, <c>/it/...</c> is Italian.</summary>
    public static UiText Create(string path = "/")
    {
        var navigation = new FakeNavigationManager();
        navigation.At(path);
        return new UiText(navigation);
    }

    public static NavigationManager Navigation(string path)
    {
        var navigation = new FakeNavigationManager();
        navigation.At(path);
        return navigation;
    }
}
