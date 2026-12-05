using System.Text.Json;
using System.Text.Json.Serialization;

namespace TuckIn;

/// <summary>Everything TuckIn remembers between runs, stored as settings.json in the data folder.</summary>
internal sealed class AppSettings
{
    private const int HistoryLimit = 20;
    public const string FileName = "settings.json";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public WindowRect? MainWindow { get; set; }
    public bool MainMaximized { get; set; }
    public List<ChildWindowState> Windows { get; set; } = new();
    public int ActiveWindow { get; set; } = -1;

    /// <summary>ウィンドウ → メインウィンドウの位置を既定にする: where 既定の位置に戻す puts the main window.</summary>
    public WindowRect? DefaultMainWindow { get; set; }
    public bool DefaultMainMaximized { get; set; }

    /// <summary>表示 → 常に手前に表示.</summary>
    public bool AlwaysOnTop { get; set; }

    /// <summary>ウィンドウ → 配置: folder windows saved by name, to open again from the menu.</summary>
    public List<WindowLayout> Layouts { get; set; } = new();

    public int ListColumns { get; set; } = 2;

    /// <summary>表示 → 進み具合の帯: when a folder window shows a banner for a copy, move or delete.</summary>
    public BannerMode OperationBanners { get; set; } = BannerMode.Always;

    public List<string> SearchOrigins { get; set; } = new();
    public List<string> SearchPatterns { get; set; } = new();
    public bool SearchIncludeSubfolders { get; set; } = true;
    public List<FavoriteFolder> Favorites { get; set; } = new();

    /// <summary>Network computers (\\NAME) shown in the folder tree after the drives, in the order added.</summary>
    public List<string> NetworkComputers { get; set; } = new();

    /// <summary>The order new folder windows start with: the last one chosen.</summary>
    public SortKey SortKey { get; set; } = SortKey.Name;
    public bool SortDescending { get; set; }

    /// <summary>表示 → 隠しファイル / 保護されたシステムファイル (see <see cref="Visibility"/>).</summary>
    public bool ShowHidden { get; set; } = true;
    public bool ShowProtected { get; set; }

    /// <summary>"auto" (the language of Windows), "ja" or "en". Takes effect at the next start.</summary>
    public string Language { get; set; } = Lang.Auto;

    /// <summary>Checking GitHub for a newer version (not in the Microsoft Store version).</summary>
    public bool CheckUpdatesAtStart { get; set; } = true;

    /// <summary>A version the user chose not to be told about at startup.</summary>
    public string? SkipVersion { get; set; }

    public static AppSettings Load(string dataDir)
    {
        try
        {
            string path = Path.Combine(dataDir, FileName);
            if (File.Exists(path))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), JsonOptions) ?? new AppSettings();
        }
        catch (Exception)
        {
            // A broken settings file must not stop the app from starting.
        }
        return new AppSettings();
    }

    public void Save(string dataDir)
    {
        try
        {
            Directory.CreateDirectory(dataDir);
            string path = Path.Combine(dataDir, FileName);
            string temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(this, JsonOptions));
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception)
        {
            // Settings are a convenience; failing to save is not fatal.
        }
    }

    /// <summary>Moves <paramref name="value"/> to the front of a most-recently-used list.</summary>
    public static void PushHistory(List<string> list, string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;
        list.RemoveAll(x => string.Equals(x, value, StringComparison.OrdinalIgnoreCase));
        list.Insert(0, value);
        if (list.Count > HistoryLimit) list.RemoveRange(HistoryLimit, list.Count - HistoryLimit);
    }
}

internal sealed class WindowRect
{
    public int X { get; set; }
    public int Y { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }

    public static WindowRect From(Rectangle r) => new() { X = r.X, Y = r.Y, Width = r.Width, Height = r.Height };

    public Rectangle ToRectangle() => new(X, Y, Width, Height);
}

/// <summary>A folder registered in the よく使うフォルダ menu.</summary>
/// <summary>When the folder windows show the banner of a copy, move or delete (stored as a number).</summary>
internal enum BannerMode
{
    /// <summary>Never: the window title and the taskbar still show the progress.</summary>
    Never = 0,

    /// <summary>Only once Windows shows its own progress or question window for the operation (it takes a while).</summary>
    LongOnly = 1,

    /// <summary>For every operation (the default, as in earlier versions).</summary>
    Always = 2,
}

internal sealed class FavoriteFolder
{
    /// <summary>
    /// The name the menu shows; empty (the default since 0.6.3) shows <see cref="Path"/> instead.
    /// Earlier versions always filled in the folder name, and those names are kept.
    /// </summary>
    public string Name { get; set; } = "";
    public string Path { get; set; } = "";

    public FavoriteFolder Clone() => new() { Name = Name, Path = Path };

    /// <summary>How the menu and messages refer to the folder: its name, or its path when it has none.</summary>
    [JsonIgnore]
    public string Label => Name.Length > 0 ? Name : Path;

    /// <summary>The name offered in the Organize dialog: the folder's own name, or "C:\" for a drive.</summary>
    public static string DefaultName(string path)
    {
        string name = System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(path));
        return name.Length > 0 ? name : path;
    }
}

internal sealed class ChildWindowState
{
    public string Path { get; set; } = "";
    public WindowRect? Bounds { get; set; }
    public bool Maximized { get; set; }
    public bool Minimized { get; set; }
    public int Splitter { get; set; }
    public SortKey SortKey { get; set; } = SortKey.Name;
    public bool SortDescending { get; set; }

    public ChildWindowState Clone()
    {
        var copy = (ChildWindowState)MemberwiseClone();
        copy.Bounds = Bounds is { } b ? WindowRect.From(b.ToRectangle()) : null;
        return copy;
    }
}

/// <summary>
/// A set of folder windows saved by name (ウィンドウ → 配置): the same things that are saved when
/// TuckIn closes, kept until the user saves over them or removes them.
/// </summary>
internal sealed class WindowLayout
{
    public string Name { get; set; } = "";
    public List<ChildWindowState> Windows { get; set; } = new();
    public int ActiveWindow { get; set; } = -1;

    public WindowLayout Clone() => new() { Name = Name, Windows = Windows.Select(w => w.Clone()).ToList(), ActiveWindow = ActiveWindow };
}
