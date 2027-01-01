using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Management;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;
using Microsoft.Win32;

namespace OfbridgeLab.WinMedic.Engine
{
    /// <summary>
    /// Anti-veille (1.2.0) : le système ET l'écran restent allumés pendant une opération. Sans cela, la veille suspend
    /// CHKDSK / DISM / SFC jusqu'au réveil. L'état est propre au fil : KeepAwake et AllowSleep sur le fil de l'opération.
    /// </summary>
    public static class PowerState
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        static extern uint SetThreadExecutionState(uint esFlags);

        const uint EsContinuous = 0x80000000, EsSystemRequired = 0x00000001, EsDisplayRequired = 0x00000002;

        public static void KeepAwake() { SetThreadExecutionState(EsContinuous | EsSystemRequired | EsDisplayRequired); }
        public static void AllowSleep() { SetThreadExecutionState(EsContinuous); }
    }

    /// <summary>Windows démarré (celui qui est réparé) : lecteur, dossier système, édition et build.</summary>
    public sealed class WindowsTarget
    {
        public string SystemDrive;
        public string SystemRoot;
        public string System32 { get { return Path.Combine(SystemRoot, "System32"); } }
        public string CbsLog { get { return Path.Combine(SystemRoot, @"Logs\CBS\CBS.log"); } }

        /// <summary>1.3.0 : $env:SystemDrive / $env:SystemRoot au lieu de C: et C:\Windows écrits en dur.</summary>
        public static WindowsTarget Current()
        {
            var drive = Environment.GetEnvironmentVariable("SystemDrive");
            if (string.IsNullOrEmpty(drive)) drive = "C:";
            var root = Environment.GetEnvironmentVariable("SystemRoot");
            if (string.IsNullOrEmpty(root)) root = drive + "\\Windows";
            return new WindowsTarget { SystemDrive = drive, SystemRoot = root };
        }

        /// <summary>Édition (EditionID) et build (CurrentBuildNumber) du Windows installé. Valeurs vides / 0 si illisibles.</summary>
        public static void ReadEdition(out string edition, out int build)
        {
            edition = ""; build = 0;
            try
            {
                using (var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (var k = hklm.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    if (k == null) return;
                    edition = Convert.ToString(k.GetValue("EditionID")) ?? "";
                    int.TryParse(Convert.ToString(k.GetValue("CurrentBuildNumber")), out build);
                }
            }
            catch { }
        }
    }

    /// <summary>Image contenue dans une source install.wim / install.esd.</summary>
    public sealed class ImageInfo
    {
        public int Index;
        public string Name;
        public string EditionId;
        public int Build;
    }

    /// <summary>
    /// Montage d'une ISO et lecture de ses éditions. Mêmes cmdlets que la 1.3.0 (Mount-DiskImage, Get-Volume, Get-WindowsImage,
    /// Dismount-DiskImage), appelées par Windows PowerShell : sorties indépendantes de la langue (lettre seule, JSON).
    /// </summary>
    public static class IsoSource
    {
        internal static string Quote(string s) { return "'" + s.Replace("'", "''") + "'"; }

        internal static string RunPowerShell(string script, out int exitCode, out string error)
        {
            var encoded = Convert.ToBase64String(Encoding.Unicode.GetBytes("$ErrorActionPreference='Stop'; $ProgressPreference='SilentlyContinue'; " + script));
            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = "-NoProfile -NonInteractive -ExecutionPolicy Bypass -EncodedCommand " + encoded,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            using (var p = Process.Start(psi))
            {
                var errTask = p.StandardError.ReadToEndAsync();
                var outText = p.StandardOutput.ReadToEnd();
                p.WaitForExit();
                exitCode = p.ExitCode;
                error = errTask.Result.Trim();
                return outText.Trim();
            }
        }

        internal const string Utf8Out = "[Console]::OutputEncoding=[Text.Encoding]::UTF8; ";

        /// <summary>Monte l'ISO et renvoie la lettre du volume. Lève une exception si le montage échoue.</summary>
        public static string Mount(string isoPath)
        {
            int code; string err;
            var outText = RunPowerShell(Utf8Out + "$d = Mount-DiskImage -ImagePath " + Quote(isoPath) + " -PassThru; ($d | Get-Volume).DriveLetter", out code, out err);
            var letter = outText.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length == 1 && char.IsLetter(l[0]));
            if (code != 0 || letter == null) throw new InvalidOperationException(string.IsNullOrEmpty(err) ? "lettre de lecteur introuvable après montage." : FirstLine(err));
            return letter;
        }

        public static void Dismount(string isoPath)
        {
            try { int code; string err; RunPowerShell("Dismount-DiskImage -ImagePath " + Quote(isoPath) + " | Out-Null", out code, out err); } catch { }
        }

        [DataContract]
        sealed class ImageDto
        {
            #pragma warning disable 0649
            [DataMember] public int ImageIndex;
            [DataMember] public string ImageName;
            [DataMember] public string EditionId;
            [DataMember] public long Build;
            #pragma warning restore 0649
        }

        /// <summary>Images de la source (index, nom, édition, build). Lève une exception si la lecture échoue.</summary>
        public static List<ImageInfo> ReadImages(string sourcePath)
        {
            int code; string err;
            var script = Utf8Out + "$p = " + Quote(sourcePath) + "; @(Get-WindowsImage -ImagePath $p | ForEach-Object { Get-WindowsImage -ImagePath $p -Index $_.ImageIndex -ErrorAction SilentlyContinue } | Where-Object { $_ } | ForEach-Object { [pscustomobject]@{ ImageIndex = [int]$_.ImageIndex; ImageName = [string]$_.ImageName; EditionId = [string]$_.EditionId; Build = [long]$_.Build } }) | ConvertTo-Json -Compress";
            var json = RunPowerShell(script, out code, out err);
            if (code != 0) throw new InvalidOperationException(string.IsNullOrEmpty(err) ? "code " + code : FirstLine(err));
            if (string.IsNullOrEmpty(json)) return new List<ImageInfo>();
            if (!json.StartsWith("[")) json = "[" + json + "]";
            using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(json)))
            {
                var items = (ImageDto[])new DataContractJsonSerializer(typeof(ImageDto[])).ReadObject(ms);
                return items.Select(i => new ImageInfo { Index = i.ImageIndex, Name = i.ImageName, EditionId = i.EditionId, Build = (int)i.Build }).ToList();
            }
        }

        internal static string FirstLine(string s) { var l = s.Replace("\r", "").Split('\n').FirstOrDefault(x => x.Trim().Length > 0); return l == null ? s : l.Trim(); }
    }

    /// <summary>Informations du poste affichées en en-tête (Windows démarré, build, durée depuis le démarrage).</summary>
    public sealed class SystemSummary
    {
        public string Caption;
        public string Build;
        public TimeSpan? Uptime;

        public static SystemSummary Read()
        {
            var s = new SystemSummary();
            try
            {
                using (var q = new ManagementObjectSearcher("SELECT Caption, BuildNumber, LastBootUpTime FROM Win32_OperatingSystem"))
                foreach (ManagementObject o in q.Get())
                {
                    s.Caption = Convert.ToString(o["Caption"]);
                    s.Build = Convert.ToString(o["BuildNumber"]);
                    var boot = Convert.ToString(o["LastBootUpTime"]);
                    if (!string.IsNullOrEmpty(boot)) s.Uptime = DateTime.Now - ManagementDateTimeConverter.ToDateTime(boot);
                }
            }
            catch { }
            return s;
        }
    }

    /// <summary>Connexion Internet (1.2.0) : un ping réussi vers 8.8.8.8 ou 1.1.1.1 (1,5 s chacun) suffit.</summary>
    public static class Connectivity
    {
        public static bool IsOnline()
        {
            try
            {
                using (var ping = new Ping())
                    foreach (var h in new[] { "8.8.8.8", "1.1.1.1" })
                    {
                        try { if (ping.Send(h, 1500).Status == IPStatus.Success) return true; } catch { }
                    }
            }
            catch { }
            return false;
        }
    }
}
