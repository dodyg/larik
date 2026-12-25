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
/// damaged file counts as empty, and what does not fit a module any more is not used.
/// </summary>
internal sealed class ModuleSettings(string path) : ISettingStore
{
    private readonly Lock gate = new();
    private Dictionary<string, Dictionary<string, string>?>? known;

    public string? Read(string moduleId, string key)
    {
        lock (gate)
        {
            return (known ??= Load()).GetValueOrDefault(moduleId)?.GetValueOrDefault(key);
        }
    }

    public void Write(string moduleId, string key, string value)
    {
        lock (gate)
        {
            // Another window may have written since.
            var all = Load();
            var own = all[moduleId] = all.GetValueOrDefault(moduleId) ?? [];
            own[key] = value;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path + ".tmp", JsonSerializer.SerializeToUtf8Bytes(all, ModuleSettingsJson.Default.DictionaryStringDictionaryStringString));
            File.Move(path + ".tmp", path, overwrite: true);
            known = all;
        }
    }

    private Dictionary<string, Dictionary<string, string>?> Load()
    {
        try
        {
            return File.Exists(path)
                ? JsonSerializer.Deserialize(File.ReadAllBytes(path), ModuleSettingsJson.Default.DictionaryStringDictionaryStringString) ?? []
                : [];
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException)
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
            Gap = 8, Padding = new Edges(0, 0, 6, 20), FlexShrink = 0,
        };
    }
}
