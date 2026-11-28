using System.Resources;

namespace PrintServer.WebUi;

/// <summary>The localized strings of the page. Keys are in English and so are the neutral resources; Italian is the translation.</summary>
internal static class Strings
{
    internal static ResourceManager Manager { get; } = new("PrintServer.WebUi.Resources.Strings", typeof(Strings).Assembly);
}
