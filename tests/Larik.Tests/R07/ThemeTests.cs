using Larik.Desktop;
using Larik.Editor;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.R07;

public sealed class ThemeTests
{
    private static string Folder() => Path.Combine(Path.GetTempPath(), "larik-r07-" + Guid.NewGuid().ToString("N"));

    [Test]
    public async Task Sixteen_presets_are_readable_and_match_the_stated_contrast()
    {
        await Assert.That(Themes.Presets.Count).IsEqualTo(16);
        foreach (var preset in Themes.Presets)
        {
            await Assert.That(Themes.Problem(Themes.Colors(preset))).IsNull().Because(preset.Name);
        }

        var light = Themes.Presets.Single(p => p.Name == "Light");
        await Assert.That(Math.Round(Themes.Contrast(light.Body, light.Canvas), 2)).IsEqualTo(15.57);
        var mocha = Themes.Presets.Single(p => p.Name == "Mocha");
        await Assert.That(Math.Round(Themes.Contrast(mocha.Accent, mocha.Canvas), 2)).IsEqualTo(9.39);
    }

    [Test]
    public async Task Windows_is_followed_and_its_contrast_mode_overrides_every_choice()
    {
        var chosen = Appearance.Default;

        await Assert.That(Themes.Resolve(chosen, new(true, false, 1)).Name).IsEqualTo("Dark");
        await Assert.That(Themes.Resolve(chosen, new(false, false, 1)).Name).IsEqualTo("Light");
        await Assert.That(Themes.Resolve(chosen with { Theme = "Sage" }, new(true, false, 1)).Name).IsEqualTo("Sage");
        var contrast = Themes.Resolve(chosen with { Theme = "Sage" }, new(false, true, 2));
        await Assert.That(contrast.Name).IsEqualTo(Themes.HighContrastName);
        await Assert.That(contrast["canvas"]).IsEqualTo(0x000000);
        await Assert.That(contrast.Scale).IsEqualTo(2);
    }

    [Test]
    public async Task A_preview_is_cancelled_without_loss_and_an_unreadable_variation_is_explained()
    {
        var folder = Folder();
        var service = new ThemeService(folder);
        service.Save(service.Current with { Theme = "Paper" });

        service.Preview(service.Current with { Theme = "Ember" });
        await Assert.That(service.Snapshot.Name).IsEqualTo("Ember");
        service.Cancel();
        await Assert.That(service.Snapshot.Name).IsEqualTo("Paper");

        var bad = new PersonalTheme("Faint", "Light", new() { ["text"] = "#EEEEEE" });
        await Assert.That(Themes.Problem(bad)!).Contains("4.5:1");
        await Assert.That(Themes.Problem(bad with { Colors = new() { ["text"] = "red" } })!).Contains("#RRGGBB");
        var mine = new PersonalTheme("Mine", "Light", new() { ["heading"] = "#7A1F1F" });
        await Assert.That(Themes.Problem(mine)).IsNull();
        service.Save(service.Current with { Theme = "Mine", Personal = [mine] });

        var reopened = new ThemeService(folder);
        await Assert.That(reopened.Snapshot.Name).IsEqualTo("Mine");
        await Assert.That(reopened.Snapshot["heading"]).IsEqualTo(0x7A1F1F);
        Directory.Delete(folder, true);
    }

    [Test]
    public async Task Writing_and_reading_profiles_are_independent_and_broken_preferences_fall_back()
    {
        var folder = Folder();
        var service = new ThemeService(folder);
        service.Save(service.Current with { Writing = service.Current.Writing with { Font = "Segoe UI", Size = 16 } });

        await Assert.That(new ThemeService(folder).Current.Writing.Size).IsEqualTo(16);
        await Assert.That(new ThemeService(folder).Current.Reading).IsEqualTo(Appearance.Default.Reading);
        await File.WriteAllTextAsync(Path.Combine(folder, "appearance.json"), "{\"theme\":null}");
        await Assert.That(new ThemeService(folder).Current).IsNotNull();
        await Assert.That(new ThemeService(folder).Snapshot.Writing).IsEqualTo(Appearance.Default.Writing);

        var installed = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Georgia", "Segoe UI" };
        await Assert.That(Themes.Family("Source Serif 4", installed)).IsEqualTo("Georgia");
        await Assert.That(Themes.Family("Segoe UI", installed)).IsEqualTo("Segoe UI");
        // Goo draws nothing for a letter that no named face has, so an Arabic face is always named.
        await Assert.That(Themes.Families("Georgia", serif: true)).IsEqualTo("Georgia, Amiri, Segoe UI");
        Directory.Delete(folder, true);
    }

