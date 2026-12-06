using System.Text.Json;

namespace KitSpc2Midi.Gui;

/// <summary>
/// Window layout kept between runs: for now, how tall the voices and parts area is
/// above the preview. Stored in the user's local app data folder.
/// </summary>
public sealed class LayoutSettings
{
    public const double DefaultListsHeight = 330;

    /// <summary>Height in pixels of the voices / score parts area above the splitter.</summary>
    public double ListsHeight { get; set; } = DefaultListsHeight;

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KitSPC2MIDI", "layout.json");

    public static LayoutSettings Load(string? path = null)
    {
        try
        {
            path ??= DefaultPath;
            if (File.Exists(path) && JsonSerializer.Deserialize<LayoutSettings>(File.ReadAllText(path)) is { } s)
            {
                if (!double.IsFinite(s.ListsHeight) || s.ListsHeight <= 0) s.ListsHeight = DefaultListsHeight;
                return s;
            }
        }
        catch (Exception) { /* A damaged file just means the default layout. */ }
        return new LayoutSettings();
    }

    public void Save(string? path = null)
    {
        try
        {
            path ??= DefaultPath;
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception) { /* Not being able to save the layout is never worth an error. */ }
    }
}
