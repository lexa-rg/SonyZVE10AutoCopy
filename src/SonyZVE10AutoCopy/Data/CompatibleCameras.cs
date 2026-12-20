namespace SonyZVE10AutoCopy.Data;

public sealed record CameraGroup(string GroupKey, string[] Models);

public static class CompatibleCameras
{
    public static readonly IReadOnlyList<CameraGroup> Groups =
    [
        new CameraGroup("CameraGroupZV", ["ZV-E10", "ZV-E10 II", "ZV-1", "ZV-1 II", "ZV-1F", "ZV-E1"]),
        new CameraGroup("CameraGroupAlphaApsc", ["a6100", "a6400", "a6500", "a6600", "a6700"]),
        new CameraGroup("CameraGroupAlphaFF", ["a7 III", "a7 IV", "a7C", "a7C II", "a7CR", "a7S III", "a7R IV", "a7R V", "a9 II", "a9 III", "a1"]),
        new CameraGroup("CameraGroupCinema", ["FX30", "FX3"])
    ];
}
