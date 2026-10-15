namespace Sadk.Engine;

/// The remake's `<user data>` folder (docs/remake/assets.md §3): Godot's `user://` of the game project, whose
/// `project.godot` sets a custom user folder named `sadk-remake`. The headless runner computes the same path, so
/// both share one conversion.
public static class UserData
{
    public const string FolderName = "sadk-remake";

    /// Set by the game to Godot's `OS.GetUserDataDir()`, so the engine and Godot never disagree.
    public static string? RootOverride { get; set; }

    public static string Root
    {
        get
        {
            if (RootOverride is { Length: > 0 } given) return given;
            if (Environment.GetEnvironmentVariable("SADK_USER_DATA") is { Length: > 0 } custom) return custom;
            if (OperatingSystem.IsWindows())
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), FolderName);
            if (OperatingSystem.IsMacOS())
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support", FolderName);
            var xdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
            return Path.Combine(string.IsNullOrEmpty(xdg)
                ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "share") : xdg, FolderName);
        }
    }

    public static string Converted => Path.Combine(Root, "converted");

    /// The folder the first start suggests for the converted files (about 1.3 GB): on Windows the local, not the
    /// roaming application data; elsewhere the user folder. The player's choice is kept in the game folder's
    /// `settings.xml` (GameFolderSettings).
    public static string DefaultConversionFolder => OperatingSystem.IsWindows()
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), FolderName, "converted")
        : Converted;
}
