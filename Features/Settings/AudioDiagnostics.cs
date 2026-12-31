using System.Management;
using System.ServiceProcess;
using Microsoft.Win32;

namespace HonorMagicBookHelper;

internal enum AudioStackStatus
{
    Supported,
    HardwareMissing,
    ComponentMissing,
    ServiceUnavailable,
    InterfaceUnsupported,
    Unadapted
}

internal readonly record struct AudioStackEvidence(
    string Name,
    bool IsAdapted,
    bool HasHardwareOrPnp,
    bool HasComponent,
    bool HasRegistryHint,
    bool ServiceInstalled,
    bool ServiceRunning,
    bool LiveInterfaceSupported,
    bool LiveProbeTimedOut);

internal readonly record struct AudioStackDiagnosis(
    string Name,
    AudioStackStatus Status,
    string Detail);

/// <summary>
/// Strictly offline, read-only diagnostic classifier for common Honor audio stacks
/// (Awinic, Histen, Nahimic, DTS, ForteMedia, Senary, Elevoc). Never infers an active
/// effect from a single registry key, never touches the network, and never emits personal
/// audio endpoint names or full device instance paths.
/// </summary>
internal static class AudioDiagnostics
{
    internal static readonly string[] StackNames =
        ["Awinic", "Histen", "Nahimic", "DTS", "ForteMedia", "Senary", "Elevoc"];

    internal static AudioStackDiagnosis Classify(AudioStackEvidence evidence)
    {
        var flags = FormatEvidenceFlags(evidence);

        if (evidence.LiveInterfaceSupported)
            return new AudioStackDiagnosis(
                evidence.Name,
                AudioStackStatus.Supported,
                $"live interface verified ({flags})");

        if (!evidence.HasHardwareOrPnp
            && !evidence.HasComponent
            && !evidence.HasRegistryHint
            && !evidence.ServiceInstalled)
            return new AudioStackDiagnosis(
                evidence.Name,
                AudioStackStatus.HardwareMissing,
                "not present");

        if (evidence.LiveProbeTimedOut || (evidence.ServiceInstalled && !evidence.ServiceRunning))
            return new AudioStackDiagnosis(
                evidence.Name,
                AudioStackStatus.ServiceUnavailable,
                evidence.LiveProbeTimedOut
                    ? $"service/RPC probe timed out ({flags})"
                    : $"service installed but not running ({flags})");

        if (!evidence.IsAdapted)
            return new AudioStackDiagnosis(
                evidence.Name,
                AudioStackStatus.Unadapted,
                $"detected locally, no control backend adapted ({flags})");

        if ((evidence.HasHardwareOrPnp && !evidence.HasComponent && !evidence.ServiceInstalled)
            || (evidence.HasRegistryHint && !evidence.HasHardwareOrPnp && !evidence.HasComponent && !evidence.ServiceInstalled))
            return new AudioStackDiagnosis(
                evidence.Name,
                AudioStackStatus.ComponentMissing,
                evidence.HasHardwareOrPnp
                    ? $"hardware/PnP detected without APO/service component ({flags})"
                    : $"registry hint only, component/service missing ({flags})");

        return new AudioStackDiagnosis(
            evidence.Name,
            AudioStackStatus.InterfaceUnsupported,
            $"component present but control interface unsupported ({flags})");
    }

    internal static AudioStackDiagnosis ClassifyRegistrySpeaker(
        SpeakerSelfTestProbe? probe, SpeakerBackendKind backend, string name,
        bool hardware, bool component, bool registry, bool timedOut)
    {
        // A readable preset may be left behind by an uninstalled APO.
        var selected = probe?.Backend == backend
            || (backend == SpeakerBackendKind.Awinic && registry && probe?.Backend == SpeakerBackendKind.HonorHisten);
        var evidence = new AudioStackEvidence(name, true, hardware, component, registry || selected,
            false, false, false, timedOut && (registry || component || selected));
        if (!timedOut && selected && probe?.RegistryValueValid == true && component)
            return new AudioStackDiagnosis(name, AudioStackStatus.Supported,
                $"registry control and installed component ({FormatEvidenceFlags(evidence)})");
        return Classify(evidence);
    }

