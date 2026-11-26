namespace TuckIn;

/// <summary>What the main window needs from any MDI child (folder window or search results).</summary>
internal interface IFileWindow
{
    /// <summary>Full paths of the selected items in display order (the focused item if none is selected).</summary>
    IReadOnlyList<string> GetTargetPaths();

    void SelectAll();

    void RefreshContents();

    /// <summary>The folder a new search should start from.</summary>
    string SearchOrigin { get; }

    string StatusText { get; }

    event EventHandler? StatusChanged;
}
