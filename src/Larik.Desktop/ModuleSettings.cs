using System.Text.Json;
using System.Text.Json.Serialization;
using Goo;
using Goo.Widgets;
using Larik.Plugin.Abstractions;
using Larik.Plugin.Hosting;

namespace Larik.Desktop;

[JsonSerializable(typeof(Dictionary<string, Dictionary<string, string>?>))]
internal sealed partial class ModuleSettingsJson : JsonSerializerContext;

/// <summary>
/// The settings of modules, one file for all projects on this device. They are only convenience: a
/// damaged file counts as empty, and what does not fit a module any more is not used. A file that
/// cannot be read is not written over.
/// </summary>
internal sealed class ModuleSettings(string path) : ISettingStore
{
    private readonly Lock gate = new();
    private Dictionary<string, Dictionary<string, string>?>? known;

    public string? Read(string moduleId, string key)
    {
        lock (gate)
        {
            try
            {
                return (known ??= Load()).GetValueOrDefault(moduleId)?.GetValueOrDefault(key);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                // Not kept, so that it is read again.
                return null;
            }
        }
    }

    /// <summary>As <see cref="Read"/>, from what the file holds now.</summary>
    public string? ReadNow(string moduleId, string key)
    {
        lock (gate)
        {
            known = null;
            return Read(moduleId, key);
        }
    }

    public void Write(string moduleId, string key, string value) => Update(moduleId, key, _ => value);

    /// <summary>Makes the new value from what the file holds now, which another window may have written.</summary>
    /// <exception cref="IOException">The file cannot be read or replaced; it stays as it is.</exception>
    /// <exception cref="UnauthorizedAccessException">The same.</exception>
    public void Update(string moduleId, string key, Func<string?, string> change)
    {
        lock (gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var held = Hold();
            var all = Load();
            var own = all[moduleId] = all.GetValueOrDefault(moduleId) ?? [];
            own[key] = change(own.GetValueOrDefault(key));
            // A name of its own, because an older version of Larik writes without the lock.
            var staged = $"{path}.{Guid.NewGuid():N}.tmp";
            try
            {
                File.WriteAllBytes(staged, JsonSerializer.SerializeToUtf8Bytes(all, ModuleSettingsJson.Default.DictionaryStringDictionaryStringString));
                File.Move(staged, path, overwrite: true);
            }
            finally
            {
                File.Delete(staged);
            }

            known = all;
        }
    }

    /// <summary>Keeps other windows from changing the file between reading and replacing it. They wait a moment.</summary>
    private FileStream Hold()
    {
        for (var tries = 1; ; tries++)
        {
            try
            {
                return new(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException && tries < 100)
            {
                // A lock that is just being deleted refuses access too.
                Thread.Sleep(10);
            }
        }
    }

    private Dictionary<string, Dictionary<string, string>?> Load()
    {
        try
        {
            return JsonSerializer.Deserialize(File.ReadAllBytes(path), ModuleSettingsJson.Default.DictionaryStringDictionaryStringString) ?? [];
        }
        catch (Exception error) when (error is JsonException or FileNotFoundException or DirectoryNotFoundException)
        {
            return [];
        }
    }
}

/// <summary>The controls for the settings of a module, under its switch.</summary>
internal static class ModuleSettingsView
{
    public static Blob? Of(Desk desk, string moduleId)
    {
        var settings = desk.Workspace.Modules.SettingsOf(moduleId);
        if (settings.Count == 0)
        {
            return null;
        }

        void Set(string key, string value) => Kit.Run(desk, () => { desk.Workspace.SetModule(moduleId, key, value); });

        Blob Control(SettingContribution setting, string value) => setting switch
        {
            ChoiceSetting choice => new ComboBox(
                [.. choice.Options.Select(option => new SelectionItem(option.Value, option.Title, null!, false))], value, id => Set(setting.Key, id), null!)
            {
                Label = setting.Title, Density = Density.Compact, Searchable = choice.Options.Count > 12,
            },
            NumberSetting number => Kit.Step(
                setting.Title, SettingValue.Number(value), number.Step, number.Least, number.Most, next => Set(setting.Key, SettingValue.Of(next))),
            _ => new ToggleSwitch(value == "true", on => Set(setting.Key, SettingValue.Of(on)), setting.Title) { Density = Density.Compact },
        };

        return new Column([.. settings.Select(s => Control(s.Setting, s.Value))])
        {
            Gap = 8, Padding = new Edges(4, 0, 6, 0), FlexShrink = 0,
        };
    }
}
