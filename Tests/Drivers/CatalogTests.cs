namespace HonorMagicBookHelper;

internal static partial class VerifyMain
{
    private static void VerifyDriverHostAndVersions()
    {
        Assert(DriverUpdateService.IsOfficialDriverHost("honor.com"), "honor.com");
        Assert(DriverUpdateService.IsOfficialDriverHost("update.platform.hihonorcloud.com"), "hihonorcloud subdomain");
        Assert(DriverUpdateService.IsOfficialDriverHost("update.hihonorcdn.com"), "hihonorcdn subdomain");
        Assert(!DriverUpdateService.IsOfficialDriverHost("notahonor.com"), "notahonor.com rejected");
        Assert(!DriverUpdateService.IsOfficialDriverHost("hihonor.com.evil.example"), "suffix spoof rejected");

        Assert(DriverUpdateService.CompareVersions("2.1.0.5", "2.1.0.10") < 0, "Numeric version compare");
        Assert(DriverUpdateService.CompareVersions("1.12", "1.9") > 0, "BIOS version compare");
    }

    private static void VerifyDriverComponentDiff()
    {
        var a = new DriverComponent(1, "pkg1", "Pkg 1", "1.0", "INF");
        var b = new DriverComponent(2, "pkg2", "Pkg 2", "1.0", "INF");
        var c = new DriverComponent(3, "pkg3", "Pkg 3", "1.0", "INF");
        Assert(!DriverManagerForm.HaveComponentIdsChanged([a, b], [a, b with { CurrentVersion = "1.1" }]), "Same component IDs keep rows");
        Assert(DriverManagerForm.HaveComponentIdsChanged([a, b], [a, c]), "Replaced ID with same count triggers rebuild");
        Assert(DriverManagerForm.HaveComponentIdsChanged([a, b], [a, b, c]), "Count mismatch triggers rebuild");
    }

