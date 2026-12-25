using Goo;
using Larik.Desktop;
using Larik.Plugin.Abstractions;
using Window = Larik.Tests.U01.Window;

namespace Larik.Tests.O11;

/// <summary>Settings of modules, and the typewriter sounds that use them.</summary>
public sealed class TypewriterTests
{
    private sealed class Heard : ISoundPlayer
    {
        public List<short[]> Clips { get; } = [];

        public void Play(short[] samples)
        {
            lock (Clips)
            {
                Clips.Add(samples);
            }
        }

        public int Count
        {
            get
            {
                lock (Clips)
                {
                    return Clips.Count;
                }
            }
        }
    }

    private static string? Setting(Window window, string key) =>
        window.Workspace.Modules.SettingsOf(TypewriterModule.Id).Single(s => s.Setting.Key == key).Value;

    private static TextCommand Insert(string text) => TextCommand.Insert(text);

    [Test]
    public async Task Each_key_is_heard_once_the_module_is_on_and_what_is_not_typed_is_not()
    {
        var heard = new Heard();
        using var window = new Window(sounds: heard);
        window.Workspace.Typed(Insert("a"));
        await Assert.That(await window.Workspace.EnableModuleAsync(TypewriterModule.Id)).IsTrue();
        await Eventually.TrueAsync(() => window.Workspace.SoundsReady);
        await Assert.That(heard.Count).IsEqualTo(0);

        foreach (var command in new[]
        {
            Insert("a"), Insert(" "), Insert("\n"), new TextCommand(TextCommandKind.DeleteBackward, false),
        })
        {
            window.Workspace.Typed(command);
        }

        await Assert.That(heard.Count).IsEqualTo(4);
        await Assert.That(heard.Clips.Distinct().Count()).IsEqualTo(4);

        foreach (var kind in new[] { TextCommandKind.Paste, TextCommandKind.MoveLeft, TextCommandKind.Undo, TextCommandKind.SelectAll })
        {
            window.Workspace.Typed(new TextCommand(kind, false));
        }

        await window.Workspace.DisableModuleAsync(TypewriterModule.Id);
        window.Workspace.Typed(Insert("a"));
        await Assert.That(heard.Count).IsEqualTo(4);
    }

    [Test]
    public async Task A_setting_is_kept_for_the_next_time_and_a_change_can_be_heard()
    {
        var heard = new Heard();
        using var window = new Window(sounds: heard);
        await window.Workspace.EnableModuleAsync(TypewriterModule.Id);
        await Eventually.TrueAsync(() => window.Workspace.SoundsReady);
        await Assert.That(Setting(window, "typewriter")).IsEqualTo("manual");

        await Assert.That(window.Workspace.SetModule(TypewriterModule.Id, "typewriter", "electric")).IsTrue();
        await Eventually.IsAsync(() => heard.Count, 1);
        await Assert.That(window.Workspace.SetModule(TypewriterModule.Id, "typewriter", "piano")).IsFalse();
        await Assert.That(window.Workspace.SetModule(TypewriterModule.Id, "volume", "400")).IsFalse();
        await Assert.That(window.Workspace.SetModule(TypewriterModule.Id, "volume", "30")).IsTrue();
        await Eventually.IsAsync(() => heard.Count, 2);
        await Assert.That(heard.Clips[1].Max()).IsLessThan(heard.Clips[0].Max());

        await window.ReopenAsync();
        await Eventually.TrueAsync(() => window.Workspace.SoundsReady);
        await Assert.That((Setting(window, "typewriter"), Setting(window, "volume"))).IsEqualTo(("electric", "30"));
        using var library = new LibraryView(window.Desk);
        new ModulesView(library, window.Desk, () => { }).View("en", () => { });
    }

