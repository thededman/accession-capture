using AccessionCapture.Core;

namespace AccessionCapture.Core.Tests;

public class CameraChoiceTests
{
    private sealed record Cam(string Id, string Name);

    private static readonly Cam Laptop = new("laptop-id", "MacBook Pro Camera");
    private static readonly Cam DocCam = new("doc-id", "USB Camera");

    private static Cam? Choose(IReadOnlyList<Cam> cams, string? id, string? name) =>
        CameraChoice.Choose(cams, c => c.Id, c => c.Name, id, name);

    [Fact]
    public void FirstRunTakesTheFirstCamera() => Assert.Equal(Laptop, Choose([Laptop, DocCam], null, null));

    [Fact]
    public void SavedCameraById() => Assert.Equal(DocCam, Choose([Laptop, DocCam], "doc-id", "USB Camera"));

    [Fact]
    public void SavedCameraMovedToAnotherPortIsFoundByName() =>
        Assert.Equal(DocCam with { Id = "new-port" }, Choose([Laptop, DocCam with { Id = "new-port" }], "doc-id", "USB Camera"));

    [Fact]
    public void SavedCameraMissingNeverFallsBackToAnotherCamera() =>
        Assert.Null(Choose([Laptop], "doc-id", "USB Camera")); // found on the VM test: it switched to the laptop camera
}
