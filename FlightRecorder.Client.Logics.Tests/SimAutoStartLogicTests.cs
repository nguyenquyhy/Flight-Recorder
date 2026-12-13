using FlightRecorder.Client.Logics;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace FlightRecorder.Client.Logics.Tests;

[TestClass]
public class SimAutoStartLogicTests
{
    private const string Exe = @"D:\Some Folder é\FlightRecorder.Client.exe";

    private string folder = "";
    private string File_ => Path.Combine(folder, "exe.xml");

    [TestInitialize]
    public void Setup() => folder = Directory.CreateTempSubdirectory("fr-autostart-").FullName;

    [TestCleanup]
    public void Cleanup() => Directory.Delete(folder, true);

    [TestMethod]
    public void AddsAndRemovesOnlyItsOwnEntry()
    {
        File.WriteAllText(File_, """
            <?xml version="1.0" encoding="windows-1252"?>
            <SimBase.Document Type="Launch" version="1,0">
              <Disabled>False</Disabled>
              <Launch.Addon><Name>Other</Name><Path>C:\other.exe</Path></Launch.Addon>
            </SimBase.Document>
            """, Encoding.ASCII);
        var logic = new SimAutoStartLogic([folder], Exe);

        Assert.IsFalse(logic.IsEnabled());
        logic.SetEnabled(true);
        logic.SetEnabled(true);

        Assert.IsTrue(logic.IsEnabled());
        Assert.AreEqual(2, System.Linq.Enumerable.Count(XDocument.Load(File_).Root!.Elements("Launch.Addon")));
        Assert.IsTrue(File.Exists(File_ + ".flightrecorder-backup"));

        logic.SetEnabled(false);

        Assert.IsFalse(logic.IsEnabled());
        var names = XDocument.Load(File_).Root!.Elements("Launch.Addon");
        Assert.AreEqual("Other", System.Linq.Enumerable.Single(names).Element("Name")!.Value);
    }

    [TestMethod]
    public void CreatesTheFileWhenTheSimHasNone()
    {
        var logic = new SimAutoStartLogic([folder], Exe);

        logic.SetEnabled(true);

        Assert.IsTrue(logic.IsEnabled());
    }

    [TestMethod]
    public void LeavesAnUnreadableFileAlone()
    {
        File.WriteAllText(File_, "<not xml");
        var logic = new SimAutoStartLogic([folder], Exe);

        Assert.ThrowsException<XmlException>(() => logic.SetEnabled(true));
        Assert.AreEqual("<not xml", File.ReadAllText(File_));
        Assert.IsFalse(logic.IsEnabled());
    }
}
