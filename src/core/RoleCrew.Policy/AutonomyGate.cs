using RoleCrew.Domain;

namespace RoleCrew.Policy;

public enum GateStep { Write, Spawn, Command, Budget, Other }

// Pure decision: does this step stop the run to ask the owner? No IO.
public static class AutonomyGate
{
    public static bool NeedsOwner(AutonomyLevel level, GateStep step, bool firstWrite) => level switch
    {
        AutonomyLevel.WatchOnly => false,
        AutonomyLevel.ApproveEverything => true,
        _ => step switch
        {
            GateStep.Write => firstWrite,
            GateStep.Spawn or GateStep.Command or GateStep.Budget => true,
            _ => false,
        },
    };

    // True only for the spend that moves usage from at-or-below half of the limit to above it.
    public static bool CrossesHalf(decimal before, decimal after, decimal max) =>
        max > 0 && before <= max / 2 && after > max / 2;
}
