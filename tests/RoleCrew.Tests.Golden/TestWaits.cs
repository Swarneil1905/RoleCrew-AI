namespace RoleCrew.Tests.Golden;

internal static partial class Program
{
    // How long a test waits for an event it has already started. Only a hung run reaches it, so a slow CI runner never does.
    // Contract limits (such as "pause cancels the provider within 3 seconds") stay as their own explicit checks.
    internal static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);
}
