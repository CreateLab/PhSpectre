namespace PhSpectre.Camera;

public enum FujiBankAccess
{
    Direct,
    BackupOnly,
}

public sealed record FujiCameraProfile(
    string Model,
    int SlotCount,
    bool WriteVerified,
    FujiBankAccess Access = FujiBankAccess.Direct,
    IReadOnlySet<ushort>? AbsentProperties = null)
{
    public bool IsAbsent(ushort property) => AbsentProperties?.Contains(property) ?? false;
}

public static class FujiCameraProfiles
{
    private static readonly IReadOnlySet<ushort> NoSmoothSkin = new HashSet<ushort> { FujiSlotCodec.PropSmoothSkin };

    // Slot counts: X-T5 and X-M5 probed, the rest from fujifilm-ptp-reference and manuals.
    private static readonly IReadOnlyList<FujiCameraProfile> Known =
    [
        new("X-T5", SlotCount: 7, WriteVerified: true),
        new("X-M5", SlotCount: 4, WriteVerified: true),
        new("X-H2", SlotCount: 7, WriteVerified: false),
        new("X-H2S", SlotCount: 7, WriteVerified: false),
        new("X-T50", SlotCount: 7, WriteVerified: false),
        new("X-T30 III", SlotCount: 7, WriteVerified: false),
        new("X-E5", SlotCount: 7, WriteVerified: false),
        new("X100VI", SlotCount: 7, WriteVerified: false),
        new("X-S20", SlotCount: 4, WriteVerified: false, AbsentProperties: NoSmoothSkin),

        new("X-T4", SlotCount: 7, WriteVerified: false),
        new("X-T30 II", SlotCount: 7, WriteVerified: false),
        new("X-E4", SlotCount: 7, WriteVerified: false),
        new("X100V", SlotCount: 7, WriteVerified: false),
        new("X-S10", SlotCount: 4, WriteVerified: false, AbsentProperties: NoSmoothSkin),

        new("X-T3", SlotCount: 7, WriteVerified: false, FujiBankAccess.BackupOnly),
        new("X-T30", SlotCount: 7, WriteVerified: false, FujiBankAccess.BackupOnly),
        new("X100F", SlotCount: 7, WriteVerified: false, FujiBankAccess.BackupOnly),
    ];

    public static IReadOnlyList<FujiCameraProfile> All => Known;

    public static FujiCameraProfile? Find(string model)
    {
        var key = Normalize(model);
        return Known.FirstOrDefault(p => Normalize(p.Model) == key);
    }

    private static string Normalize(string model) =>
        new(model.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());
}
