namespace HonorMagicBookHelper;

internal static partial class VerifyMain
{
    private static void VerifyAudioDiagnostics()
    {
        AssertEqual(AudioDiagnostics.StackNames.Length, 7, "all seven audio stacks are covered");
        foreach (var backend in new[] { SpeakerBackendKind.Awinic, SpeakerBackendKind.HonorHisten, SpeakerBackendKind.Nahimic })
        {
            var probe = new SpeakerSelfTestProbe(backend, AudioProfile.Music, "", RegistryValueValid: true);
            AudioStackDiagnosis Check(bool component, bool valid) => AudioDiagnostics.ClassifyRegistrySpeaker(
                probe with { RegistryValueValid = valid }, backend, backend.ToString(), false, component, true, false);
            AssertEqual(Check(false, true).Status, AudioStackStatus.ComponentMissing, "registry backend alone cannot prove support");
            AssertEqual(Check(true, false).Status, AudioStackStatus.InterfaceUnsupported, "invalid value does not confirm control");
            var confirmed = Check(true, true);
            Assert(confirmed.Status == AudioStackStatus.Supported && confirmed.Detail.Contains("registry control"),
                "registry plus component is distinct from live RPC");
        }

        AssertEqual(
            AudioDiagnostics.Classify(new AudioStackEvidence("Nahimic", true, false, false, false, false, false, false, false)).Status,
            AudioStackStatus.HardwareMissing, "absent evidence reports HardwareMissing");
        AssertEqual(
            AudioDiagnostics.Classify(new AudioStackEvidence("Nahimic", true, false, false, true, false, false, false, false)).Status,
            AudioStackStatus.ComponentMissing, "single orphan registry key never reports Supported");
        AssertEqual(
            AudioDiagnostics.Classify(new AudioStackEvidence("Senary", true, true, false, false, false, false, false, false)).Status,
            AudioStackStatus.ComponentMissing, "hardware without APO/service reports ComponentMissing");
        AssertEqual(
            AudioDiagnostics.Classify(new AudioStackEvidence("DTS", true, true, true, false, true, false, false, false)).Status,
            AudioStackStatus.ServiceUnavailable, "stopped service reports ServiceUnavailable");
        AssertEqual(
            AudioDiagnostics.Classify(new AudioStackEvidence("ForteMedia", true, false, true, true, true, true, false, true)).Status,
            AudioStackStatus.ServiceUnavailable, "timed-out probe reports ServiceUnavailable");
        AssertEqual(
            AudioDiagnostics.Classify(new AudioStackEvidence("Elevoc", true, false, true, false, false, false, false, false)).Status,
            AudioStackStatus.InterfaceUnsupported, "present component without working interface reports InterfaceUnsupported");
        AssertEqual(
            AudioDiagnostics.Classify(new AudioStackEvidence("Awinic", false, true, true, false, false, false, false, false)).Status,
            AudioStackStatus.Unadapted, "Awinic reports Unadapted even when installed");
        AssertEqual(
            AudioDiagnostics.Classify(new AudioStackEvidence("Histen", false, false, true, true, false, false, false, false)).Status,
            AudioStackStatus.Unadapted, "Histen reports Unadapted even when installed");
        AssertEqual(
            AudioDiagnostics.Classify(new AudioStackEvidence("DTS", true, true, true, false, true, true, true, false)).Status,
            AudioStackStatus.Supported, "verified live interface reports Supported");
    }
}
