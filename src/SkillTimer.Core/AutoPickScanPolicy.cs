namespace SkillTimer.Core;

public static class AutoPickScanPolicy
{
    public static bool AllowFullRegion(KeycapProof? previous, KeycapProof? current)
        => previous is { } before && current is { } now && KeycapProof.Same(before, now);
}
