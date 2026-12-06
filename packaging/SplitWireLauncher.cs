using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

[assembly: AssemblyTitle("AkisLink")]
[assembly: AssemblyDescription("AkisLink phone-to-PC connection client")]
[assembly: AssemblyCompany("AkisLink")]
[assembly: AssemblyProduct("AkisLink")]
[assembly: AssemblyVersion("2.0.0.13")]
[assembly: AssemblyFileVersion("2.0.0.13")]
[assembly: AssemblyInformationalVersion("2.0.0-preview.2")]

internal sealed class PayloadManifest {
    public string version { get; set; }
    public Dictionary<string, string> files { get; set; }
}
internal static class Program {
    private const string Version = "2.0.0-preview.2";
    private static readonly JavaScriptSerializer Json = new JavaScriptSerializer();
    private static string ReportPath;
    private static bool Smoke;
    private static string GetHash(Stream stream) {
        using (var hash = SHA256.Create()) return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
    }
    private static string FileHash(string path) { using (var file = File.OpenRead(path)) return GetHash(file); }
    private static string Under(string root, string relative) {
        string full = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
        string prefix = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Invalid package path.");
        return full;
    }
    private static bool Valid(string directory, PayloadManifest manifest) {
        foreach (var file in manifest.files) {
            string path = Under(directory, file.Key);
            if (!File.Exists(path) || FileHash(path) != file.Value) return false;
        }
        return true;
    }
    private static string Prepare() {
        string parent = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AkisLink", "Releases");
        Directory.CreateDirectory(parent);
        string destination = Under(parent, Version);
        using (var extractionLock = new Mutex(false, @"Local\AkisLinkReleaseExtraction")) {
            bool acquired;
            try { acquired = extractionLock.WaitOne(TimeSpan.FromSeconds(30)); }
            catch (AbandonedMutexException) { acquired = true; }
            if (!acquired) throw new IOException("Another AkisLink launch is preparing its files. Try again shortly.");
            try {
                using (var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream("AkisLink.Payload"))
                using (var archive = new ZipArchive(resource, ZipArchiveMode.Read)) {
                    var manifestEntry = archive.GetEntry("manifest.json");
                    if (manifestEntry == null) throw new InvalidDataException("Package manifest missing.");
                    PayloadManifest manifest;
                    using (var reader = new StreamReader(manifestEntry.Open())) manifest = Json.Deserialize<PayloadManifest>(reader.ReadToEnd());
                    if (manifest.version != Version || manifest.files == null || manifest.files.Count == 0) throw new InvalidDataException("Package manifest invalid.");
                    if (Directory.Exists(destination) && Valid(destination, manifest)) return destination;
                    string staging = Under(parent, Version + ".staging-" + Guid.NewGuid().ToString("N"));
                    Directory.CreateDirectory(staging);
                    foreach (var entry in archive.Entries) {
                        if (entry.FullName.EndsWith("/")) continue;
                        string path = Under(staging, entry.FullName);
                        Directory.CreateDirectory(Path.GetDirectoryName(path));
                        using (var input = entry.Open()) using (var output = File.Create(path)) input.CopyTo(output);
                    }
                    if (!Valid(staging, manifest)) throw new InvalidDataException("Extracted files failed verification.");
                    // Preserve damaged/older files rather than delete user data.
                    if (Directory.Exists(destination)) Directory.Move(destination, Under(parent, Version + ".previous-" + Guid.NewGuid().ToString("N")));
                    Directory.Move(staging, destination);
                    return destination;
                }
            } finally { extractionLock.ReleaseMutex(); }
        }
    }
    private static void Report(string phase, string message, string path) {
        if (ReportPath == null) return;
        var result = new Dictionary<string, object> { { "version", Version }, { "phase", phase }, { "message", message }, { "packagePath", path } };
        File.WriteAllText(ReportPath, Json.Serialize(result));
    }
    [STAThread]
    private static int Main(string[] args) {
        bool verify = false;
        for (int index = 0; index < args.Length; index++) {
            if (args[index] == "--verify-only") verify = true;
            else if (args[index] == "--smoke-test") Smoke = true;
            else if (args[index] == "--report" && index + 1 < args.Length) ReportPath = Path.GetFullPath(args[++index]);
            else return 2;
        }
        try {
            string path = Prepare();
            if (verify) { Report("VERIFIED", "Embedded files extracted and SHA-256 verified; no routing changes.", path); return 0; }
            using (var uiLock = new Mutex(false, @"Local\AkisLinkReleaseUi")) {
                bool acquired = false;
                if (!Smoke) {
                    try { acquired = uiLock.WaitOne(0); } catch (AbandonedMutexException) { acquired = true; }
                    if (!acquired) {
                        using (var show = EventWaitHandle.OpenExisting(@"Local\AkisLinkShowWindow")) show.Set();
                        return 0;
                    }
                }
                try {
                    string powershell = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), @"WindowsPowerShell\v1.0\powershell.exe");
                    var start = new ProcessStartInfo(powershell) {
                        Arguments = "-NoProfile -ExecutionPolicy Bypass -STA -WindowStyle Hidden -File \"" + Path.Combine(path, "windows", "SplitWire.ps1") + "\"" + (Smoke ? " -SmokeTest" : ""),
                        WorkingDirectory = path, UseShellExecute = false, CreateNoWindow = true,
                        RedirectStandardOutput = true, RedirectStandardError = true
                    };
                    using (var child = Process.Start(start)) {
                        string error = "";
                        child.OutputDataReceived += delegate { };
                        child.ErrorDataReceived += delegate(object sender, DataReceivedEventArgs line) { if (line.Data != null && error.Length < 4000) error += line.Data + Environment.NewLine; };
                        child.BeginOutputReadLine(); child.BeginErrorReadLine(); child.WaitForExit();
                        if (child.ExitCode != 0) throw new InvalidOperationException("Desktop UI failed: " + error);
                    }
                    Report(Smoke ? "UI_PASSED" : "CLOSED", "Desktop process completed successfully.", path);
                    return 0;
                } finally { if (acquired) uiLock.ReleaseMutex(); }
            }
        } catch (Exception failure) {
            Report("FAILED", failure.Message, null);
            if (ReportPath == null) MessageBox.Show("AkisLink could not start / AkisLink başlatılamadı\n\n" + failure.Message, "AkisLink", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }
}
