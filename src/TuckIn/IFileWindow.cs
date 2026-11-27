namespace TuckIn;

/// <summary>What the main window needs from any MDI child (folder window or search results).</summary>
internal interface IFileWindow
{
    /// <summary>Full paths of the selected items in display order (the focused item if none is selected).</summary>
    IReadOnlyList<string> GetTargetPaths();

    void SelectAll();

    void SelectNone();

    void RefreshContents();

    /// <summary>The folder a new search should start from.</summary>
    string SearchOrigin { get; }

    /// <summary>The selected folders and files, or all in the list when nothing is selected (null: none to show).</summary>
    ItemCounts? Counts { get; }

    /// <summary>The rest of the status bar's text, after the counts.</summary>
    string StatusText { get; }

    event EventHandler? StatusChanged;
}
