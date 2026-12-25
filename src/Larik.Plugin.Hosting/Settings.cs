using System.Globalization;
using System.Text.RegularExpressions;
using Larik.Plugin.Abstractions;

namespace Larik.Plugin.Hosting;

/// <summary>Where the settings of modules are kept on this device. Called from any thread.</summary>
public interface ISettingStore
{
    string? Read(string moduleId, string key);

    void Write(string moduleId, string key, string value);
}

/// <summary>What a setting can be and how its value is written.</summary>
internal static partial class SettingRules
{
    public static string Default(SettingContribution setting) => setting switch
    {
        ChoiceSetting choice => choice.Default,
        SwitchSetting on => on.Default ? "true" : "false",
        NumberSetting number => number.Default.ToString(CultureInfo.InvariantCulture),
        _ => "",
    };

    public static double Number(string value) =>
        double.TryParse(value, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number)
            ? number : double.NaN;

    public static bool Fits(SettingContribution setting, string value) => setting switch
    {
        ChoiceSetting choice => choice.Options.Any(option => option.Value == value),
        SwitchSetting => value is "true" or "false",
        NumberSetting number => Number(value) >= number.Least && Number(value) <= number.Most,
        _ => false,
    };

    /// <summary>Why the settings of a module cannot be used, or null.</summary>
    public static string? Problem(IReadOnlyList<SettingContribution> settings)
    {
        var bad = settings.FirstOrDefault(setting => !Key().IsMatch(setting.Key)
            || settings.Count(other => other.Key == setting.Key) > 1
            || !Fits(setting, Default(setting))
            || (setting is NumberSetting number && !(number.Step > 0))
            || (setting is ChoiceSetting choice && choice.Options.DistinctBy(option => option.Value).Count() != choice.Options.Count));
        return bad is null ? null : $"The setting {bad.Key} makes no sense.";
    }

    [GeneratedRegex(@"\A[A-Za-z0-9_-]+\z")]
    private static partial Regex Key();
}
