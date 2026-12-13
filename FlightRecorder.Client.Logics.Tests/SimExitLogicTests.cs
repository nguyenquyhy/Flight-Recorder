using FlightRecorder.Client.Logics;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace FlightRecorder.Client.Logics.Tests;

[TestClass]
public class SimExitLogicTests
{
    [TestMethod]
    public void ReportsExitOnlyAfterTheSimulatorWasRunning()
    {
        var running = false;
        var logic = new SimExitLogic(() => running);

        // Flight Recorder opened without the simulator stays open.
        Assert.IsFalse(logic.HasExited());

        running = true;
        Assert.IsFalse(logic.HasExited());

        running = false;
        Assert.IsTrue(logic.HasExited());
    }
}
