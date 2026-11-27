namespace AccessionCapture.Core;

public enum QrView { None, One, Several }

/// <summary>
/// Turns a stream of QR readings from the camera into decisions for the case-number box:
/// <list type="bullet">
/// <item>a code is trusted only after it is read the same twice in a row (no single-frame misreads);</item>
/// <item>a short gap in readings (a hand over the code) does not drop it;</item>
/// <item>two different codes in view fill nothing;</item>
/// <item>after a save, that folder lying under the camera does not fill the box again until it has
///       been out of view for a moment;</item>
/// <item>a number in the box that is not what the camera sees is a mismatch (saving is blocked).</item>
/// </list>
/// Pure logic, no camera: the caller passes in each reading and the time.
/// </summary>
public sealed class CaseQrTracker
{
    private static readonly StringComparer Cmp = StringComparer.OrdinalIgnoreCase;

    private string? _candidate;
    private int _candidateReads;
    private string? _saved;
    private DateTimeOffset _savedLastSeen = DateTimeOffset.MinValue;
    /// <summary>Every code read recently, with when it was last read. A code the reader catches only now
    /// and then (part of a sheet, a second folder at an angle) still counts as in view for the hold time.</summary>
    private readonly Dictionary<string, DateTimeOffset> _seen = new(Cmp);

    /// <summary>How long a code is kept after it stops being read (a hand passing over it).</summary>
    public TimeSpan HoldAfterLost { get; init; } = TimeSpan.FromSeconds(1.5);
    /// <summary>How long the folder just saved must be out of view before its code can fill the box again.</summary>
    public TimeSpan SavedGone { get; init; } = TimeSpan.FromSeconds(1);
    /// <summary>Same reading this many times in a row before it is trusted.</summary>
    public int StableReads { get; init; } = 2;

    public QrView View { get; private set; } = QrView.None;
    /// <summary>The one code in view, once trusted; null otherwise.</summary>
    public string? Current { get; private set; }
    /// <summary>Every code read within the hold time (for Several, all of them).</summary>
    public IReadOnlyList<string> Visible { get; private set; } = [];

    public void Observe(IReadOnlyList<string> codes, DateTimeOffset now)
    {
        var distinct = codes.Where(c => c.Length > 0).Distinct(Cmp).ToList();
        foreach (var c in distinct) _seen[c] = now;
        foreach (var old in _seen.Where(kv => now - kv.Value > HoldAfterLost).Select(kv => kv.Key).ToList()) _seen.Remove(old);

        if (_saved != null && distinct.Contains(_saved, Cmp)) _savedLastSeen = now;
        if (_saved != null && now - _savedLastSeen > SavedGone) _saved = null;

        Visible = _seen.Keys.Order(Cmp).ToList();
        if (Visible.Count == 0)
        {
            View = QrView.None;
            Current = null;
            _candidate = null;
            _candidateReads = 0;
            return;
        }

        // The folder just saved, still lying there, is not a rival to the next folder.
        var rivals = Visible.Where(c => _saved == null || !Cmp.Equals(c, _saved)).ToList();
        if (rivals.Count > 1)
        {
            View = QrView.Several;
            Current = null;
            _candidate = null;
            _candidateReads = 0;
            return;
        }

        var code = rivals.Count == 1 ? rivals[0] : Visible[0];
        if (distinct.Contains(code, Cmp))
        {
            if (_candidate != null && Cmp.Equals(_candidate, code)) _candidateReads++;
            else { _candidate = code; _candidateReads = 1; }
        }

        if (_candidate != null && Cmp.Equals(_candidate, code) && _candidateReads >= StableReads)
        {
            View = QrView.One;
            Current = code;
        }
        else if (View == QrView.Several || (Current != null && !Cmp.Equals(Current, code)))
        {
            View = QrView.None; // settling on a new code: nothing to act on yet
            Current = null;
        }
    }

    /// <summary>The case number to put in an empty box, or null to leave it alone.</summary>
    public string? FillFor(string? boxText)
    {
        if (Naming.Clean(boxText).Length > 0) return null;
        if (View != QrView.One || Current == null) return null;
        if (_saved != null && Cmp.Equals(_saved, Current)) return null;
        return Current;
    }

    /// <summary>
    /// The codes the camera sees when they disagree with the box, or null when there is nothing to
    /// object to: empty box, nothing in view, the box matches a code in view, or the only code in view
    /// is the folder just saved.
    /// </summary>
    public IReadOnlyList<string>? MismatchWith(string? boxText)
    {
        var box = Naming.Clean(boxText);
        if (box.Length == 0 || View == QrView.None) return null;
        if (View == QrView.One && Current == null) return null;
        var seen = Visible.Where(c => _saved == null || !Cmp.Equals(c, _saved)).ToList();
        if (seen.Count == 0 || seen.Contains(box, Cmp)) return null;
        return seen;
    }

    /// <summary>Call after a save: that case's folder may stay in view without refilling the box.</summary>
    public void Saved(string caseNo, DateTimeOffset now)
    {
        _saved = Naming.Clean(caseNo);
        _savedLastSeen = now;
    }
}
