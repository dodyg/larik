using Larik.Desktop;

namespace Larik.Tests.U01;

public sealed class WindowSizeTests
{
    /// <summary>Otherwise restoring a maximized window looks as if the button did nothing.</summary>
    [Test]
    [Arguments(1280, 752)]
    [Arguments(1920, 1032)]
    [Arguments(3840, 2112)]
    public async Task The_normal_window_is_clearly_smaller_than_the_display(double width, double height)
    {
        var size = WorkspaceWindow.Fit(width, height);

        await Assert.That(size.Width).IsLessThanOrEqualTo(width * 0.75);
        await Assert.That(size.Height).IsLessThanOrEqualTo(height * 0.8);
        await Assert.That(size.Width).IsLessThanOrEqualTo(1200);
        await Assert.That(size.Height).IsLessThanOrEqualTo(800);
    }
}