    private static void VerifyBrnH56CatalogAndOutcomes()
    {
        // Stage 1: platform business rejection vs transport failure vs catalog outcomes.
        using (var rejectedDoc = System.Text.Json.JsonDocument.Parse("""{"status":"1"}"""))
        {
            Assert(!DriverUpdateService.TryParsePlatformResponse(
                    rejectedDoc.RootElement, out _, out var reason, out var businessRejection),
                "status=1 fails platform parse");
            Assert(businessRejection, "status=1 is classified as a business rejection");
            Assert(reason.Contains("1", StringComparison.Ordinal), "rejection reason preserves status code");
        }
        using (var malformedDoc = System.Text.Json.JsonDocument.Parse("""{"status":1}"""))
        {
            Assert(!DriverUpdateService.TryParsePlatformResponse(
                    malformedDoc.RootElement, out _, out _, out var businessRejection),
                "non-string status fails platform parse");
            Assert(!businessRejection, "malformed status is not classified as a clean business rejection");
        }

        AssertEqual(DriverUpdateService.ClassifySupportOutcome(hadFailure: false, hadAmbiguous: false),
            DriverSupportStatus.NoCatalogMatch, "clean empty catalog reports NoCatalogMatch");
        AssertEqual(DriverUpdateService.ClassifySupportOutcome(hadFailure: true, hadAmbiguous: false),
            DriverSupportStatus.Failed, "transport error reports Failed");
        AssertEqual(DriverUpdateService.ClassifySupportOutcome(hadFailure: false, hadAmbiguous: true),
            DriverSupportStatus.AmbiguousMatch, "ambiguity reports AmbiguousMatch");
        AssertEqual(DriverUpdateService.ClassifySupportOutcome(hadFailure: true, hadAmbiguous: true),
            DriverSupportStatus.AmbiguousMatch, "ambiguity wins over partial failure");

        var emptyComponents = Array.Empty<DriverComponent>();
        var emptyUpdates = Array.Empty<DriverUpdate>();
        var emptyVersions = new Dictionary<int, string>();
        AssertEqual(DriverUpdateService.ClassifyUiStatus(
                new DriverCheckResult(emptyComponents, emptyUpdates, emptyVersions,
                    IsComplete: false, PlatformSucceeded: false,
                    PlatformStatus: DriverPlatformStatus.Rejected,
                    SupportStatus: DriverSupportStatus.NoCatalogMatch),
                allAnswered: false),
            DriverCheckUiStatus.ModelNotMatched, "rejected + NoCatalogMatch shows ModelNotMatched");
        AssertEqual(DriverUpdateService.ClassifyUiStatus(
                new DriverCheckResult(emptyComponents, emptyUpdates, emptyVersions,
                    IsComplete: false, PlatformSucceeded: false,
                    PlatformStatus: DriverPlatformStatus.Rejected,
                    SupportStatus: DriverSupportStatus.Failed),
                allAnswered: false),
            DriverCheckUiStatus.ServerNoResponse, "rejected + support timeout stays ServerNoResponse");
        AssertEqual(DriverUpdateService.ClassifyUiStatus(
                new DriverCheckResult(emptyComponents, emptyUpdates, emptyVersions,
                    IsComplete: false, PlatformSucceeded: false,
                    PlatformStatus: DriverPlatformStatus.Failed,
                    SupportStatus: DriverSupportStatus.NoCatalogMatch),
                allAnswered: false),
            DriverCheckUiStatus.ServerNoResponse, "platform timeout + NoCatalogMatch stays ServerNoResponse");
        AssertEqual(DriverUpdateService.ClassifyUiStatus(
                new DriverCheckResult(emptyComponents, emptyUpdates, emptyVersions,
                    IsComplete: false, PlatformSucceeded: false,
                    PlatformStatus: DriverPlatformStatus.Rejected,
                    SupportStatus: DriverSupportStatus.AmbiguousMatch),
                allAnswered: false),
            DriverCheckUiStatus.ModelAmbiguous, "ambiguous support result shows ModelAmbiguous");
        AssertEqual(DriverUpdateService.ClassifyUiStatus(
                new DriverCheckResult(emptyComponents, emptyUpdates, emptyVersions,
                    IsComplete: false, PlatformSucceeded: false,
                    PlatformStatus: DriverPlatformStatus.Failed,
                    SupportStatus: DriverSupportStatus.AmbiguousMatch),
                allAnswered: false),
            DriverCheckUiStatus.ServerNoResponse, "platform failure + ambiguous support stays ServerNoResponse");
        AssertEqual(DriverUpdateService.ClassifyUiStatus(
                new DriverCheckResult(emptyComponents, emptyUpdates, emptyVersions,
                    IsComplete: true, PlatformSucceeded: true,
                    PlatformStatus: DriverPlatformStatus.Succeeded,
                    SupportStatus: DriverSupportStatus.Matched),
                allAnswered: true),
            DriverCheckUiStatus.FullyChecked, "both healthy reports FullyChecked");
        AssertEqual(DriverUpdateService.ClassifyUiStatus(
                new DriverCheckResult(emptyComponents, emptyUpdates, emptyVersions,
                    IsComplete: false, PlatformSucceeded: true,
                    PlatformStatus: DriverPlatformStatus.Succeeded,
                    SupportStatus: DriverSupportStatus.Incomplete),
                allAnswered: false),
            DriverCheckUiStatus.PartiallyChecked, "partial answer reports PartiallyChecked");
        AssertEqual(DriverUpdateService.ClassifyUiStatus(
                new DriverCheckResult(emptyComponents, emptyUpdates, emptyVersions,
                    IsComplete: false, PlatformSucceeded: true,
                    PlatformStatus: DriverPlatformStatus.Succeeded,
                    SupportStatus: DriverSupportStatus.NoCatalogMatch),
                allAnswered: false),
            DriverCheckUiStatus.ModelNotMatched, "empty platform success + NoCatalogMatch shows ModelNotMatched");
        AssertEqual(DriverUpdateService.ClassifyUiStatus(
                new DriverCheckResult(emptyComponents, emptyUpdates, emptyVersions,
                    IsComplete: false, PlatformSucceeded: true,
                    PlatformStatus: DriverPlatformStatus.Succeeded,
                    SupportStatus: DriverSupportStatus.AmbiguousMatch),
                allAnswered: false),
            DriverCheckUiStatus.ModelAmbiguous, "empty platform success + AmbiguousMatch shows ModelAmbiguous");
        var sampleUpdate = new DriverUpdate(
            new DriverComponent(15, "WiFi", "Wi-Fi", "1.0.0.0", ""),
            "2.0.0.0", "v1", "https://consumer.honor.com/wifi.zip", 0, null, "2026-01-01", true);
        AssertEqual(DriverUpdateService.ClassifyUiStatus(
                new DriverCheckResult(emptyComponents, [sampleUpdate], emptyVersions,
                    IsComplete: false, PlatformSucceeded: true,
                    PlatformStatus: DriverPlatformStatus.Succeeded,
                    SupportStatus: DriverSupportStatus.NoCatalogMatch),
                allAnswered: false),
            DriverCheckUiStatus.PartialCatalogUnmatched, "platform updates + NoCatalogMatch keeps updates with unmatched status");
        AssertEqual(DriverUpdateService.ClassifyUiStatus(
                new DriverCheckResult(emptyComponents, [sampleUpdate], emptyVersions,
                    IsComplete: false, PlatformSucceeded: true,
                    PlatformStatus: DriverPlatformStatus.Succeeded,
                    SupportStatus: DriverSupportStatus.AmbiguousMatch),
                allAnswered: false),
            DriverCheckUiStatus.PartialCatalogAmbiguous, "platform updates + AmbiguousMatch keeps updates with ambiguous status");
        AssertEqual(DriverUpdateService.ClassifyUiStatus(
                new DriverCheckResult(emptyComponents, [sampleUpdate], emptyVersions,
                    IsComplete: false, PlatformSucceeded: true,
                    PlatformStatus: DriverPlatformStatus.Succeeded,
                    SupportStatus: DriverSupportStatus.Failed),
                allAnswered: false),
            DriverCheckUiStatus.PartiallyChecked, "platform updates + support failure stays PartiallyChecked");

        // Stage 2: BRN-H56 / OFFE00325659 package classification & AMD/Intel separation.
        AssertEqual(DriverUpdateService.SupportComponentId("PCManager 17.2.0.63", "630"), 0, "category 630 ignored");
        AssertEqual(DriverUpdateService.SupportComponentId("SafeErase 1.0", "630"), 0, "SafeErase ignored");
        AssertEqual(DriverUpdateService.SupportComponentId("IntelChipset 10.1.56.27_Firmware", "631"), 1, "Intel chipset stays id=1");
        AssertEqual(DriverUpdateService.SupportComponentId("IntelPPM 1.0.0.200_Firmware", "6314"), 55, "Intel PPM stays id=55");
        AssertEqual(DriverUpdateService.SupportComponentId("AMDI2C 1.2.0.121_FirmwareACAJ", "631"), DriverUpdateService.AmdI2cComponentId, "AMDI2C split");
        AssertEqual(DriverUpdateService.SupportComponentId("AMDPEP 1.0.40.1_FirmwareACAK", "631"), DriverUpdateService.AmdPepComponentId, "AMDPEP split");
        AssertEqual(DriverUpdateService.SupportComponentId("AMDPPM 8.0.0.20_FirmwareACAM", "631"), DriverUpdateService.AmdPpmComponentId, "AMDPPM split");
        AssertEqual(DriverUpdateService.SupportComponentId("AMDPSP 5.23.0.0_FirmwareACAN", "631"), DriverUpdateService.AmdPspComponentId, "AMDPSP split");
        AssertEqual(DriverUpdateService.SupportComponentId("AMDSMBus 2.0.0.9_FirmwareACAP", "631"), DriverUpdateService.AmdSmbusComponentId, "AMDSMBus split");
        AssertEqual(DriverUpdateService.SupportComponentId("AMDGPIO 2.2.0.130_FirmwareACAG", "631"), DriverUpdateService.AmdGpioComponentId, "AMDGPIO split");
        AssertEqual(DriverUpdateService.SupportComponentId("AMDPMF 23.2.3.0_Firmware", "631"), DriverUpdateService.AmdPmfComponentId, "AMDPMF split");
        AssertEqual(DriverUpdateService.SupportComponentId("AMDUnknown 9.9.9.9_Firmware", "631"), 0, "unknown AMD 631 package never merges into id=1");
        AssertEqual(DriverUpdateService.SupportComponentId("HonorCamera 1.0.0.5_FirmwareAEJY", "6314"), DriverUpdateService.HonorCameraComponentId, "HonorCamera split from generic Camera");
        AssertEqual(DriverUpdateService.SupportComponentId("Honor Camera 1.0.0.5_FirmwareAEJY", "6314"), DriverUpdateService.HonorCameraComponentId, "spaced Honor Camera matches 108");
        AssertEqual(DriverUpdateService.SupportComponentId("ASvid Camera 1.0.0.5_Firmware", "6314"), DriverUpdateService.HonorCameraComponentId, "ASvid camera matches 108");
        AssertEqual(DriverUpdateService.SupportComponentId("Camera 1.0.0.38_ Firmware", "6314"), DriverUpdateService.CameraComponentId, "Camera keeps id=76");
        AssertEqual(DriverUpdateService.SupportComponentId("Retime 1.0.6.0_FirmwareACAV", "6314"), DriverUpdateService.RetimeComponentId, "Retime gets dedicated id");
        AssertEqual(DriverUpdateService.SupportComponentId("OSD 11.0.4.50 _Firmware", "638"), DriverUpdateService.HotkeyOsdComponentId, "OSD gets hotkey id");
        AssertEqual(DriverUpdateService.NormalizeSupportVersion("1.15(Service)"), "1.15", "BIOS (Service) suffix stripped");
        AssertEqual(DriverUpdateService.NormalizeSupportVersion("Fermi-Born-H5651-Monitor 20.6.8.11"), "20.6.8.11", "Monitor dotted version extracted");

        // Camera branch + release-date selection: 2026 1.0.0.38 beats 2023 1.5.5279.389 for 1.0.x or unknown,
        // same-branch VersionParts beats a re-stamped older release, and 1.5.x stays on 1.5.x.
        var camNewInstalled = new DriverComponent(DriverUpdateService.CameraComponentId, "LuxvisionsCameraDrv", "Camera", "1.0.0.38", "");
        var camOldInstalled = new DriverComponent(DriverUpdateService.CameraComponentId, "LuxvisionsCameraDrv", "Camera", "1.5.5279.300", "");
        var camNewPkg = new DriverUpdate(camNewInstalled, "1.0.0.38", "", "https://consumer.honor.com/a.zip", 0, null, "2026-01-12", false);
        var camOldPkg = new DriverUpdate(camNewInstalled, "1.5.5279.389", "", "https://consumer.honor.com/b.zip", 0, null, "2023-11-13", true);
        AssertEqual(DriverUpdateService.SelectPreferredUpdate([camOldPkg, camNewPkg]).Version, "1.0.0.38",
            "1.0.0.38 camera does not get shadowed by older 1.5.5279.389");
        var camRestampedOlder = new DriverUpdate(
            camNewInstalled with { CurrentVersion = "1.0.0.10" }, "1.0.0.20", "",
            "https://consumer.honor.com/old.zip", 0, null, "2026-02-01", true);
        var camActualNewer = new DriverUpdate(
            camNewInstalled with { CurrentVersion = "1.0.0.10" }, "1.0.0.38", "",
            "https://consumer.honor.com/new.zip", 0, null, "2026-01-12", true);
        AssertEqual(DriverUpdateService.SelectPreferredUpdate([camRestampedOlder, camActualNewer]).Version, "1.0.0.38",
            "same camera branch picks higher version even if older package has newer date");
        var camUnknownInstalled = camNewInstalled with { CurrentVersion = "0" };
        AssertEqual(DriverUpdateService.SelectPreferredUpdate([
                camOldPkg with { Component = camUnknownInstalled, IsUpdate = false },
                camNewPkg with { Component = camUnknownInstalled, IsUpdate = false }]).Version,
            "1.0.0.38", "unknown camera selects newest release date");
        AssertEqual(DriverUpdateService.SelectPreferredUpdate([
                camOldPkg with { Component = camUnknownInstalled, IsUpdate = false },
                camRestampedOlder with { Component = camUnknownInstalled, IsUpdate = false },
                camActualNewer with { Component = camUnknownInstalled, IsUpdate = false }]).Version,
            "1.0.0.38", "unknown camera picks newest branch then highest version within that branch");
        AssertEqual(DriverUpdateService.SelectPreferredUpdate([
                camOldPkg with { Component = camOldInstalled, IsUpdate = true },
                camNewPkg with { Component = camOldInstalled, IsUpdate = false }]).Version,
            "1.5.5279.389", "1.5.x camera stays on the 1.5.x branch");
        var zqcCamInstalled = camNewInstalled with { CurrentVersion = "20260317" };
        AssertEqual(DriverUpdateService.SelectPreferredUpdate([
                new DriverUpdate(zqcCamInstalled, "20260317", "", "https://consumer.honor.com/c.zip", 0, null, "2026-04-21", false),
                new DriverUpdate(zqcCamInstalled, "20260619", "", "https://consumer.honor.com/d.zip", 0, null, "2026-06-24", true)]).Version,
            "20260619", "date-coded ZQC-P cameras pick newest build");

        // Local PnP component classification keeps AMD chipset drivers separate from Intel id=1 / id=55.
        var amdDrivers = new DriverUpdateService.PnpDriver[]
        {
            new("AMD SMBus", @"PCI\VEN_1022&DEV_790B\3&11583659&0&A0", "2.0.0.9", "AMD", "System"),
            new("AMD PPM Provisioning File", @"ACPI\AMDI0052\0", "8.0.0.20", "AMD", "System"),
            new("AMD I2C Controller", @"ACPI\AMDI0010\0", "1.2.0.121", "AMD", "System"),
            new("AMD GPIO Controller", @"ACPI\AMDI0030\0", "2.2.0.130", "AMD", "System"),
            new("AMD PSP 11.0 Device", @"PCI\VEN_1022&DEV_15C7\4&1234", "5.23.0.0", "AMD", "SecurityDevices"),
            new("AMD PMF", @"ACPI\AMDI0102\0", "23.2.3.0", "AMD", "System"),
            new("Honor Camera DMFT", @"USB\VID_3277&PID_0045&MI_00\6&1234", "1.0.0.5", "HONOR", "Camera"),
            new("Integrated Camera", @"USB\VID_3277&PID_0045&MI_00\6&1235", "1.0.0.38", "SunplusIT", "Camera")
        };
        var amdInstalled = DriverUpdateService.BuildInstalledComponents(amdDrivers, [], "1.15", "BRN-HXXB");
        Assert(!amdInstalled.Any(c => c.Id == 1), "AMD SMBus does not populate generic Intel Chipset id=1");
        Assert(!amdInstalled.Any(c => c.Id == 55), "AMD PPM does not populate Intel PPM id=55");
        AssertEqual(amdInstalled.First(c => c.Id == DriverUpdateService.AmdSmbusComponentId).CurrentVersion, "2.0.0.9", "AMD SMBus mapped to 105");
        AssertEqual(amdInstalled.First(c => c.Id == DriverUpdateService.AmdPpmComponentId).CurrentVersion, "8.0.0.20", "AMD PPM mapped to 103");
        AssertEqual(amdInstalled.First(c => c.Id == DriverUpdateService.AmdI2cComponentId).CurrentVersion, "1.2.0.121", "AMD I2C mapped to 101");
        AssertEqual(amdInstalled.First(c => c.Id == DriverUpdateService.AmdGpioComponentId).CurrentVersion, "2.2.0.130", "AMD GPIO mapped to 106");
        AssertEqual(amdInstalled.First(c => c.Id == DriverUpdateService.AmdPspComponentId).CurrentVersion, "5.23.0.0", "AMD PSP mapped to 104");
        AssertEqual(amdInstalled.First(c => c.Id == DriverUpdateService.AmdPmfComponentId).CurrentVersion, "23.2.3.0", "AMD PMF mapped to 107");
        AssertEqual(amdInstalled.First(c => c.Id == DriverUpdateService.HonorCameraComponentId).CurrentVersion, "1.0.0.5", "Honor Camera mapped to 108");
        AssertEqual(amdInstalled.First(c => c.Id == DriverUpdateService.CameraComponentId).CurrentVersion, "1.0.0.38", "Integrated Camera mapped to 76");

        var intelDrivers = new DriverUpdateService.PnpDriver[]
        {
            new("Intel(R) SMBus - 7722", @"PCI\VEN_8086&DEV_7722\3&11583659&0&FC", "10.1.56.27", "INTEL", "System"),
            new("Intel(R) PPM Provisioning File", @"ACPI\INTC1040\0", "1.0.0.200", "INTEL", "System")
        };
        var intelInstalled = DriverUpdateService.BuildInstalledComponents(intelDrivers, [], "1.12", "ZQC-P");
        AssertEqual(intelInstalled.First(c => c.Id == 1).CurrentVersion, "10.1.56.27", "Intel SMBus stays on id=1");
        AssertEqual(intelInstalled.First(c => c.Id == 55).CurrentVersion, "1.0.0.200", "Intel PPM stays on id=55");

        // Synthetic IDs (>= 100) must stay in the support catalog installedById map so updates are detected.
        var amdById = amdInstalled.ToDictionary(c => c.Id);
        var mappedSupport = DriverUpdateService.MapSupportPackages(
            [
                new("AMDSMBus 2.0.0.10_FirmwareACAP", "2.0.0.10", "https://consumer.honor.com/smbus.zip", "2026-01-01", "631", "Chipset"),
                new("AMDI2C 1.2.0.121_FirmwareACAJ", "1.2.0.121", "https://consumer.honor.com/i2c.zip", "2026-01-01", "631", "Chipset"),
                new("Honor Camera 1.0.0.6_FirmwareAEJY", "1.0.0.6", "https://consumer.honor.com/hcam.zip", "2026-01-02", "6314", "Camera")
            ],
            amdById);
        AssertEqual(mappedSupport.Discovered.Count, 0, "installed synthetic components are not recreated as version 0");
        Assert(mappedSupport.Updates.Single(u => u.Component.Id == DriverUpdateService.AmdSmbusComponentId).IsUpdate,
            "newer synthetic AMDSMBus package flags IsUpdate=true");
        AssertEqual(mappedSupport.Updates.Single(u => u.Component.Id == DriverUpdateService.AmdSmbusComponentId).Component.CurrentVersion,
            "2.0.0.9", "synthetic AMDSMBus keeps installed version");
        Assert(!mappedSupport.Updates.Single(u => u.Component.Id == DriverUpdateService.AmdI2cComponentId).IsUpdate,
            "equal synthetic AMDI2C package stays IsUpdate=false");
        Assert(mappedSupport.Updates.Single(u => u.Component.Id == DriverUpdateService.HonorCameraComponentId).IsUpdate,
            "newer spaced Honor Camera package flags IsUpdate=true");

        // Stage 3: template model matching (BRN-HXXB + CPU tier) with duplicate lv3 entries and negative guards.
        AssertEqual(DriverUpdateService.ExtractTemplateModelPrefix("BRN-HXXB"), ("BRN", "H"), "BRN-HXXB template prefix");
        Assert(DriverUpdateService.ExtractTemplateModelPrefix("BRN-HXXB-PCB") is null, "PCB suffix ignored");
        Assert(DriverUpdateService.ExtractTemplateModelPrefix("ZQC-P") is null, "exact model is not a template");
        Assert(DriverUpdateService.ExtractProcessorTiers("AMD Ryzen 5 7640HS w/ Radeon 760M Graphics").SetEquals(["R5"]), "Ryzen 5 -> R5");
        Assert(DriverUpdateService.ExtractProcessorTiers("荣耀笔记本 X16 锐龙版 2024R5集显 16GB+512GB (BRN-H56) Born-H5651").SetEquals(["R5"]), "Chinese adjacent R5 parsed");
        Assert(DriverUpdateService.ExtractProcessorTiers("荣耀MagicBook X 16 Pro 锐龙版 2023 集显 R7 16GB+512GB (BRN-H76)").SetEquals(["R7"]), "R7 parsed");
        AssertEqual(DriverUpdateService.ExtractProcessorTiers("Model R56").Count, 0, "R56 is not R5");
        AssertEqual(DriverUpdateService.ExtractProcessorTiers("16GB DDR5 1R5").Count, 0, "DDR5 and 1R5 are not R5");

        var catalog = new DriverUpdateService.SupportProduct[]
        {
            new("OFFE00325659", "荣耀笔记本 X16 锐龙版 2024 R5 集显 16GB+512GB (BRN-H56) Born-H5651"),
            new("OFFE00325659", "荣耀笔记本 X16 锐龙版 2024 R5 集显 16GB+512GB (BRN-H56) Born-H5651"),
            new("OFFE00325665", "荣耀MagicBook X 16 Pro 锐龙版 2023 集显 R7 16GB+512GB (BRN-H76) Born-H7651"),
            new("OFFE00325671", "荣耀笔记本 X14 锐龙版 2024 R5 集显 16GB+512GB (FRI-H56) Fermi-H5651"),
            new("OFFE00349901", "荣耀笔记本 X16 集显 I5 16GB+512GB (BRN-G56) Born-G5651A"),
            new("OFFE00354523", "荣耀笔记本 X16 Plus 2024 R7 集显 16GB+512GB (BRI-76) BornI-7651"),
            new("OFFE00461151", "荣耀MagicBook Pro 14 2026 Ultra X7-358H (ZQC-P) ZhuqueC")
        };

        var brnR5 = DriverUpdateService.MatchSupportOfferings(catalog,
            new DriverUpdateService.MachineIdentity("BornHB", "C233", "AMD Ryzen 5 7640HS w/ Radeon 760M Graphics", 16,
                ["BornHB", "C233", "BRN-HXXB", "BRN-HXXB-PCB"]));
        Assert(!brnR5.Ambiguous && brnR5.Offerings.SequenceEqual(["OFFE00325659"]),
            "BRN-HXXB + Ryzen 5 uniquely matches deduplicated OFFE00325659");

        var brnR7 = DriverUpdateService.MatchSupportOfferings(catalog,
            new DriverUpdateService.MachineIdentity("BornHB", "C233", "AMD Ryzen 7 7840HS w/ Radeon 780M Graphics", 16,
                ["BornHB", "C233", "BRN-HXXB", "BRN-HXXB-PCB"]));
        Assert(!brnR7.Ambiguous && brnR7.Offerings.SequenceEqual(["OFFE00325665"]),
            "BRN-HXXB + Ryzen 7 uniquely matches OFFE00325665");

        var brnUnknownCpu = DriverUpdateService.MatchSupportOfferings(catalog,
            new DriverUpdateService.MachineIdentity("BornHB", "C233", "", 16,
                ["BornHB", "C233", "BRN-HXXB", "BRN-HXXB-PCB"]));
        Assert(!brnUnknownCpu.Ambiguous && brnUnknownCpu.Offerings.Count == 0,
            "BRN-HXXB without CPU tier never guesses a sibling SKU");

        var brnR9 = DriverUpdateService.MatchSupportOfferings(catalog,
            new DriverUpdateService.MachineIdentity("BornHB", "C233", "AMD Ryzen 9 7940HS", 16,
                ["BornHB", "C233", "BRN-HXXB"]));
        Assert(!brnR9.Ambiguous && brnR9.Offerings.Count == 0,
            "BRN-HXXB + Ryzen 9 never falls back to R5 or R7");

        var zqcExact = DriverUpdateService.MatchSupportOfferings(catalog,
            new DriverUpdateService.MachineIdentity("ZQC-P", "C233", "Intel Core Ultra X7 358H", 32,
                ["ZQC-P", "C233"]));
        Assert(!zqcExact.Ambiguous && zqcExact.Offerings.SequenceEqual(["OFFE00461151"]),
            "exact ZQC-P match remains unchanged");

        var dupExact = DriverUpdateService.MatchSupportOfferings(
            [
                new("OFFE00349901", "荣耀笔记本 X16 集显 I5 16GB+512GB (BRN-G56) Born-G5651A"),
                new("OFFE00349901", "荣耀笔记本 X16 集显 I5 16GB+512GB (BRN-G56) Born-G5651A")
            ],
            new DriverUpdateService.MachineIdentity("BRN-G56", "C233", "Intel Core i5-13420H", 16, ["BRN-G56"]));
        Assert(!dupExact.Ambiguous && dupExact.Offerings.SequenceEqual(["OFFE00349901"]),
            "duplicate lv3 entries for the same offering code are not treated as ambiguous");

        var tiedDiffBoards = DriverUpdateService.MatchTemplateOfferings(
            [
                new("OFFE_H56", "荣耀笔记本 X16 锐龙版 2024 R5 16GB+512GB (BRN-H56)"),
                new("OFFE_H58", "荣耀笔记本 X16 锐龙版 2024 R5 16GB+512GB (BRN-H58)")
            ],
            new DriverUpdateService.MachineIdentity("BornHB", "C233", "AMD Ryzen 5 7640HS", 16, ["BRN-HXXB"]));
        Assert(tiedDiffBoards.Ambiguous && tiedDiffBoards.Offerings.Count == 0,
            "tied template candidates with different board codes are rejected as ambiguous");

        var tiedSameBoard = DriverUpdateService.MatchTemplateOfferings(
            [
                new("OFFE_512", "荣耀笔记本 X16 锐龙版 2024 R5 16GB+512GB (BRN-H56)"),
                new("OFFE_1TB", "荣耀笔记本 X16 锐龙版 2024 R5 16GB+1TB (BRN-H56)")
            ],
            new DriverUpdateService.MachineIdentity("BornHB", "C233", "AMD Ryzen 5 7640HS", 16, ["BRN-HXXB"]));
        Assert(!tiedSameBoard.Ambiguous && tiedSameBoard.Offerings.Count == 2,
            "tied template candidates sharing one board code defer to strict version equality check");

        var ambiguousExactFallsBack = DriverUpdateService.MatchSupportOfferings(
            [
                new("OFFE00325659", "荣耀笔记本 X16 锐龙版 2024 R5 16GB+512GB (BRN-H56) BornHB"),
                new("OFFE00325665", "荣耀笔记本 X16 锐龙版 2023 R7 16GB+512GB (BRN-H76) BornHB")
            ],
            new DriverUpdateService.MachineIdentity("BornHB", "C233", "AMD Ryzen 5 7640HS", 16, ["BornHB", "BRN-HXXB"]));
        Assert(!ambiguousExactFallsBack.Ambiguous && ambiguousExactFallsBack.Offerings.SequenceEqual(["OFFE00325659"]),
            "ambiguous low-score exact matches fall back to CPU-tier template resolution");

        // Stage 4: sanitized CPU summary for self-test reports.
        AssertEqual(HardwareSelfTestService.FormatCpuSummary("AMD Ryzen 5 7640HS w/ Radeon 760M Graphics"),
            "AMD Ryzen 5 7640HS (tier=R5)", "CPU summary strips iGPU suffix and adds tier");
        AssertEqual(HardwareSelfTestService.FormatCpuSummary("  "), "unknown", "blank CPU summary is unknown");
    }

