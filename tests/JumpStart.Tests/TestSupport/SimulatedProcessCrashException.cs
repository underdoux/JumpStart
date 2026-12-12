using System;

namespace JumpStart.Tests.TestSupport;

/// <summary>Simulates an abrupt process death inside a journaled operation for recovery tests.</summary>
public sealed class SimulatedProcessCrashException : Exception
{
    public SimulatedProcessCrashException()
        : base("Simulated process crash.")
    {
    }
}