    [Test]
    public async Task Focus_mode_hides_everything_and_puts_the_same_layout_back()
    {
        var focus = new FocusMode();
        var before = new PanelLayout(true, false, false, true, true);

        var hidden = focus.Toggle(before);
        var back = focus.Toggle(hidden);

        await Assert.That(hidden).IsEqualTo(new PanelLayout(false, false, false, false, false));
        await Assert.That(back).IsEqualTo(before);
        await Assert.That(focus.On).IsFalse();
    }

    [Test]
    public async Task Typewriter_and_paragraph_focus_change_no_text_and_dimmed_text_stays_readable()
    {
        const string text = "First.\n\nSecond one.\nstill second.\n\nThird.\n";
        using var window = new Window();
        var id = window.Workspace.CreateDocument("Scene");
        window.Workspace.Replace(id, text);
        await window.Workspace.FlushAsync();
        var pane = window.Workspace.Show(0, id);
        var caret = text.IndexOf("still", StringComparison.Ordinal);
        pane.Controller.Selection = new(new(caret), new(caret));

        pane.DimOthers(Goo.Color.Black);

        var others = Paragraphs.Others(text, caret);
        await Assert.That(string.Concat(others.Select(o => text.Substring(o.Start, o.Length))))
            .IsEqualTo("First.\n\n\nThird.\n");
        await Assert.That(window.Workspace.Current(id)).IsEqualTo(text);
        await Assert.That(pane.Controller.Selection.Active.Offset).IsEqualTo(caret);
        pane.DimOthers(null);
        await Assert.That(Typewriter.Target(100, 500, 20, 600, 0.5)).IsEqualTo(310);
        await Assert.That(Typewriter.Target(0, 10, 20, 600, 0.5)).IsEqualTo(0);
        foreach (var preset in Themes.Presets)
        {
            var theme = Themes.Resolve(Appearance.Default with { Theme = preset.Name }, SystemLook.Unknown);
            await Assert.That(Themes.Contrast(Themes.Faded(theme, 0.9), theme["canvas"])).IsGreaterThanOrEqualTo(4.5);
        }
    }

    [Test]
    public async Task Every_surface_a_control_draws_on_keeps_its_text_readable_in_every_theme()
    {
        foreach (var preset in Themes.Presets)
        {
            var colors = Look.Controls(Themes.Resolve(Appearance.Default with { Theme = preset.Name }, SystemLook.Unknown));
            foreach (var surface in new[] { "canvas", "raised", "overlay", "field", "sunken", "panel", "hover", "pressed", "active", "selection" })
            {
                await Assert.That(Themes.Contrast(colors["text"], colors[surface])).IsGreaterThanOrEqualTo(4.5)
                    .Because($"{preset.Name}: text on {surface}");
            }
        }
    }

    [Test]
    public async Task The_bundled_faces_are_the_recorded_files_and_register_under_their_families()
    {
        var recorded = File.ReadAllLines(Path.Combine(BundledFonts.Directory, "SHA256SUMS"))
            .Select(line => line.Split("  ")).ToDictionary(parts => parts[1], parts => parts[0]);
        foreach (var (file, digest) in recorded)
        {
            var bytes = File.ReadAllBytes(Path.Combine(BundledFonts.Directory, file));
            await Assert.That(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes))).IsEqualTo(digest);
        }

        foreach (var face in BundledFonts.Files)
        {
            await Assert.That(recorded.ContainsKey(face)).IsTrue();
            var folder = face[..face.IndexOf('/')];
            await Assert.That(recorded.Keys.Any(k => k.StartsWith(folder + "/", StringComparison.Ordinal) && !k.EndsWith(".ttf", StringComparison.Ordinal))).IsTrue();
        }

        var families = BundledFonts.Register();
        await Assert.That(families).IsEquivalentTo(
            new[] { "Source Serif 4", "Amiri", "IBM Plex Sans", "IBM Plex Sans Arabic", "IBM Plex Mono" });
        await Assert.That(Themes.Family(Appearance.Default.CodeFont, families)).IsEqualTo(Appearance.Default.CodeFont);

        // The text fonts a new device starts with are those that Windows brings.
        await Assert.That(Appearance.Default.Writing).IsEqualTo(new Profile("Segoe UI", 15, 500, 1.6, 80));
        await Assert.That(Appearance.Default.Reading).IsEqualTo(new Profile("Tahoma", 15, 400, 1.6, 80));
        foreach (var font in new[] { Appearance.Default.Writing.Font, Appearance.Default.Reading.Font })
        {
            await Assert.That(Themes.Family(font, FontChoices.Installed)).IsEqualTo(font);
        }
    }
}
