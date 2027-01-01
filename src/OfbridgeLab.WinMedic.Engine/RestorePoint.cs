using System;
using System.Globalization;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace OfbridgeLab.WinMedic.Engine
{
    /// <summary>État de la protection du système (points de restauration) pour le lecteur Windows.</summary>
    public sealed class RestoreStatus
    {
        /// <summary>Protection active sur le lecteur système (« à confirmer » : lu dans le registre SPP\Clients).</summary>
        public bool Enabled;
        /// <summary>Désactivée par une stratégie (DisableSR / DisableConfig) : WinMedic ne la force pas.</summary>
        public bool PolicyDisabled;
        /// <summary>Nombre de points existants (Get-ComputerRestorePoint).</summary>
        public int Count;
        /// <summary>Numéro de séquence du dernier point (0 si aucun).</summary>
        public long LastSequence;
        /// <summary>Date du dernier point, si elle a pu être lue.</summary>
        public DateTime? LastCreated;
    }

    /// <summary>
    /// Point de restauration Windows avant les réparations (0.1.1).
    /// Cmdlets Windows PowerShell : Get-ComputerRestorePoint, Enable-ComputerRestore, Checkpoint-Computer.
    /// Création vérifiée en comparant le dernier numéro de séquence avant et après (aucune lecture de message localisé).
    /// </summary>
    public static class RestorePoints
    {
        public const string RestoreType = "MODIFY_SETTINGS";

        public static string Description { get { return "WinMedic - avant réparation " + DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture); } }

        public static string CommandLine(string description)
        {
            return "Checkpoint-Computer -Description \"" + description + "\" -RestorePointType " + RestoreType;
        }

        [DataContract]
        sealed class StatusDto
        {
            #pragma warning disable 0649
            [DataMember] public bool Enabled;
            [DataMember] public bool Policy;
            [DataMember] public int Count;
            [DataMember] public long Last;
            [DataMember] public string Created;
            #pragma warning restore 0649
        }

        /// <summary>
        /// Lecture de l'état. La protection est lue dans HKLM\...\SPP\Clients (une entrée « (C%3A) » par volume protégé) :
        /// méthode répandue mais non documentée par Microsoft, « à confirmer » sur matériel réel.
        /// </summary>
        public static RestoreStatus ReadStatus(string systemDrive)
        {
            var letter = systemDrive.TrimEnd('\\', ':');
            var script = IsoSource.Utf8Out + @"
$v = (Get-ItemProperty 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion\SPP\Clients' -ErrorAction SilentlyContinue).'{09F7EDC5-294E-4180-AF6A-FB0E6A0E9513}'
$en = [bool](@($v) | Where-Object { $_ -match '\(" + letter + @"%3A\)' })
$p1 = (Get-ItemProperty 'HKLM:\SOFTWARE\Policies\Microsoft\Windows NT\SystemRestore' -ErrorAction SilentlyContinue)
$pol = [bool]($p1 -and ($p1.DisableSR -eq 1 -or $p1.DisableConfig -eq 1))
$pts = @(Get-ComputerRestorePoint -ErrorAction SilentlyContinue)
$last = $pts | Sort-Object SequenceNumber | Select-Object -Last 1
$created = ''
if ($last) { try { $created = ([Management.ManagementDateTimeConverter]::ToDateTime($last.CreationTime)).ToString('o') } catch {} }
[pscustomobject]@{ Enabled = $en; Policy = $pol; Count = $pts.Count; Last = [long]$(if ($last) { $last.SequenceNumber } else { 0 }); Created = $created } | ConvertTo-Json -Compress";
            int code; string err;
            var json = IsoSource.RunPowerShell(script, out code, out err);
            if (code != 0 || string.IsNullOrEmpty(json)) throw new InvalidOperationException(string.IsNullOrEmpty(err) ? "état de la protection du système illisible." : IsoSource.FirstLine(err));
            using (var ms = new MemoryStream(Encoding.UTF8.GetBytes(json)))
            {
                var d = (StatusDto)new DataContractJsonSerializer(typeof(StatusDto)).ReadObject(ms);
                DateTime created; DateTime? last = null;
                if (!string.IsNullOrEmpty(d.Created) && DateTime.TryParse(d.Created, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out created)) last = created;
                return new RestoreStatus { Enabled = d.Enabled, PolicyDisabled = d.Policy, Count = d.Count, LastSequence = d.Last, LastCreated = last };
            }
        }

        /// <summary>Active la protection du système sur le lecteur Windows. Lève une exception en cas d'échec.</summary>
        public static void Enable(string systemDrive)
        {
            int code; string err;
            IsoSource.RunPowerShell("Enable-ComputerRestore -Drive " + IsoSource.Quote(systemDrive.TrimEnd('\\') + "\\"), out code, out err);
            if (code != 0) throw new InvalidOperationException(string.IsNullOrEmpty(err) ? "code " + code : IsoSource.FirstLine(err));
        }

        /// <summary>Demande la création d'un point. Renvoie le message d'erreur de PowerShell, ou null.</summary>
        public static string Create(string description)
        {
            int code; string err;
            IsoSource.RunPowerShell("Checkpoint-Computer -Description " + IsoSource.Quote(description) + " -RestorePointType " + RestoreType, out code, out err);
            if (code != 0) return string.IsNullOrEmpty(err) ? "code " + code : IsoSource.FirstLine(err);
            return null;
        }
    }
}