    internal static IReadOnlyList<AudioStackDiagnosis> Collect(
        SpeakerSelfTestProbe? speakerProbe,
        bool speakerTimedOut,
        MicrophoneBackendKind micBackend,
        bool micTimedOut,
        CallNoiseReductionBackendKind callNoiseBackend,
        bool callNoiseTimedOut)
    {
        var mediaTexts = QueryClassTexts("MEDIA");
        var componentTexts = QueryClassTexts("AudioProcessingObject", "SoftwareComponent");
        var dtsService = QueryServiceState("DtsApo4Service");
        var fmService = QueryServiceState("FMAPOService");
        var nahimicReg = RegistryKeyExists(@"SOFTWARE\Nahimic\NahimicAPO4\A-Volute.Nahimic\NahimicSettings\Applications\Default");
        var forteReg = RegistryKeyExists(@"SOFTWARE\Fortemedia");
        var histenReg = RegistryKeyExists(@"SOFTWARE\Huawei\Histen") || RegistryKeyExists(@"SOFTWARE\HONOR\Histen");

        var results = new List<AudioStackDiagnosis>(StackNames.Length)
        {
            ClassifyRegistrySpeaker(speakerProbe, SpeakerBackendKind.Awinic, "Awinic",
                ContainsStack(mediaTexts, "Awinic"), ContainsStack(componentTexts, "Awinic"),
                RegistryKeyExists(@"SOFTWARE\AwinicAPO\mode"), speakerTimedOut),
            ClassifyRegistrySpeaker(speakerProbe, SpeakerBackendKind.HonorHisten, "Histen",
                ContainsStack(mediaTexts, "Histen") || ContainsStack(mediaTexts, "HonorAPO"),
                ContainsStack(componentTexts, "Histen") || ContainsStack(componentTexts, "HonorAPO"),
                histenReg || RegistryKeyExists(@"SOFTWARE\HonorAPO"), speakerTimedOut),
            ClassifyRegistrySpeaker(speakerProbe, SpeakerBackendKind.Nahimic, "Nahimic",
                ContainsStack(mediaTexts, "Nahimic") || ContainsStack(mediaTexts, "A-Volute"),
                ContainsStack(componentTexts, "Nahimic") || ContainsStack(componentTexts, "A-Volute"),
                nahimicReg, speakerTimedOut),
            Classify(new AudioStackEvidence(
                "DTS",
                IsAdapted: true,
                HasHardwareOrPnp: ContainsStack(mediaTexts, "DTS"),
                HasComponent: ContainsStack(componentTexts, "DTS"),
                HasRegistryHint: false,
                ServiceInstalled: dtsService.Installed,
                ServiceRunning: dtsService.Running,
                LiveInterfaceSupported: speakerProbe?.Backend == SpeakerBackendKind.DtsXUltra,
                LiveProbeTimedOut: speakerTimedOut && dtsService.Installed)),
            Classify(new AudioStackEvidence(
                "ForteMedia",
                IsAdapted: true,
                HasHardwareOrPnp: ContainsStack(mediaTexts, "ForteMedia"),
                HasComponent: ContainsStack(componentTexts, "ForteMedia"),
                HasRegistryHint: forteReg,
                ServiceInstalled: fmService.Installed,
                ServiceRunning: fmService.Running,
                LiveInterfaceSupported: micBackend == MicrophoneBackendKind.ForteMediaRpc,
                LiveProbeTimedOut: micTimedOut && (fmService.Installed || forteReg))),
            Classify(new AudioStackEvidence(
                "Senary",
                IsAdapted: true,
                HasHardwareOrPnp: ContainsStack(mediaTexts, "Senary") || ContainsStack(mediaTexts, "Conexant"),
                HasComponent: ContainsStack(componentTexts, "Senary") || ContainsStack(componentTexts, "Conexant"),
                HasRegistryHint: false,
                ServiceInstalled: false,
                ServiceRunning: false,
                LiveInterfaceSupported: micBackend is MicrophoneBackendKind.SenaryPropertyStore
                    or MicrophoneBackendKind.SenaryElevocRpc
                    || callNoiseBackend == CallNoiseReductionBackendKind.SenaryElevocRpc,
                LiveProbeTimedOut: micTimedOut || callNoiseTimedOut)),
            Classify(new AudioStackEvidence(
                "Elevoc",
                IsAdapted: true,
                HasHardwareOrPnp: ContainsStack(mediaTexts, "Elevoc"),
                HasComponent: ContainsStack(componentTexts, "Elevoc"),
                HasRegistryHint: false,
                ServiceInstalled: false,
                ServiceRunning: false,
                LiveInterfaceSupported: micBackend == MicrophoneBackendKind.SenaryElevocRpc
                    || callNoiseBackend == CallNoiseReductionBackendKind.SenaryElevocRpc,
                LiveProbeTimedOut: (micTimedOut || callNoiseTimedOut) && ContainsStack(componentTexts, "Elevoc")))
        };

        return results;
    }

    private static string FormatEvidenceFlags(AudioStackEvidence e)
    {
        var items = new List<string>(4);
        if (e.HasHardwareOrPnp) items.Add("pnp");
        if (e.HasComponent) items.Add("component");
        if (e.HasRegistryHint) items.Add("reg");
        if (e.ServiceInstalled) items.Add(e.ServiceRunning ? "svc=running" : "svc=stopped");
        return items.Count > 0 ? string.Join(',', items) : "none";
    }

    private static bool ContainsStack(IReadOnlyList<string> texts, string token)
    {
        foreach (var text in texts)
        {
            if (string.IsNullOrWhiteSpace(text))
                continue;
            if (token.Equals("DTS", StringComparison.OrdinalIgnoreCase))
            {
                if (System.Text.RegularExpressions.Regex.IsMatch(text, @"\bDTS\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                    return true;
            }
            else if (text.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }
        return false;
    }

    private static List<string> QueryClassTexts(params string[] pnpClasses)
    {
        var values = new List<string>();
        var filter = string.Join(" OR ", pnpClasses.Select(cls => $"PNPClass='{cls}'"));
        using var searcher = new ManagementObjectSearcher($"SELECT Name, Manufacturer FROM Win32_PnPEntity WHERE {filter}");
        searcher.Scope.Options.Timeout = TimeSpan.FromSeconds(4);
        searcher.Options.Timeout = TimeSpan.FromSeconds(4);
        using var results = searcher.Get();
        foreach (ManagementBaseObject item in results)
        {
            using (item)
            {
                if (item["Name"]?.ToString() is { Length: > 0 } name)
                    values.Add(name);
                if (item["Manufacturer"]?.ToString() is { Length: > 0 } maker)
                    values.Add(maker);
            }
        }
        return values;
    }

    private static (bool Installed, bool Running) QueryServiceState(string serviceName)
    {
        try
        {
            using var service = new ServiceController(serviceName);
            return (true, service.Status == ServiceControllerStatus.Running);
        }
        catch (InvalidOperationException error) when (error.InnerException is System.ComponentModel.Win32Exception { NativeErrorCode: 1060 })
        {
            return (false, false);
        }
    }

    private static bool RegistryKeyExists(string subKeyPath)
    {
        using var key = Registry.LocalMachine.OpenSubKey(subKeyPath);
        return key is not null;
    }
}
