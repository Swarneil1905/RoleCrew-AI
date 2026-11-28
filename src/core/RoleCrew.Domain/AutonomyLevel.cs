namespace RoleCrew.Domain;

// Per-crew rule for when a run stops to ask the owner (crew files #36, approval gating #40).
public enum AutonomyLevel
{
    WatchOnly,
    ApproveKeySteps,
    ApproveEverything,
}
