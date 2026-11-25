namespace AccessionCapture.Core;

public static class CameraChoice
{
    /// <summary>
    /// The saved camera, by id, then by name (its id changes if it is moved to another USB port).
    /// Only when no camera has ever been chosen does it fall back to the first one. A saved camera that
    /// is missing gives null: the app must wait for it, never switch to another camera (a laptop or
    /// room camera would save pictures of the room under case numbers).
    /// </summary>
    public static T? Choose<T>(IReadOnlyList<T> cams, Func<T, string> id, Func<T, string> name, string? savedId, string? savedName)
        where T : class
    {
        var saved = !string.IsNullOrEmpty(savedId) || !string.IsNullOrEmpty(savedName);
        return cams.FirstOrDefault(c => !string.IsNullOrEmpty(savedId) && id(c) == savedId)
               ?? cams.FirstOrDefault(c => !string.IsNullOrEmpty(savedName) && name(c) == savedName)
               ?? (saved ? null : cams.FirstOrDefault());
    }
}
