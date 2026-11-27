namespace AccessionCapture.Core;

public enum QrView { None, One, Several }

/// <summary>Why saving is not allowed right now.</summary>
public enum QrBlock { None, Mismatch, Several }

/// <summary>
/// Turns a stream of QR readings from the camera into decisions for the case-number box:
/// <list type="bullet">
/// <item>a code is trusted only after it is read the same twice in a row (no single-frame misreads);</item>
/// <item>a code stays "in view" for a moment after its last read, so a hand passing over it does not
///       drop it and a second label the reader catches only now and then still counts;</item>
/// <item>an empty box is filled from the one label in view;</item>
/// <item>a box the camera filled (or that has been saved from) is replaced by a different label: the next
///       case's label takes over, no Esc needed;</item>
/// <item>a number typed or scanned by hand that differs from the label in view blocks saving;</item>
/// <item>two different labels in view block saving, whatever the box says.</item>
/// </list>
/// Pure logic, no camera: the caller passes in each reading and the time.
/// </summary>
public sealed class CaseQrTracker
{
    private static readonly StringComparer Cmp = StringComparer.OrdinalIgnoreCase;

    private string? _candidate;
    private int _candidateReads;
    /// <summary>Every code read recently, with when it was last read.</summary>
    private readonly Dictionary<string, DateTimeOffset> _seen = new(Cmp);

    /// <summary>How long a code counts as in view after its last read.</summary>
    public TimeSpan HoldAfterLost { get; init; } = TimeSpan.FromSeconds(1.5);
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

        Visible = _seen.Keys.Order(Cmp).ToList();
        if (Visible.Count != 1)
        {
            View = Visible.Count == 0 ? QrView.None : QrView.Several;
            Current = null;
            _candidate = null;
            _candidateReads = 0;
            return;
        }

        var code = Visible[0];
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
        else
        {
            View = QrView.None; // settling on a code: nothing to act on yet
            Current = null;
        }
    }

    /// <summary>
    /// The case number to put in the box, or null to leave it alone. An empty box is filled; a box the
    /// camera owns (filled from a label, or saved from) is replaced when a different label is in view.
    /// A box typed or scanned by hand is never overwritten.
    /// </summary>
    public string? FillFor(string? boxText, bool cameraOwnsBox)
    {
        if (View != QrView.One || Current == null) return null;
        var box = Naming.Clean(boxText);
        if (box.Length == 0) return Current;
        return cameraOwnsBox && !Cmp.Equals(box, Current) ? Current : null;
    }

    /// <summary>Whether saving under the number in the box must be refused, and why.</summary>
    public QrBlock BlockFor(string? boxText)
    {
        if (Naming.Clean(boxText).Length == 0) return QrBlock.None;
        if (View == QrView.Several) return QrBlock.Several; // which case is this? not ours to guess
        if (View == QrView.One && Current != null && !Cmp.Equals(Naming.Clean(boxText), Current)) return QrBlock.Mismatch;
        return QrBlock.None;
    }
}
