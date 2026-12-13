using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace FlightRecorder.Client.Logics;

/// <summary>
/// Makes the simulator start Flight Recorder, through the exe.xml file of its configuration folder.
/// Other programs have their own entries there: only the one of Flight Recorder is changed.
/// </summary>
public class SimAutoStartLogic(IReadOnlyList<string> simFolders, string exePath)
{
    public const string Arguments = "--minimized";
    private const string FileName = "exe.xml";
    private const string AddonName = "Flight Recorder";

    static SimAutoStartLogic()
    {
        // The simulator writes exe.xml in Windows-1252.
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    /// <summary>The configuration folders of the simulators installed for this user.</summary>
    public static List<string> FindSimFolders()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        return new[]
            {
                Path.Combine(local, "Packages", "Microsoft.Limitless_8wekyb3d8bbwe", "LocalCache"), // 2024, Store
                Path.Combine(roaming, "Microsoft Flight Simulator 2024"), // 2024, Steam
                Path.Combine(local, "Packages", "Microsoft.FlightSimulator_8wekyb3d8bbwe", "LocalCache"), // 2020, Store
                Path.Combine(roaming, "Microsoft Flight Simulator"), // 2020, Steam
            }
            // UserCfg.opt tells a real installation from a folder an add-on left behind.
            .Where(o => File.Exists(Path.Combine(o, "UserCfg.opt")))
            .ToList();
    }

    public bool IsAvailable => simFolders.Count > 0;

    public bool IsEnabled()
    {
        try
        {
            return simFolders.Any(folder =>
            {
                var path = Path.Combine(folder, FileName);
                return File.Exists(path) && FindEntries(XDocument.Load(path)).Any(o =>
                    string.Equals(o.Element("Path")?.Value, exePath, StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(o.Element("Disabled")?.Value, "True", StringComparison.OrdinalIgnoreCase));
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException)
        {
            return false;
        }
    }

    /// <exception cref="XmlException">An existing file cannot be read; it is left as it is.</exception>
    public void SetEnabled(bool enabled)
    {
        foreach (var folder in simFolders)
        {
            var path = Path.Combine(folder, FileName);
            var exists = File.Exists(path);
            if (!exists && !enabled) continue;

            var document = exists ? XDocument.Load(path) : CreateDocument();
            var root = document.Root ?? throw new XmlException($"{path} is empty.");

            FindEntries(document).ToList().ForEach(o => o.Remove());
            if (enabled)
            {
                root.Add(new XElement("Launch.Addon",
                    new XElement("Name", AddonName),
                    new XElement("Disabled", "False"),
                    new XElement("ManualLoad", "False"),
                    new XElement("Path", exePath),
                    new XElement("CommandLine", Arguments),
                    new XElement("NewConsole", "False")));
            }

            if (exists)
            {
                File.Copy(path, path + ".flightrecorder-backup", true);
            }

            var settings = new XmlWriterSettings { Indent = true, Encoding = Encoding.GetEncoding(1252) };
            using var writer = XmlWriter.Create(path, settings);
            document.Save(writer);
        }
    }

    // Also matches an entry added by hand, or for a copy of Flight Recorder in another folder.
    private static IEnumerable<XElement> FindEntries(XDocument document)
        => document.Root?.Elements("Launch.Addon").Where(o =>
            o.Element("Name")?.Value == AddonName
            || (o.Element("Path")?.Value ?? "").EndsWith("FlightRecorder.Client.exe", StringComparison.OrdinalIgnoreCase))
        ?? [];

    private static XDocument CreateDocument() => new(
        new XElement("SimBase.Document",
            new XAttribute("Type", "Launch"),
            new XAttribute("version", "1,0"),
            new XElement("Descr", "Launch"),
            new XElement("Filename", FileName),
            new XElement("Disabled", "False"),
            new XElement("Launch.ManualLoad", "False")));
}
