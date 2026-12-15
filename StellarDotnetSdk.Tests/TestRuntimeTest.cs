using System;
using System.Globalization;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace StellarDotnetSdk.Tests;

/// <summary>
///     Checks that a CI step which pins the runtime through roll-forward really ran the tests on it.
/// </summary>
[TestClass]
public class TestRuntimeTest
{
    /// <summary>
    ///     The step that runs the net10.0 build on .NET 11 sets <c>EXPECTED_RUNTIME_MAJOR</c>. Asserting it here, in
    ///     the test process itself, catches every way that step could run on another runtime: .NET 11 missing from the
    ///     runner (roll-forward stays on 10), a newer major on the runner (LatestMajor takes it), or
    ///     <c>DOTNET_ROLL_FORWARD</c> not reaching the test host. Without the variable, as on every local run and
    ///     every other step, the test is inconclusive.
    /// </summary>
    [TestMethod]
    public void Runtime_IsTheMajorTheStepExpects()
    {
        var expected = Environment.GetEnvironmentVariable("EXPECTED_RUNTIME_MAJOR");
        if (string.IsNullOrEmpty(expected))
        {
            Assert.Inconclusive("Only a CI step that pins the runtime sets EXPECTED_RUNTIME_MAJOR.");
        }

        Assert.AreEqual(int.Parse(expected, CultureInfo.InvariantCulture), Environment.Version.Major,
            $"The step expected .NET {expected} but the tests ran on .NET {Environment.Version}.");
    }
}
