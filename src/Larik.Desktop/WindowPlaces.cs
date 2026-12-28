using System.Text.Json;
using System.Text.Json.Serialization;
using Goo;

namespace Larik.Desktop;

internal sealed record SavedRect(double X, double Y, double Width, double Height);

internal sealed record SavedPlace(
    int Fields, SavedRect Bounds, int State, string Display, SavedRect DisplayBounds, double Scale);

[JsonSerializable(typeof(SavedPlace))]
internal sealed partial class WindowPlaceJson : JsonSerializerContext;

/// <summary>Where the window was, and how large, kept on this computer.</summary>
internal static class WindowPlaces
{
    private static string PathIn(string preferencesDirectory) => Path.Combine(preferencesDirectory, "window.json");

    public static void Save(string preferencesDirectory, WindowPlacement place)
    {
        static SavedRect Rect(ElementRect r) => new(r.X, r.Y, r.Width, r.Height);
        var saved = new SavedPlace(
            (int)place.Fields, Rect(place.NormalBounds), (int)place.State, place.DisplayName ?? "",
            Rect(place.DisplayBounds), place.DisplayScale);
        try
        {
            Directory.CreateDirectory(preferencesDirectory);
            File.WriteAllBytes(PathIn(preferencesDirectory), JsonSerializer.SerializeToUtf8Bytes(saved, WindowPlaceJson.Default.SavedPlace));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // The window opens in its usual place next time.
        }
    }

    public static WindowPlacement? Load(string preferencesDirectory)
    {
        static ElementRect Rect(SavedRect r) => new(r.X, r.Y, r.Width, r.Height);
        try
        {
            var path = PathIn(preferencesDirectory);
            return File.Exists(path)
                && JsonSerializer.Deserialize(File.ReadAllBytes(path), WindowPlaceJson.Default.SavedPlace) is
                    { Bounds: not null, DisplayBounds: not null, Display: not null } saved
                ? new WindowPlacement
                {
                    Fields = (WindowPlacementFields)saved.Fields,
                    NormalBounds = Rect(saved.Bounds),
                    State = (WindowState)saved.State,
                    DisplayName = saved.Display,
                    DisplayBounds = Rect(saved.DisplayBounds),
                    DisplayScale = saved.Scale,
                }
                : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }
}
