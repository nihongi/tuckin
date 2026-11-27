using System.Text.RegularExpressions;

namespace TuckIn;

/// <summary>
/// Matches file names against what the user typed in the search dialog:
/// several patterns separated by ";", each a wildcard (* ?) matched against the whole name,
/// or — without wildcards — a part of the name. Case is ignored.
/// </summary>
internal sealed class NameMatcher
{
    private readonly Regex _regex;

    public NameMatcher(string input)
    {
        var parts = input.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(p => p == "*.*" ? "*" : p) // as in Windows, "*.*" also matches names without a dot
            .ToArray();
        if (parts.Length == 0) throw new ArgumentException(T("検索するファイル名を入力してください。", "Enter a file name to search for."), nameof(input));
        var alternatives = parts.Select(p => p.IndexOfAny(['*', '?']) >= 0
            ? "^" + Regex.Escape(p).Replace(@"\*", ".*").Replace(@"\?", ".") + "$"
            : Regex.Escape(p));
        _regex = new Regex(string.Join("|", alternatives.Select(a => "(?:" + a + ")")),
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline);
    }

    public bool IsMatch(ReadOnlySpan<char> name) => _regex.IsMatch(name);
}
