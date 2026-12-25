using Larik.Plugin.Abstractions;

namespace Larik.Plugin.Hosting;

/// <summary>What the help of a module can be.</summary>
internal static class HelpRules
{
    /// <summary>Why it cannot be shown, or null.</summary>
    public static string? Problem(IReadOnlyList<HelpTopic> topics) =>
        topics.Count > HelpTopic.MostTopics ? "It has too many help topics."
        : topics.Any(t => string.IsNullOrWhiteSpace(t.Title) || t.Title.Length > HelpTopic.MostTitle || t.Title.Any(char.IsControl))
            ? "The title of a help topic is empty or not one short line."
        : topics.DistinctBy(t => t.Title).Count() < topics.Count ? "Two help topics have the same title."
        : topics.Any(t => string.IsNullOrWhiteSpace(t.Markdown) || t.Markdown.Length > HelpTopic.MostText || t.Markdown.Contains('\0'))
            ? "The text of a help topic is empty, too long or not text."
        : null;
}
