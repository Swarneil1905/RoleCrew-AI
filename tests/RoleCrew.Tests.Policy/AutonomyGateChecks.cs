using RoleCrew.Domain;
using RoleCrew.Policy;

internal static class AutonomyGateChecks
{
    public static void Run()
    {
        // level x step x firstWrite -> owner is asked?
        var cases = new (AutonomyLevel Level, GateStep Step, bool FirstWrite, bool Ask)[]
        {
            (AutonomyLevel.WatchOnly, GateStep.Write, true, false),
            (AutonomyLevel.WatchOnly, GateStep.Spawn, false, false),
            (AutonomyLevel.WatchOnly, GateStep.Command, false, false),
            (AutonomyLevel.WatchOnly, GateStep.Budget, false, false),
            (AutonomyLevel.WatchOnly, GateStep.Other, false, false),
            (AutonomyLevel.ApproveKeySteps, GateStep.Write, true, true),
            (AutonomyLevel.ApproveKeySteps, GateStep.Write, false, false),
            (AutonomyLevel.ApproveKeySteps, GateStep.Spawn, false, true),
            (AutonomyLevel.ApproveKeySteps, GateStep.Command, false, true),
            (AutonomyLevel.ApproveKeySteps, GateStep.Budget, false, true),
            (AutonomyLevel.ApproveKeySteps, GateStep.Other, false, false),
            (AutonomyLevel.ApproveEverything, GateStep.Write, true, true),
            (AutonomyLevel.ApproveEverything, GateStep.Write, false, true),
            (AutonomyLevel.ApproveEverything, GateStep.Spawn, false, true),
            (AutonomyLevel.ApproveEverything, GateStep.Command, false, true),
            (AutonomyLevel.ApproveEverything, GateStep.Budget, false, true),
            (AutonomyLevel.ApproveEverything, GateStep.Other, false, true),
        };
        foreach (var c in cases)
            if (AutonomyGate.NeedsOwner(c.Level, c.Step, c.FirstWrite) != c.Ask)
                throw new Exception($"Autonomy gate: {c.Level} {c.Step} firstWrite={c.FirstWrite} expected ask={c.Ask}");
        // The budget trigger fires once, on the call that crosses 50% of a limit.
        void Cross(decimal before, decimal after, decimal max, bool expected)
        {
            if (AutonomyGate.CrossesHalf(before, after, max) != expected)
                throw new Exception($"CrossesHalf({before},{after},{max}) expected {expected}");
        }
        Cross(0.4m, 0.6m, 1m, true);
        Cross(0.5m, 0.6m, 1m, true); // exactly half is not yet over half
        Cross(0.1m, 0.5m, 1m, false); // exactly half is not over half
        Cross(0.6m, 0.9m, 1m, false);
        Cross(0m, 5m, 0m, false); // no limit set, nothing to cross
        Console.WriteLine("Policy: autonomy levels x key steps and 50% budget crossing passed.");
    }
}
