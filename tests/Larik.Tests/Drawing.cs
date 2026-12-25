using System.Runtime.CompilerServices;
using Goo;

namespace Larik.Tests;

/// <summary>
/// Every test draws in software. Goo takes the choice only before the first window or offscreen session,
/// so it cannot be left to the class that happens to run first.
/// </summary>
internal static class Drawing
{
    [ModuleInitializer]
    internal static void Choose() => Goo.Application.Renderer = RendererPreference.Software;
}