    private static void VerifyMraCatalogAndBoundaries()
    {
        var catalog = new DriverUpdateService.SupportProduct[]
        {
            new("OFFE_MRA_U5_24", "HONOR MagicBook Art 14 2024 MRA-W5651 Intel Core Ultra 5 125H 16GB"),
            new("OFFE_MRA_U7_24", "HONOR MagicBook Art 14 2024 MRA-W7651 Intel Core Ultra 7 155H 32GB"),
            new("OFFE_MRA_U5_25", "HONOR MagicBook Art 14 2025 MRA-W5651 Intel Core Ultra 5 225H 16GB"),
            new("OFFE_MRA_QCOM", "HONOR MagicBook Art 14 2024 MRA-W5651 Snapdragon X Elite X1E-80-100 16GB"),
            new("OFFE_MRA_LONG", "HONOR MagicBook Art 14 2024 MRA-W56510 Intel Core Ultra 5 125H 16GB"),
            new("OFFE_BRN_H56", "HONOR MagicBook X14 BRN-H56 AMD Ryzen 5 7640HS 16GB"),
            new("OFFE_BRN_H76", "HONOR MagicBook X14 BRN-H76 AMD Ryzen 7 7840HS 16GB")
        };

        // 1. MRA-XXX stays unmatched (no MRA prefix relaxation), even with a single concrete match or MRA-X56.
        AssertEqual(DriverUpdateService.ExtractTemplateModelPrefix("MRA-XXX"), null,
            "MRA-XXX is never parsed as a verified series template");
        AssertEqual(DriverUpdateService.ExtractTemplateModelPrefix("BRN-HXXB"), ("BRN", "H"),
            "BRN-HXXB remains a valid series template");
        var mraPlaceholder = new DriverUpdateService.MachineIdentity(
            "MRA-XXX", "C233", "Intel Core Ultra 5 125H", 16, ["MRA-XXX", "C233"]);
        var singleCatalog = new DriverUpdateService.SupportProduct[]
        {
            catalog[0],
            new("OFFE_MRA_X56", "HONOR MagicBook Art 14 2024 MRA-X56 Intel Core Ultra 5 125H 16GB")
        };
        var placeholderDiag = DriverUpdateService.EvaluateSupportMatch(singleCatalog, mraPlaceholder);
        AssertEqual(placeholderDiag.Offerings.Count, 0, "MRA-XXX never relaxes to MRA-W5651");
        Assert(!placeholderDiag.Ambiguous, "MRA-XXX reports unmatched rather than ambiguous");
        AssertEqual(placeholderDiag.Basis, "UnverifiedPlaceholder", "MRA-XXX diagnosis names placeholder");
        Assert(DriverUpdateService.DescribeMachineCatalogHint("MRA-XXX", "MRA-XXX", "C233", "Intel Core Ultra 5 125H")
            .Contains("UnverifiedPlaceholder", StringComparison.Ordinal),
            "catalog hint reports unverified placeholder");

        var mixed = new DriverUpdateService.MachineIdentity("MRA-XXX", "C233", "Intel Core Ultra 5 125H",
            16, ["MRA-XXX", "C233", "HONOR MagicBook Art 14 2024"]);
        AssertEqual(DriverUpdateService.EvaluateSupportMatch([catalog[0]], mixed).Basis, "UnverifiedPlaceholder",
            "marketing name and CPU cannot turn MRA-XXX into a board match");
        var embedded = mixed with { DeviceName = "HONOR MRA-XXX", Identifiers = ["HONOR MagicBook Art 14 2024"] };
        AssertEqual(DriverUpdateService.EvaluateSupportMatch([catalog[0]], embedded).Basis, "UnverifiedPlaceholder",
            "placeholder embedded in device name remains unverified");

        // 2. Concrete MRA-W5651 matches exact model + Intel platform + 2024 year + CPU token, excluding 2025/Snapdragon/MRA-W56510.
        var mraConcrete24 = new DriverUpdateService.MachineIdentity(
            "MRA-W5651", "C233", "Intel(R) Core(TM) Ultra 5 125H", 16, ["MRA-W5651", "HONOR MagicBook Art 14 2024"]);
        var concreteMatch = DriverUpdateService.EvaluateSupportMatch(catalog, mraConcrete24);
        AssertEqual(concreteMatch.Offerings.Count, 1, "MRA-W5651 resolves uniquely");
        AssertEqual(concreteMatch.Offerings[0], "OFFE_MRA_U5_24", "Intel 2024 MRA-W5651 picks exact offering");
        Assert(!concreteMatch.Ambiguous, "unique exact match is not ambiguous");

        foreach (var cpu in new[] { "Ultra 7 155H", "Ultra 5 225H" })
        {
            var conflict = new DriverUpdateService.SupportProduct("conflict",
                $"HONOR MagicBook Art 14 2024 MRA-W5651 Intel Core {cpu} 16GB");
            AssertEqual(DriverUpdateService.EvaluateSupportMatch([conflict], mraConcrete24).Offerings.Count, 0,
                "a single conflicting CPU is not a fallback");
        }
        var concreteAndPlaceholder = new DriverUpdateService.MachineIdentity("MRA-XXX", "C233",
            "Intel Core Ultra 5 125H", 16, ["MRA-XXX", "MRA-W5651", "HONOR MagicBook Art 14 2024"]);
        AssertEqual(DriverUpdateService.EvaluateSupportMatch([catalog[0]], concreteAndPlaceholder).Basis,
            "ExactHardwareCode", "a separately verified concrete board still matches");

        // 3. Hardware code boundary prevents MRA-W5651 from matching MRA-W56510.
        var boundaryDiag = DriverUpdateService.EvaluateSupportMatch([catalog[4]], mraConcrete24);
        AssertEqual(boundaryDiag.Offerings.Count, 0, "MRA-W5651 does not substring-match MRA-W56510");

        foreach (var spec in new[] { "RTX-4060", "gtx-1650", "RTX-4070Ti", "FHD-120", "PCI-4" })
        {
            var boards = DriverUpdateService.ExtractConcreteBoardCodes($"MRA-W5651 {spec}");
            Assert(boards.SetEquals(["MRA-W5651"]), "component spec excluded from board identity");
            var withGpu = mraConcrete24 with { Identifiers = ["MRA-W5651", "HONOR MagicBook Art 14 2024", spec] };
            var sibling = catalog[4] with { Description = catalog[4].Description + " " + spec };
            AssertEqual(DriverUpdateService.EvaluateSupportMatch([sibling], withGpu).Offerings.Count, 0,
                "shared component cannot mask conflicting boards");
            var specOnly = withGpu with { Identifiers = [spec], DeviceName = spec };
            AssertEqual(DriverUpdateService.EvaluateSupportMatch([sibling], specOnly).Offerings.Count, 0,
                "component alone cannot earn an exact hardware score");
            var marketingOnly = catalog[0] with { Description = catalog[0].Description.Replace("MRA-W5651", spec) };
            AssertEqual(DriverUpdateService.EvaluateSupportMatch([marketingOnly], mraConcrete24).Offerings.Count, 1,
                "component spec does not veto matching marketing name and CPU");
        }
        Assert(DriverUpdateService.ExtractConcreteBoardCodes("RTX-W5651").Contains("RTX-W5651"),
            "non-spec suffix keeps possible board identity");

        // 4. Duplicate catalog entries sharing one offeringCode deduplicate cleanly.
        var duplicated = new DriverUpdateService.SupportProduct[] { catalog[0], catalog[0] };
        var dupMatch = DriverUpdateService.EvaluateSupportMatch(duplicated, mraConcrete24);
        AssertEqual(dupMatch.Offerings.Count, 1, "duplicate catalog entry deduplicates to one offering");

        // 5. Intel vs Snapdragon cross-platform isolation.
        var snapdragon = new DriverUpdateService.MachineIdentity(
            "MRA-W5651", "C233", "Qualcomm Snapdragon X Elite X1E-80-100", 16, ["MRA-W5651", "2024"]);
        var qcomMatch = DriverUpdateService.EvaluateSupportMatch(catalog, snapdragon);
        AssertEqual(qcomMatch.Offerings.Count, 1, "Snapdragon resolves uniquely");
        AssertEqual(qcomMatch.Offerings[0], "OFFE_MRA_QCOM", "Snapdragon never matches Intel catalog entry");
        AssertEqual(DriverUpdateService.EvaluateSupportMatch([catalog[0]], snapdragon).Offerings.Count, 0,
            "Intel-only catalog returns empty for Snapdragon");
        Assert(DriverUpdateService.ExtractModelYears("Windows 11 2024H2").Count == 0,
            "2024H2 OS token is not mistaken for a model year");

        // 6. Conflicting platforms, years, or CPU tiers without discriminator report Ambiguous.
        var noCpu = new DriverUpdateService.MachineIdentity(
            "MRA-W5651", "", "", 16, ["MRA-W5651"]);
        var ambiguousYears = DriverUpdateService.EvaluateSupportMatch([catalog[0], catalog[2]], noCpu);
        Assert(ambiguousYears.Ambiguous && ambiguousYears.Offerings.Count == 0,
            "conflicting 2024 vs 2025 tied entries report Ambiguous");
        Assert(ambiguousYears.Reason?.Contains("years", StringComparison.OrdinalIgnoreCase) == true,
            "year conflict reason is recorded");
        var ambiguousPlatform = DriverUpdateService.EvaluateSupportMatch([catalog[0], catalog[3]], noCpu);
        Assert(ambiguousPlatform.Ambiguous && ambiguousPlatform.Offerings.Count == 0,
            "conflicting Intel vs Snapdragon tied entries report Ambiguous");
        Assert(ambiguousPlatform.Reason?.Contains("platforms", StringComparison.OrdinalIgnoreCase) == true,
            "platform conflict reason is recorded");

        // 7. Missing SKU and missing CPU tier refuse template fallback.
        var brnNoCpu = new DriverUpdateService.MachineIdentity("BRN-HXXB", "", "", 16, ["BRN-HXXB"]);
        var brnNoCpuDiag = DriverUpdateService.EvaluateSupportMatch(catalog, brnNoCpu);
        AssertEqual(brnNoCpuDiag.Offerings.Count, 0, "missing CPU tier refuses BRN template match");
        AssertEqual(brnNoCpuDiag.Basis, "MissingCpuTier", "missing CPU tier basis reported");

        // 8. BRN-H56 and BRN-H76 regression preserved.
        var brnR5 = new DriverUpdateService.MachineIdentity("BRN-HXXB", "C233", "AMD Ryzen 5 7640HS", 16, ["BRN-HXXB"]);
        var brnR7 = new DriverUpdateService.MachineIdentity("BRN-HXXB", "C233", "AMD Ryzen 7 7840HS", 16, ["BRN-HXXB"]);
        AssertEqual(DriverUpdateService.MatchSupportOfferings(catalog, brnR5).Offerings[0], "OFFE_BRN_H56",
            "BRN-HXXB Ryzen 5 keeps matching BRN-H56");
        AssertEqual(DriverUpdateService.MatchSupportOfferings(catalog, brnR7).Offerings[0], "OFFE_BRN_H76",
            "BRN-HXXB Ryzen 7 keeps matching BRN-H76");
        Assert(DriverUpdateService.HasConflictingTiedOfferings([
                new Dictionary<int, string> { [23] = "1.10" },
                new Dictionary<int, string> { [23] = "1.12" }
            ]),
            "tied offerings disagreeing on BIOS (id 23) are strictly rejected");
    }
}