    [Test]
    public async Task A_damaged_or_outdated_settings_file_gives_the_defaults()
    {
        using var window = new Window();
        var file = Path.Combine(window.Services.PreferencesDirectory, "modules.json");
        Directory.CreateDirectory(window.Services.PreferencesDirectory);
        foreach (var text in new[] { "{", "null", $$$"""{"{{{TypewriterModule.Id}}}":{"typewriter":"gone","volume":"loud"}}""", $$"""{"{{TypewriterModule.Id}}":null}""" })
        {
            await File.WriteAllTextAsync(file, text);
            await window.ReopenAsync();
            await window.Workspace.EnableModuleAsync(TypewriterModule.Id);
            await Assert.That((Setting(window, "typewriter"), Setting(window, "volume"))).IsEqualTo(("manual", "50"));
        }

        await Assert.That(window.Workspace.SetModule(TypewriterModule.Id, "volume", "80")).IsTrue();
        await Assert.That(Setting(window, "volume")).IsEqualTo("80");
    }

    [Test]
    public async Task There_are_five_typewriters_that_differ_start_at_once_and_end_in_silence()
    {
        await Assert.That(TypewriterSounds.Models.Count).IsEqualTo(5);
        var letters = new List<short[]>();
        foreach (var model in TypewriterSounds.Models)
        {
            foreach (var key in Enum.GetValues<TypingKey>())
            {
                var clips = TypewriterSounds.Make(model.Id, key, volume: 1, bell: true);
                await Assert.That(clips.Count).IsGreaterThan(1);
                foreach (var clip in clips)
                {
                    var peak = clip.Max(s => Math.Abs((int)s));
                    await Assert.That(clip.Length).IsBetween(SoundContribution.Rate / 50, SoundContribution.Rate * 2);
                    await Assert.That(peak).IsBetween(3000, 32000);
                    // The hand feels a sound that comes later than this as late.
                    await Assert.That(Array.FindIndex(clip, s => Math.Abs((int)s) > peak / 4)).IsLessThan(SoundContribution.Rate / 100);
                    // An end or a start that is cut off would click.
                    await Assert.That(Math.Abs((int)clip[^1])).IsLessThan(40);
                }
            }

            letters.Add(TypewriterSounds.Make(model.Id, TypingKey.Letter, 1, true)[0]);
            await Assert.That(TypewriterSounds.Make(model.Id, TypingKey.Letter, 1, true)[0].SequenceEqual(letters[^1])).IsTrue();
            await Assert.That(TypewriterSounds.Make(model.Id, TypingKey.Return, 1, false)[0]
                .SequenceEqual(TypewriterSounds.Make(model.Id, TypingKey.Return, 1, true)[0])).IsFalse();
        }

        await Assert.That(letters.Select(l => l.Length).Distinct().Count()).IsEqualTo(5);
    }

    [Test]
    public async Task A_module_that_makes_unfit_sounds_is_turned_off_and_typing_goes_on()
    {
        var heard = new Heard();
        using var window = new Window(sounds: heard);
        var asked = 0;
        await window.Workspace.Modules.ActivateAsync(new Loud(() => asked++));
        for (var i = 0; i < 5; i++)
        {
            window.Workspace.PrepareSounds();
            await Eventually.TrueAsync(() => window.Workspace.SoundsReady);
            window.Workspace.Typed(Insert("a"));
            window.Workspace.Modules.SetSetting(Loud.Name, "on", i % 2 == 0 ? "true" : "false");
        }

        await Eventually.IsAsync(() => window.Workspace.Modules.Active.Count, 0);
        await Assert.That((heard.Count, asked)).IsEqualTo((0, 3));
    }

    private sealed class Loud(Action asked) : ILarikPlugin
    {
        public const string Name = "dev.larik.loud";

        public PluginDescriptor Descriptor { get; } = new(Name, new Version(1, 0), 1, 1);

        public ValueTask ActivateAsync(IPluginContext context, CancellationToken cancellation)
        {
            context.AddSetting(new SwitchSetting("on", "On", false));
            context.AddSound(new(Name, _ =>
            {
                asked();
                return [new short[SoundContribution.Rate * 60]];
            }));
            return ValueTask.CompletedTask;
        }

        public ValueTask DeactivateAsync() => ValueTask.CompletedTask;
    }
}
