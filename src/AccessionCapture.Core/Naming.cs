using System.Text.RegularExpressions;

namespace AccessionCapture.Core;

/// <summary>File-name rules, matching the browser prototype: case number + ending + ".jpg".</summary>
public static partial class Naming
{
    // Characters Windows forbids in file names, plus control characters (scanners may send CR/LF/Tab).
    [GeneratedRegex(@"[\\/:*?""<>|\x00-\x1f]")]
    private static partial Regex Forbidden();

    public static string Clean(string? s) => Forbidden().Replace(s ?? "", "").Trim().TrimEnd('.', ' ');

    /// <summary>The name without extension, or "" when there is no case number.</summary>
    public static string BaseName(string? caseNo, string? ending)
    {
        var c = Clean(caseNo);
        return c.Length == 0 ? "" : c + Clean(ending);
    }

    /// <summary>n = 1 gives "base.jpg"; n &gt;= 2 gives "base_n.jpg".</summary>
    public static string Candidate(string baseName, int n) => n <= 1 ? baseName + ".jpg" : $"{baseName}_{n}.jpg";

    public const int MaxCandidates = 999;
}
