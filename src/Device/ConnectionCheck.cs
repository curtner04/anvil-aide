using System;
using System.Collections.Generic;
using AnvilAide.Core;
using AnvilAide.Vision;

namespace AnvilAide.Device
{
    /// <summary>The result of a read-only connection check: what was found and whether one screenshot could be taken.</summary>
    public sealed class ConnectionReport
    {
        public bool Ok;
        /// <summary>One-line outcome for the UI, with the fix when something is wrong.</summary>
        public string Message = "";

        public bool BlueStacksFound;
        public bool AdbEnabled;
        public bool InstanceRunning;
        public string InstanceId = "";
        public string InstanceName = "";
        public int Port;
        public string AdbPath = "";

        /// <summary>Size and method of the screenshot as the device returned it.</summary>
        public int RawWidth, RawHeight;
        public string CaptureMethod = "";
        public long CaptureMs;
        /// <summary>True when the screenshot was portrait 9:16 and was scaled to the 1080x1920 reference.</summary>
        public bool Normalised;
        public Frame Frame;

        /// <summary>Instances found in bluestacks.conf (for the instance picker).</summary>
        public readonly List<BlueStacksInstanceInfo> Instances = new List<BlueStacksInstanceInfo>();
        public readonly List<string> Notes = new List<string>();
    }

    /// <summary>
    /// Discovers the BlueStacks instance and takes ONE screenshot. Strictly read-only: the device connection
    /// it creates refuses taps, swipes, key presses and any non-observation shell command.
    /// </summary>
    public static class ConnectionCheck
    {
        public static ConnectionReport Run(Settings settings)
        {
            var report = new ConnectionReport();
            try
            {
                BlueStacksConfig config = BlueStacksConfig.Load();
                report.BlueStacksFound = config.Found;
                report.AdbEnabled = config.AdbEnabled;
                report.Instances.AddRange(config.Instances);

                // adb: the user's override, else BlueStacks' own.
                string adb = !string.IsNullOrEmpty(settings.AdbPath) && System.IO.File.Exists(settings.AdbPath) ? settings.AdbPath : BlueStacksConfig.FindAdb();
                if (adb == null) return Fail(report, "BlueStacks' adb (HD-Adb.exe) was not found. Install BlueStacks 5, or set the adb path in settings.");
                report.AdbPath = adb;

                BlueStacksInstanceInfo instance = Choose(config, settings.InstanceId, report);
                if (instance == null && settings.PortOverride == 0)
                    return Fail(report, config.Found
                        ? "Choose the BlueStacks instance that runs Forge Master (" + config.Instances.Count + " found)."
                        : "BlueStacks' configuration was not found at " + config.Path + ". Is BlueStacks 5 installed?");

                if (instance != null)
                {
                    report.InstanceId = instance.Id;
                    report.InstanceName = instance.Label;
                    report.InstanceRunning = BlueStacksInstance.IsRunning(instance);
                }
                int port = settings.PortOverride > 0 ? settings.PortOverride : instance.AdbPort;
                if (settings.PortOverride > 0 && config.PortBelongsToAnotherInstance(settings.InstanceId, settings.PortOverride))
                    return Fail(report, "The ADB port override " + settings.PortOverride + " belongs to another BlueStacks instance. Anvil Aide only talks to the instance chosen in Settings: set the override to 0 or to this instance's own port.");
                if (port == 0) return Fail(report, "No ADB port is known for " + report.InstanceName + ". Set a port override in settings.");
                report.Port = port;
                if (!config.AdbEnabled && config.Found) report.Notes.Add("bluestacks.conf says ADB is off: enable Settings > Advanced > Android Debug Bridge in BlueStacks.");

                var client = new AdbClient(adb, port, settings.AdbServerPort);
                AdbConnectResult connect = client.EnsureConnected();
                if (!connect.Connected)
                {
                    string hint = instance != null && !report.InstanceRunning
                        ? report.InstanceName + " does not appear to be running. Start it in BlueStacks first."
                        : connect.Failure;
                    return Fail(report, hint);
                }

                var device = new AdbDevice(client);   // read-only
                report.Frame = device.Capture();
                CaptureInfo info = device.LastCapture;
                report.RawWidth = info.RawWidth; report.RawHeight = info.RawHeight;
                report.CaptureMethod = info.Method; report.CaptureMs = info.Milliseconds;
                report.Normalised = info.Normalised;

                if (!info.Normalised)
                {
                    report.Notes.Add("The screen is " + info.RawWidth + "x" + info.RawHeight + ", not a portrait 9:16 frame. " +
                        (info.RawWidth > info.RawHeight ? "That is the BlueStacks launcher or Google Play, not the game." : "Change the instance resolution to a portrait 9:16 size."));
                    report.Ok = false;
                    report.Message = "Connected, but the screen is not the game's portrait view.";
                    return report;
                }
                report.Ok = true;
                report.Message = "Connected to " + report.InstanceName + " on port " + port + ".";
                return report;
            }
            catch (DeviceException ex) { return Fail(report, ex.Message); }
            catch (Exception ex)
            {
                Log.Error("Connection check failed", ex);
                return Fail(report, ex.Message);
            }
        }

        static ConnectionReport Fail(ConnectionReport report, string message)
        {
            report.Ok = false;
            report.Message = message;
            return report;
        }

        /// <summary>Picks the instance to use: the saved id, else the only "Forge" instance, else the only instance.</summary>
        public static BlueStacksInstanceInfo Choose(BlueStacksConfig config, string savedId, ConnectionReport report)
        {
            BlueStacksInstanceInfo chosen = config.Find(savedId);
            if (chosen != null) return chosen;
            var forge = config.Instances.FindAll(i => i.DisplayName.IndexOf("forge", StringComparison.OrdinalIgnoreCase) >= 0);
            if (forge.Count == 1) { report.Notes.Add("Picked " + forge[0].Label + " because it is the only instance named like Forge Master."); return forge[0]; }
            if (config.Instances.Count == 1) return config.Instances[0];
            return null;
        }
    }
}
