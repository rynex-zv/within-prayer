namespace WithinPrayer.Core.Models;

public sealed class FastingOffsets {
    public int ImsakAdvanceMinutes { get; init; } = 10;
    public int IftarDelayMinutes { get; init; }

    public static FastingOffsets Default => new FastingOffsets();
}
