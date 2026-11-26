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
    private DateTimeOffset _lastSeen = DateTimeOffset.MinValue;
    private string? _saved;
    private DateTimeOffset _savedLastSeen = DateTimeOffset.MinValue;

    /// <summary>How long a code is kept after it stops being read (a hand passing over it).</summary>
    public TimeSpan HoldAfterLost { get; init; } = TimeSpan.FromSeconds(1.5);
    /// <summary>How long the folder just saved must be out of view before its code can fill the box again.</summary>
    public TimeSpan SavedGone { get; init; } = TimeSpan.FromSeconds(1);
    /// <summary>Same reading this many times in a row before it is trusted.</summary>
    public int StableReads { get; init; } = 2;

    public QrView View { get; private set; } = QrView.None;
    /// <summary>The one code in view, once trusted; null otherwise.</summary>
    public string? Current { get; private set; }
    /// <summary>Every code in the latest reading (for Several, all of them).</summary>
    public IReadOnlyList<string> Visible { get; private set; } = [];

    public void Observe(IReadOnlyList<string> codes, DateTimeOffset now)
    {
        var distinct = codes.Where(c => c.Length > 0).Distinct(Cmp).ToList();

        if (_saved != null && distinct.Contains(_saved, Cmp)) _savedLastSeen = now;
        if (_saved != null && now - _savedLastSeen > SavedGone) _saved = null;

        if (distinct.Count == 0)
        {
            if (now - _lastSeen > HoldAfterLost)
            {
                View = QrView.None;
                Current = null;
                Visible = [];
                _candidate = null;
                _candidateReads = 0;
            }
            return;
        }

        _lastSeen = now;
        if (distinct.Count > 1)
        {
            View = QrView.Several;
            Current = null;
            Visible = distinct;
            _candidate = null;
            _candidateReads = 0;
            return;
        }

        var code = distinct[0];
        if (_candidate != null && Cmp.Equals(_candidate, code)) _candidateReads++;
        else { _candidate = code; _candidateReads = 1; }

        if (_candidateReads >= StableReads)
        {
            View = QrView.One;
            Current = code;
            Visible = distinct;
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
