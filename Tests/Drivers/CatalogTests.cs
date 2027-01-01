using Catalog = HonorMagicBookHelper.DriverUpdateService;
using Platform = HonorMagicBookHelper.DriverPlatformStatus;
using Support = HonorMagicBookHelper.DriverSupportStatus;
using Ui = HonorMagicBookHelper.DriverCheckUiStatus;

namespace HonorMagicBookHelper;

internal static partial class VerifyMain
{
    private static void VerifyBrowserDownload()
    {
        var driver = new DriverUpdate(new(1, "Audio", "Audio", "1", ""), "2", "",
            "http://update.hihonorcdn.com/packages/f1/?id=1", 0, null);
        AssertEqual(Catalog.BrowserDownloadUri(driver)?.AbsoluteUri,
            "https://update.hihonorcdn.com/packages/f1/full/update.zip?id=1", "CDN directory upgraded to HTTPS");
        foreach (var url in new[] { "file:///C:/test.exe", "ms-settings:display", "ftp://honor.com/file.zip",
            "https://honor.com.evil.example/a", "https://evil@honor.com/a", "https://honor.com:8443/a",
            "https://honor.com/", "relative.zip", "https://notahonor.com/a" })
            Assert(Catalog.BrowserDownloadUri(driver with { DownloadBaseUrl = url }) is null, "Rejected " + url);
        var bios = driver with { Component = driver.Component with { Id = 23 },
            DownloadBaseUrl = "https://consumer.honor.com/bios.zip" };
        Assert(Catalog.BrowserDownloadUri(bios) is null, "BIOS needs board approval");
        AssertEqual(Catalog.BrowserDownloadUri(bios with { BiosVerified = true })?.AbsoluteUri,
            bios.DownloadBaseUrl, "Verified BIOS direct link");
        Assert(Catalog.BrowserDownloadUri(bios with { BiosVerified = true, DownloadBaseUrl = "https://example.org/a" }) is null,
            "Board approval never bypasses host validation");
    }

    private static void VerifyDriverHostAndVersions()
    {
        Assert(Catalog.IsOfficialDriverHost("honor.com"), "honor.com");
        Assert(Catalog.IsOfficialDriverHost("update.platform.hihonorcloud.com"), "hihonorcloud subdomain");
        Assert(Catalog.IsOfficialDriverHost("update.hihonorcdn.com"), "hihonorcdn subdomain");
        Assert(!Catalog.IsOfficialDriverHost("notahonor.com"), "notahonor.com rejected");
        Assert(!Catalog.IsOfficialDriverHost("hihonor.com.evil.example"), "suffix spoof rejected");

        Assert(Catalog.CompareVersions("2.1.0.5", "2.1.0.10") < 0, "Numeric version compare");
        Assert(Catalog.CompareVersions("1.12", "1.9") > 0, "BIOS version compare");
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

    private static void VerifySourceStatus()
    {
        // Stage 1: platform business rejection vs transport failure vs catalog outcomes.
        using (var rejectedDoc = System.Text.Json.JsonDocument.Parse("""{"status":"1"}"""))
        {
            Assert(!Catalog.TryParsePlatformResponse(
                    rejectedDoc.RootElement, out _, out var reason, out var businessRejection),
                "status=1 fails platform parse");
            Assert(businessRejection, "status=1 is classified as a business rejection");
            Assert(reason.Contains("1", StringComparison.Ordinal), "rejection reason preserves status code");
        }
        using (var malformedDoc = System.Text.Json.JsonDocument.Parse("""{"status":1}"""))
        {
            Assert(!Catalog.TryParsePlatformResponse(
                    malformedDoc.RootElement, out _, out _, out var businessRejection),
                "non-string status fails platform parse");
            Assert(!businessRejection, "malformed status is not classified as a clean business rejection");
        }

        AssertEqual(Catalog.ClassifySupportOutcome(hadFailure: false, hadAmbiguous: false),
            DriverSupportStatus.NoCatalogMatch, "clean empty catalog reports NoCatalogMatch");
        AssertEqual(Catalog.ClassifySupportOutcome(hadFailure: true, hadAmbiguous: false),
            DriverSupportStatus.Failed, "transport error reports Failed");
        AssertEqual(Catalog.ClassifySupportOutcome(hadFailure: false, hadAmbiguous: true),
            DriverSupportStatus.AmbiguousMatch, "ambiguity reports AmbiguousMatch");
        AssertEqual(Catalog.ClassifySupportOutcome(hadFailure: true, hadAmbiguous: true),
            DriverSupportStatus.AmbiguousMatch, "ambiguity wins over partial failure");
    }

    private static void VerifyUiStatus()
    {
        var sampleUpdate = new DriverUpdate(
            new DriverComponent(15, "WiFi", "Wi-Fi", "1.0.0.0", ""),
            "2.0.0.0", "v1", "https://consumer.honor.com/wifi.zip", 0, null, "2026-01-01", true);

        void Check(DriverPlatformStatus platform, DriverSupportStatus support, DriverCheckUiStatus expected,
            bool complete = false, bool hasUpdate = false)
        {
            var result = new DriverCheckResult([], hasUpdate ? [sampleUpdate] : [], new Dictionary<int, string>(),
                IsComplete: complete, PlatformSucceeded: platform == DriverPlatformStatus.Succeeded,
                PlatformStatus: platform, SupportStatus: support);
            AssertEqual(Catalog.ClassifyUiStatus(result, allAnswered: complete), expected,
                $"{platform} / {support}, complete={complete}, update={hasUpdate}");
        }

        Check(Platform.Rejected, Support.NoCatalogMatch, Ui.ModelNotMatched);
        Check(Platform.Rejected, Support.Failed, Ui.PlatformRejected);
        Check(Platform.Failed, Support.NoCatalogMatch, Ui.ServerNoResponse);
        Check(Platform.Rejected, Support.AmbiguousMatch, Ui.ModelAmbiguous);
        Check(Platform.Failed, Support.AmbiguousMatch, Ui.ServerNoResponse);
        Check(Platform.Succeeded, Support.Matched, Ui.FullyChecked, complete: true);
        Check(Platform.Succeeded, Support.Incomplete, Ui.PartiallyChecked);
        Check(Platform.Succeeded, Support.NoCatalogMatch, Ui.ModelNotMatched);
        Check(Platform.Succeeded, Support.AmbiguousMatch, Ui.ModelAmbiguous);
        Check(Platform.Succeeded, Support.NoCatalogMatch, Ui.PartialCatalogUnmatched, hasUpdate: true);
        Check(Platform.Succeeded, Support.AmbiguousMatch, Ui.PartialCatalogAmbiguous, hasUpdate: true);
        Check(Platform.Succeeded, Support.Failed, Ui.PartiallyChecked, hasUpdate: true);
    }

    private static void VerifyBranchSelection()
    {
        // Stage 2: BRN-H56 / OFFE00325659 package classification & AMD/Intel separation.
        static void CheckPackage(string title, string category, int expected)
            => AssertEqual(Catalog.SupportComponentId(title, category), expected, $"{category} / {title}");

        CheckPackage("PCManager 17.2.0.63", "630", 0);
        CheckPackage("SafeErase 1.0", "630", 0);
        CheckPackage("IntelChipset 10.1.56.27_Firmware", "631", 1);
        CheckPackage("IntelPPM 1.0.0.200_Firmware", "6314", 55);
        CheckPackage("AMDI2C 1.2.0.121_FirmwareACAJ", "631", Catalog.AmdI2cComponentId);
        CheckPackage("AMDPEP 1.0.40.1_FirmwareACAK", "631", Catalog.AmdPepComponentId);
        CheckPackage("AMDPPM 8.0.0.20_FirmwareACAM", "631", Catalog.AmdPpmComponentId);
        CheckPackage("AMDPSP 5.23.0.0_FirmwareACAN", "631", Catalog.AmdPspComponentId);
        CheckPackage("AMDSMBus 2.0.0.9_FirmwareACAP", "631", Catalog.AmdSmbusComponentId);
        CheckPackage("AMDGPIO 2.2.0.130_FirmwareACAG", "631", Catalog.AmdGpioComponentId);
        CheckPackage("AMDPMF 23.2.3.0_Firmware", "631", Catalog.AmdPmfComponentId);
        CheckPackage("AMDUnknown 9.9.9.9_Firmware", "631", 0);
        CheckPackage("HonorCamera 1.0.0.5_FirmwareAEJY", "6314", Catalog.HonorCameraComponentId);
        CheckPackage("Honor Camera 1.0.0.5_FirmwareAEJY", "6314", Catalog.HonorCameraComponentId);
        CheckPackage("ASvid Camera 1.0.0.5_Firmware", "6314", Catalog.HonorCameraComponentId);
        CheckPackage("Camera 1.0.0.38_ Firmware", "6314", Catalog.CameraComponentId);
        CheckPackage("Retime 1.0.6.0_FirmwareACAV", "6314", Catalog.RetimeComponentId);
        CheckPackage("OSD 11.0.4.50 _Firmware", "638", Catalog.HotkeyOsdComponentId);
        AssertEqual(Catalog.NormalizeSupportVersion("1.15(Service)"), "1.15", "BIOS (Service) suffix stripped");
        AssertEqual(Catalog.NormalizeSupportVersion("Fermi-Born-H5651-Monitor 20.6.8.11"), "20.6.8.11", "Monitor dotted version extracted");

        // Camera branch + release-date selection: 2026 1.0.0.38 beats 2023 1.5.5279.389 for 1.0.x or unknown,
        // same-branch VersionParts beats a re-stamped older release, and 1.5.x stays on 1.5.x.
        var camNewInstalled = new DriverComponent(Catalog.CameraComponentId, "LuxvisionsCameraDrv", "Camera", "1.0.0.38", "");
        var camOldInstalled = new DriverComponent(Catalog.CameraComponentId, "LuxvisionsCameraDrv", "Camera", "1.5.5279.300", "");
        var camNewPkg = new DriverUpdate(camNewInstalled, "1.0.0.38", "", "https://consumer.honor.com/a.zip", 0, null, "2026-01-12", false);
        var camOldPkg = new DriverUpdate(camNewInstalled, "1.5.5279.389", "", "https://consumer.honor.com/b.zip", 0, null, "2023-11-13", true);
        AssertEqual(Catalog.SelectPreferredUpdate([camOldPkg, camNewPkg]).Version, "1.0.0.38",
            "1.0.0.38 camera does not get shadowed by older 1.5.5279.389");
        var camRestampedOlder = new DriverUpdate(
            camNewInstalled with { CurrentVersion = "1.0.0.10" }, "1.0.0.20", "",
            "https://consumer.honor.com/old.zip", 0, null, "2026-02-01", true);
        var camActualNewer = new DriverUpdate(
            camNewInstalled with { CurrentVersion = "1.0.0.10" }, "1.0.0.38", "",
            "https://consumer.honor.com/new.zip", 0, null, "2026-01-12", true);
        AssertEqual(Catalog.SelectPreferredUpdate([camRestampedOlder, camActualNewer]).Version, "1.0.0.38",
            "same camera branch picks higher version even if older package has newer date");
        var camUnknownInstalled = camNewInstalled with { CurrentVersion = "0" };
        AssertEqual(Catalog.SelectPreferredUpdate([
                camOldPkg with { Component = camUnknownInstalled, IsUpdate = false },
                camNewPkg with { Component = camUnknownInstalled, IsUpdate = false }]).Version,
            "1.0.0.38", "unknown camera selects newest release date");
        AssertEqual(Catalog.SelectPreferredUpdate([
                camOldPkg with { Component = camUnknownInstalled, IsUpdate = false },
                camRestampedOlder with { Component = camUnknownInstalled, IsUpdate = false },
                camActualNewer with { Component = camUnknownInstalled, IsUpdate = false }]).Version,
            "1.0.0.38", "unknown camera picks newest branch then highest version within that branch");
        AssertEqual(Catalog.SelectPreferredUpdate([
                camOldPkg with { Component = camOldInstalled, IsUpdate = true },
                camNewPkg with { Component = camOldInstalled, IsUpdate = false }]).Version,
            "1.5.5279.389", "1.5.x camera stays on the 1.5.x branch");
        var zqcCamInstalled = camNewInstalled with { CurrentVersion = "20260317" };
        AssertEqual(Catalog.SelectPreferredUpdate([
                new DriverUpdate(zqcCamInstalled, "20260317", "", "https://consumer.honor.com/c.zip", 0, null, "2026-04-21", false),
                new DriverUpdate(zqcCamInstalled, "20260619", "", "https://consumer.honor.com/d.zip", 0, null, "2026-06-24", true)]).Version,
            "20260619", "date-coded ZQC-P cameras pick newest build");
    }

    private static void VerifyInstalledDevices()
    {
        // Local PnP component classification keeps AMD chipset drivers separate from Intel id=1 / id=55.
        var amdDrivers = new Catalog.PnpDriver[]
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
        var amdInstalled = Catalog.BuildInstalledComponents(amdDrivers, [], "1.15", "BRN-HXXB");
        Assert(!amdInstalled.Any(c => c.Id == 1), "AMD SMBus does not populate generic Intel Chipset id=1");
        Assert(!amdInstalled.Any(c => c.Id == 55), "AMD PPM does not populate Intel PPM id=55");
        AssertEqual(amdInstalled.First(c => c.Id == Catalog.AmdSmbusComponentId).CurrentVersion, "2.0.0.9", "AMD SMBus mapped to 105");
        AssertEqual(amdInstalled.First(c => c.Id == Catalog.AmdPpmComponentId).CurrentVersion, "8.0.0.20", "AMD PPM mapped to 103");
        AssertEqual(amdInstalled.First(c => c.Id == Catalog.AmdI2cComponentId).CurrentVersion, "1.2.0.121", "AMD I2C mapped to 101");
        AssertEqual(amdInstalled.First(c => c.Id == Catalog.AmdGpioComponentId).CurrentVersion, "2.2.0.130", "AMD GPIO mapped to 106");
        AssertEqual(amdInstalled.First(c => c.Id == Catalog.AmdPspComponentId).CurrentVersion, "5.23.0.0", "AMD PSP mapped to 104");
        AssertEqual(amdInstalled.First(c => c.Id == Catalog.AmdPmfComponentId).CurrentVersion, "23.2.3.0", "AMD PMF mapped to 107");
        AssertEqual(amdInstalled.First(c => c.Id == Catalog.HonorCameraComponentId).CurrentVersion, "1.0.0.5", "Honor Camera mapped to 108");
        AssertEqual(amdInstalled.First(c => c.Id == Catalog.CameraComponentId).CurrentVersion, "1.0.0.38", "Integrated Camera mapped to 76");

        var intelDrivers = new Catalog.PnpDriver[]
        {
            new("Intel(R) SMBus - 7722", @"PCI\VEN_8086&DEV_7722\3&11583659&0&FC", "10.1.56.27", "INTEL", "System"),
            new("Intel(R) PPM Provisioning File", @"ACPI\INTC1040\0", "1.0.0.200", "INTEL", "System")
        };
        var intelInstalled = Catalog.BuildInstalledComponents(intelDrivers, [], "1.12", "ZQC-P");
        AssertEqual(intelInstalled.First(c => c.Id == 1).CurrentVersion, "10.1.56.27", "Intel SMBus stays on id=1");
        AssertEqual(intelInstalled.First(c => c.Id == 55).CurrentVersion, "1.0.0.200", "Intel PPM stays on id=55");

        // Synthetic IDs (>= 100) must stay in the support catalog installedById map so updates are detected.
        var amdById = amdInstalled.ToDictionary(c => c.Id);
        var mappedSupport = Catalog.MapSupportPackages(
            [
                new("AMDSMBus 2.0.0.10_FirmwareACAP", "2.0.0.10", "https://consumer.honor.com/smbus.zip", "2026-01-01", "631", "Chipset"),
                new("AMDI2C 1.2.0.121_FirmwareACAJ", "1.2.0.121", "https://consumer.honor.com/i2c.zip", "2026-01-01", "631", "Chipset"),
                new("Honor Camera 1.0.0.6_FirmwareAEJY", "1.0.0.6", "https://consumer.honor.com/hcam.zip", "2026-01-02", "6314", "Camera")
            ],
            amdById);
        AssertEqual(mappedSupport.Discovered.Count, 0, "installed synthetic components are not recreated as version 0");
        Assert(mappedSupport.Updates.Single(u => u.Component.Id == Catalog.AmdSmbusComponentId).IsUpdate,
            "newer synthetic AMDSMBus package flags IsUpdate=true");
        AssertEqual(mappedSupport.Updates.Single(u => u.Component.Id == Catalog.AmdSmbusComponentId).Component.CurrentVersion,
            "2.0.0.9", "synthetic AMDSMBus keeps installed version");
        Assert(!mappedSupport.Updates.Single(u => u.Component.Id == Catalog.AmdI2cComponentId).IsUpdate,
            "equal synthetic AMDI2C package stays IsUpdate=false");
        Assert(mappedSupport.Updates.Single(u => u.Component.Id == Catalog.HonorCameraComponentId).IsUpdate,
            "newer spaced Honor Camera package flags IsUpdate=true");
    }

    private static void VerifyBiosCatalogGate()
    {
        var bios = new DriverUpdate(new(23, "BIOS", "BIOS", "1.0", ""), "1.1", "", "", 0, null);
        var wifi = bios with { Component = new(15, "WiFi", "Wi-Fi", "1.0", "") };
        var product = new Catalog.SupportProduct("01", "MagicBook X16 R5 (BRN-H56)");
        var retail = new Catalog.MachineIdentity("BRN-H56", "C233", "AMD Ryzen 5 5600H", 16, ["BRN-H56"]);
        void Check(Catalog.MachineIdentity machine, Catalog.SupportProduct candidate, bool allow, string scenario,
            string? title = null)
        {
            var diagnosis = Catalog.EvaluateSupportMatch([candidate], machine);
            var match = Catalog.DescribeCatalogMatch(machine, [candidate], diagnosis);
            var updates = Catalog.FilterCatalogBios([wifi, bios with { PackageTitle = title }], match);
            Assert(updates[0] == wifi && updates.Count == (allow ? 2 : 1), scenario);
            Assert(updates.Any(item => item.BiosVerified) == allow, scenario + " download permission");
        }
        AssertEqual(Catalog.SupportComponentId("Intel SerialIO BIOS", "6310"), 23, "Firmware category wins");
        using var response = System.Text.Json.JsonDocument.Parse("""
            [{"componentID":23,"version":"2","url":"https://honor.com/test"},
             {"componentID":15,"version":"2","url":"https://honor.com/test"}]
            """);
        var platform = Catalog.ParseUpdates(response.RootElement, [bios.Component, wifi.Component]);
        Assert(platform.Updates.Single().Component.Id == 15 && !platform.AvailableVersions.ContainsKey(23),
            "Unverified platform BIOS cannot bypass the catalog or mark BIOS current");
        Check(retail, product, true, "Exact retail board");
        Check(retail with { DeviceName = "Unknown", BoardIdentities = ["BRN-H56"] }, product, true, "Board supplied by WMI");
        Check(new("ZhuqueC", "C233", "Intel Core Ultra X7 358H", 32, ["ZhuqueC"]), product, true, "Verified alias");
        Check(new("Unknown", "C233", "Intel Core Ultra X7 358H", 32, ["ZhuqueC"]), product, false, "Alias only in family");
        Check(retail, product, false, "Wrong package", "BIOS FRI-H56");
        Check(retail, product with { BoardText = "MagicBook X16" }, false, "Keyword only");
        Check(retail, product with { Description = "BRN-H56 FRI-H56" }, false, "Multiple catalog boards");
        Check(retail with { BoardIdentities = ["BRN-H56", "FRI-H56"] }, product, false, "Local conflict");
        Check(retail with { BoardIdentities = [] }, product, false, "SKU alone");
        Check(retail with { DeviceName = "BRN-HXXB", Identifiers = ["BRN-HXXB"] }, product, false, "Template alone");
        Check(new("ZQC-P", "C233", "Intel Core Ultra X7 358H", 32, ["ZQC-P"]), product, true, "Known retail shortcut");
        Check(new("ZQC-P", "C233", "Intel Core Ultra X7 358H", 32, ["ZQC-P"], ["ZQC-P", "FRI-H56"]), product, false, "Shortcut conflict");
    }

    private static void VerifyBoardTemplates()
    {
        // Stage 3: template model matching (BRN-HXXB + CPU tier) with duplicate lv3 entries and negative guards.
        AssertEqual(Catalog.ExtractTemplateModelPrefix("BRN-HXXB"), ("BRN", "H"), "BRN-HXXB template prefix");
        Assert(Catalog.ExtractTemplateModelPrefix("BRN-HXXB-PCB") is null, "PCB suffix ignored");
        Assert(Catalog.ExtractTemplateModelPrefix("ZQC-P") is null, "exact model is not a template");
        Assert(Catalog.ExtractProcessorTiers("AMD Ryzen 5 7640HS w/ Radeon 760M Graphics").SetEquals(["R5"]), "Ryzen 5 -> R5");
        Assert(Catalog.ExtractProcessorTiers("荣耀笔记本 X16 锐龙版 2024R5集显 16GB+512GB (BRN-H56) Born-H5651").SetEquals(["R5"]), "Chinese adjacent R5 parsed");
        Assert(Catalog.ExtractProcessorTiers("荣耀MagicBook X 16 Pro 锐龙版 2023 集显 R7 16GB+512GB (BRN-H76)").SetEquals(["R7"]), "R7 parsed");
        AssertEqual(Catalog.ExtractProcessorTiers("Model R56").Count, 0, "R56 is not R5");
        AssertEqual(Catalog.ExtractProcessorTiers("16GB DDR5 1R5").Count, 0, "DDR5 and 1R5 are not R5");

        var catalog = new Catalog.SupportProduct[]
        {
            new("OFFE00325659", "荣耀笔记本 X16 锐龙版 2024 R5 集显 16GB+512GB (BRN-H56) Born-H5651"),
            new("OFFE00325659", "荣耀笔记本 X16 锐龙版 2024 R5 集显 16GB+512GB (BRN-H56) Born-H5651"),
            new("OFFE00325665", "荣耀MagicBook X 16 Pro 锐龙版 2023 集显 R7 16GB+512GB (BRN-H76) Born-H7651"),
            new("OFFE00325671", "荣耀笔记本 X14 锐龙版 2024 R5 集显 16GB+512GB (FRI-H56) Fermi-H5651"),
            new("OFFE00349901", "荣耀笔记本 X16 集显 I5 16GB+512GB (BRN-G56) Born-G5651A"),
            new("OFFE00354523", "荣耀笔记本 X16 Plus 2024 R7 集显 16GB+512GB (BRI-76) BornI-7651"),
            new("OFFE00461151", "荣耀MagicBook Pro 14 2026 Ultra X7-358H (ZQC-P) ZhuqueC")
        };

        void CheckBorn(string cpu, string[] expected, bool includePcb = true)
        {
            string[] boards = includePcb ? ["BornHB", "C233", "BRN-HXXB", "BRN-HXXB-PCB"] : ["BornHB", "C233", "BRN-HXXB"];
            var identity = new Catalog.MachineIdentity("BornHB", "C233", cpu, 16, boards);
            var match = Catalog.MatchSupportOfferings(catalog, identity);
            Assert(!match.Ambiguous && match.Offerings.SequenceEqual(expected), $"BRN-HXXB CPU '{cpu}'");
        }

        CheckBorn("AMD Ryzen 5 7640HS w/ Radeon 760M Graphics", ["OFFE00325659"]);
        CheckBorn("AMD Ryzen 7 7840HS w/ Radeon 780M Graphics", ["OFFE00325665"]);
        CheckBorn("", []);
        CheckBorn("AMD Ryzen 9 7940HS", [], includePcb: false);

        var zqcExact = Catalog.MatchSupportOfferings(catalog,
            new Catalog.MachineIdentity("ZQC-P", "C233", "Intel Core Ultra X7 358H", 32,
                ["ZQC-P", "C233"]));
        Assert(!zqcExact.Ambiguous && zqcExact.Offerings.SequenceEqual(["OFFE00461151"]),
            "exact ZQC-P match remains unchanged");

        var dupExact = Catalog.MatchSupportOfferings(
            [
                new("OFFE00349901", "荣耀笔记本 X16 集显 I5 16GB+512GB (BRN-G56) Born-G5651A"),
                new("OFFE00349901", "荣耀笔记本 X16 集显 I5 16GB+512GB (BRN-G56) Born-G5651A")
            ],
            new Catalog.MachineIdentity("BRN-G56", "C233", "Intel Core i5-13420H", 16, ["BRN-G56"]));
        Assert(!dupExact.Ambiguous && dupExact.Offerings.SequenceEqual(["OFFE00349901"]),
            "duplicate lv3 entries for the same offering code are not treated as ambiguous");

        var tiedDiffBoards = Catalog.MatchTemplateOfferings(
            [
                new("OFFE_H56", "荣耀笔记本 X16 锐龙版 2024 R5 16GB+512GB (BRN-H56)"),
                new("OFFE_H58", "荣耀笔记本 X16 锐龙版 2024 R5 16GB+512GB (BRN-H58)")
            ],
            new Catalog.MachineIdentity("BornHB", "C233", "AMD Ryzen 5 7640HS", 16, ["BRN-HXXB"]));
        Assert(tiedDiffBoards.Ambiguous && tiedDiffBoards.Offerings.Count == 0,
            "tied template candidates with different board codes are rejected as ambiguous");

        var tiedSameBoard = Catalog.MatchTemplateOfferings(
            [
                new("OFFE_512", "荣耀笔记本 X16 锐龙版 2024 R5 16GB+512GB (BRN-H56)"),
                new("OFFE_1TB", "荣耀笔记本 X16 锐龙版 2024 R5 16GB+1TB (BRN-H56)")
            ],
            new Catalog.MachineIdentity("BornHB", "C233", "AMD Ryzen 5 7640HS", 16, ["BRN-HXXB"]));
        Assert(!tiedSameBoard.Ambiguous && tiedSameBoard.Offerings.Count == 2,
            "tied template candidates sharing one board code defer to strict version equality check");

        var ambiguousExactFallsBack = Catalog.MatchSupportOfferings(
            [
                new("OFFE00325659", "荣耀笔记本 X16 锐龙版 2024 R5 16GB+512GB (BRN-H56) BornHB"),
                new("OFFE00325665", "荣耀笔记本 X16 锐龙版 2023 R7 16GB+512GB (BRN-H76) BornHB")
            ],
            new Catalog.MachineIdentity("BornHB", "C233", "AMD Ryzen 5 7640HS", 16, ["BornHB", "BRN-HXXB"]));
        Assert(!ambiguousExactFallsBack.Ambiguous && ambiguousExactFallsBack.Offerings.SequenceEqual(["OFFE00325659"]),
            "ambiguous low-score exact matches fall back to CPU-tier template resolution");

        // Stage 4: sanitized CPU summary for self-test reports.
        AssertEqual(HardwareSelfTestService.FormatCpuSummary("AMD Ryzen 5 7640HS w/ Radeon 760M Graphics"),
            "AMD Ryzen 5 7640HS (tier=R5)", "CPU summary strips iGPU suffix and adds tier");
        AssertEqual(HardwareSelfTestService.FormatCpuSummary("  "), "unknown", "blank CPU summary is unknown");
    }

    private static void VerifyMraCatalogAndBoundaries()
    {
        Assert(DriverUpdateService.NonPlaceholderIdentity(" Default string ") is null, "Skip OEM placeholders");
        using var missingFields = System.Text.Json.JsonDocument.Parse("""{"a":null,"b":" ","c":5}""");
        Assert(DriverUpdateService.Text(missingFields.RootElement, "a") is null
            && DriverUpdateService.Text(missingFields.RootElement, "b") is null, "Missing catalog metadata permits fallback");
        AssertEqual(DriverUpdateService.Text(missingFields.RootElement, "c"), "5", "Numeric metadata retained");
        var catalog = new Catalog.SupportProduct[]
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
        AssertEqual(Catalog.ExtractTemplateModelPrefix("MRA-XXX"), null,
            "MRA-XXX is never parsed as a verified series template");
        var mraPlaceholder = new Catalog.MachineIdentity(
            "MRA-XXX", "C233", "Intel Core Ultra 5 125H", 16, ["MRA-XXX", "C233"]);
        var singleCatalog = new Catalog.SupportProduct[]
        {
            catalog[0],
            new("OFFE_MRA_X56", "HONOR MagicBook Art 14 2024 MRA-X56 Intel Core Ultra 5 125H 16GB")
        };
        var placeholderDiag = Catalog.EvaluateSupportMatch(singleCatalog, mraPlaceholder);
        AssertEqual(placeholderDiag.Offerings.Count, 0, "MRA-XXX never relaxes to MRA-W5651");
        Assert(!placeholderDiag.Ambiguous, "MRA-XXX reports unmatched rather than ambiguous");
        AssertEqual(placeholderDiag.Basis, "UnverifiedPlaceholder", "MRA-XXX diagnosis names placeholder");
        Assert(Catalog.DescribeMachineCatalogHint("MRA-XXX", "MRA-XXX", "C233", "Intel Core Ultra 5 125H")
            .Contains("UnverifiedPlaceholder", StringComparison.Ordinal),
            "catalog hint reports unverified placeholder");

        var mixed = new Catalog.MachineIdentity("MRA-XXX", "C233", "Intel Core Ultra 5 125H",
            16, ["MRA-XXX", "C233", "HONOR MagicBook Art 14 2024"]);
        AssertEqual(Catalog.EvaluateSupportMatch([catalog[0]], mixed).Basis, "UnverifiedPlaceholder",
            "marketing name and CPU cannot turn MRA-XXX into a board match");
        var embedded = mixed with { DeviceName = "HONOR MRA-XXX", Identifiers = ["HONOR MagicBook Art 14 2024"] };
        AssertEqual(Catalog.EvaluateSupportMatch([catalog[0]], embedded).Basis, "UnverifiedPlaceholder",
            "placeholder embedded in device name remains unverified");

        // 2. Concrete MRA-W5651 matches exact model + Intel platform + 2024 year + CPU token, excluding 2025/Snapdragon/MRA-W56510.
        var mraConcrete24 = new Catalog.MachineIdentity(
            "MRA-W5651", "C233", "Intel(R) Core(TM) Ultra 5 125H", 16, ["MRA-W5651", "HONOR MagicBook Art 14 2024"]);
        var concreteMatch = Catalog.EvaluateSupportMatch(catalog, mraConcrete24);
        AssertEqual(concreteMatch.Offerings.Count, 1, "MRA-W5651 resolves uniquely");
        AssertEqual(concreteMatch.Offerings[0], "OFFE_MRA_U5_24", "Intel 2024 MRA-W5651 picks exact offering");
        Assert(!concreteMatch.Ambiguous, "unique exact match is not ambiguous");

        foreach (var cpu in new[] { "Ultra 7 155H", "Ultra 5 225H" })
        {
            var conflict = new Catalog.SupportProduct("conflict",
                $"HONOR MagicBook Art 14 2024 MRA-W5651 Intel Core {cpu} 16GB");
            AssertEqual(Catalog.EvaluateSupportMatch([conflict], mraConcrete24).Offerings.Count, 0,
                "a single conflicting CPU is not a fallback");
        }
        var concreteAndPlaceholder = new Catalog.MachineIdentity("MRA-XXX", "C233",
            "Intel Core Ultra 5 125H", 16, ["MRA-XXX", "MRA-W5651", "HONOR MagicBook Art 14 2024"]);
        AssertEqual(Catalog.EvaluateSupportMatch([catalog[0]], concreteAndPlaceholder).Basis,
            "ExactHardwareCode", "a separately verified concrete board still matches");

        // 3. Hardware code boundary prevents MRA-W5651 from matching MRA-W56510.
        var boundaryDiag = Catalog.EvaluateSupportMatch([catalog[4]], mraConcrete24);
        AssertEqual(boundaryDiag.Offerings.Count, 0, "MRA-W5651 does not substring-match MRA-W56510");

        foreach (var spec in new[] { "RTX-4060", "gtx-1650", "RTX-4070Ti", "FHD-120", "PCI-4" })
        {
            var boards = Catalog.ExtractConcreteBoardCodes($"MRA-W5651 {spec}");
            Assert(boards.SetEquals(["MRA-W5651"]), "component spec excluded from board identity");
            var withGpu = mraConcrete24 with { Identifiers = ["MRA-W5651", "HONOR MagicBook Art 14 2024", spec] };
            var sibling = catalog[4] with { Description = catalog[4].Description + " " + spec };
            AssertEqual(Catalog.EvaluateSupportMatch([sibling], withGpu).Offerings.Count, 0,
                "shared component cannot mask conflicting boards");
            var specOnly = withGpu with { Identifiers = [spec], DeviceName = spec };
            AssertEqual(Catalog.EvaluateSupportMatch([sibling], specOnly).Offerings.Count, 0,
                "component alone cannot earn an exact hardware score");
            var marketingOnly = catalog[0] with { Description = catalog[0].Description.Replace("MRA-W5651", spec) };
            AssertEqual(Catalog.EvaluateSupportMatch([marketingOnly], mraConcrete24).Offerings.Count, 1,
                "component spec does not veto matching marketing name and CPU");
        }
        Assert(Catalog.ExtractConcreteBoardCodes("RTX-W5651").Contains("RTX-W5651"),
            "non-spec suffix keeps possible board identity");

        // 4. Duplicate catalog entries sharing one offeringCode deduplicate cleanly.
        var duplicated = new Catalog.SupportProduct[] { catalog[0], catalog[0] };
        var dupMatch = Catalog.EvaluateSupportMatch(duplicated, mraConcrete24);
        AssertEqual(dupMatch.Offerings.Count, 1, "duplicate catalog entry deduplicates to one offering");

        // 5. Intel vs Snapdragon cross-platform isolation.
        var snapdragon = new Catalog.MachineIdentity(
            "MRA-W5651", "C233", "Qualcomm Snapdragon X Elite X1E-80-100", 16, ["MRA-W5651", "2024"]);
        var qcomMatch = Catalog.EvaluateSupportMatch(catalog, snapdragon);
        AssertEqual(qcomMatch.Offerings.Count, 1, "Snapdragon resolves uniquely");
        AssertEqual(qcomMatch.Offerings[0], "OFFE_MRA_QCOM", "Snapdragon never matches Intel catalog entry");
        AssertEqual(Catalog.EvaluateSupportMatch([catalog[0]], snapdragon).Offerings.Count, 0,
            "Intel-only catalog returns empty for Snapdragon");
        Assert(Catalog.ExtractModelYears("Windows 11 2024H2").Count == 0,
            "2024H2 OS token is not mistaken for a model year");

        // 6. Conflicting platforms, years, or CPU tiers without discriminator report Ambiguous.
        var noCpu = new Catalog.MachineIdentity(
            "MRA-W5651", "", "", 16, ["MRA-W5651"]);
        var ambiguousYears = Catalog.EvaluateSupportMatch([catalog[0], catalog[2]], noCpu);
        Assert(ambiguousYears.Ambiguous && ambiguousYears.Offerings.Count == 0,
            "conflicting 2024 vs 2025 tied entries report Ambiguous");
        Assert(ambiguousYears.Reason?.Contains("years", StringComparison.OrdinalIgnoreCase) == true,
            "year conflict reason is recorded");
        var ambiguousPlatform = Catalog.EvaluateSupportMatch([catalog[0], catalog[3]], noCpu);
        Assert(ambiguousPlatform.Ambiguous && ambiguousPlatform.Offerings.Count == 0,
            "conflicting Intel vs Snapdragon tied entries report Ambiguous");
        Assert(ambiguousPlatform.Reason?.Contains("platforms", StringComparison.OrdinalIgnoreCase) == true,
            "platform conflict reason is recorded");

        // 7. Missing SKU and missing CPU tier refuse template fallback.
        var brnNoCpu = new Catalog.MachineIdentity("BRN-HXXB", "", "", 16, ["BRN-HXXB"]);
        var brnNoCpuDiag = Catalog.EvaluateSupportMatch(catalog, brnNoCpu);
        AssertEqual(brnNoCpuDiag.Offerings.Count, 0, "missing CPU tier refuses BRN template match");
        AssertEqual(brnNoCpuDiag.Basis, "MissingCpuTier", "missing CPU tier basis reported");

        // 8. BRN-H56 and BRN-H76 regression preserved.
        var brnR5 = new Catalog.MachineIdentity("BRN-HXXB", "C233", "AMD Ryzen 5 7640HS", 16, ["BRN-HXXB"]);
        var brnR7 = new Catalog.MachineIdentity("BRN-HXXB", "C233", "AMD Ryzen 7 7840HS", 16, ["BRN-HXXB"]);
        AssertEqual(Catalog.MatchSupportOfferings(catalog, brnR5).Offerings[0], "OFFE_BRN_H56",
            "BRN-HXXB Ryzen 5 keeps matching BRN-H56");
        AssertEqual(Catalog.MatchSupportOfferings(catalog, brnR7).Offerings[0], "OFFE_BRN_H76",
            "BRN-HXXB Ryzen 7 keeps matching BRN-H76");
        Assert(Catalog.HasConflictingTiedOfferings([
                new Dictionary<int, string> { [23] = "1.10" },
                new Dictionary<int, string> { [23] = "1.12" }
            ]),
            "tied offerings disagreeing on BIOS (id 23) are strictly rejected");
    }

    private static void VerifySupportTies()
    {
        // Z11: tied support offerings conflict detection.
        Assert(
            !Catalog.HasConflictingTiedOfferings([
                new Dictionary<int, string> { [23] = "1.12", [10] = "2.0.1" },
                new Dictionary<int, string> { [23] = "1.12", [10] = "2.0.1" }
            ]),
            "Identical tied offerings do not conflict");
        Assert(
            Catalog.HasConflictingTiedOfferings([
                new Dictionary<int, string> { [23] = "1.12" },
                new Dictionary<int, string> { [23] = "1.10" }
            ]),
            "Disagreeing BIOS versions across tied offerings conflict");
        Assert(
            Catalog.HasConflictingTiedOfferings([
                new Dictionary<int, string> { [23] = "1.12", [10] = "2.0", [11] = "3.0" },
                new Dictionary<int, string> { [23] = "1.12", [10] = "2.1", [11] = "3.1" }
            ]),
            "Multiple disagreeing core drivers across tied offerings conflict");
        Assert(
            Catalog.HasConflictingTiedOfferings([
                new Dictionary<int, string> { [23] = "1.12", [10] = "2.0" },
                new Dictionary<int, string> { [23] = "1.12", [10] = "2.1" }
            ]),
            "Single disagreeing non-BIOS driver across tied offerings conflicts");
    }

    private static void VerifyPlatformCoverage()
    {
        // TryParsePlatformResponse distinguishes valid empty response from rejections/malformed JSON.
        using (var okDoc = System.Text.Json.JsonDocument.Parse("{\"status\":\"0\",\"components\":[]}"))
            Assert(Catalog.TryParsePlatformResponse(okDoc.RootElement, out _, out _), "valid empty accepted");
        foreach (var badJson in new[]
        {
            "[]",
            "{\"components\":[]}",
            "{\"status\":\"1\",\"components\":[]}",
            "{\"status\":0,\"components\":[]}",
            "{\"status\":null,\"components\":[]}",
            "{\"status\":\"0\"}",
            "{\"status\":\"0\",\"components\":null}",
            "{\"status\":\"0\",\"components\":{}}"
        })
        {
            using var doc = System.Text.Json.JsonDocument.Parse(badJson);
            Assert(!Catalog.TryParsePlatformResponse(doc.RootElement, out _, out var reason) && !string.IsNullOrEmpty(reason),
                $"rejected malformed JSON {badJson}");
        }

        // partial coverage does not mark unanswered components as fully checked/updated.
        var reqComps = new[]
        {
            new DriverComponent(23, "bios", "BIOS", "1.0", "BIOS"),
            new DriverComponent(10, "gpu", "GPU", "2.0", "DRV")
        };
        var answeredPartial = Catalog.CollectAnsweredComponentIds([10]);
        Assert(!Catalog.AreAllComponentsAnswered(reqComps, answeredPartial), "missing BIOS is not fully answered");
        Assert(Catalog.AreAllComponentsAnswered(reqComps, Catalog.CollectAnsweredComponentIds([10, 23])),
            "all requested components answered");
        Assert(!Catalog.ShouldPaintRowAsUpdated(locallyReadable: true, updateAvailable: false, componentAnswered: false, fullyChecked: false),
            "unanswered row must not paint green");
        Assert(Catalog.ShouldPaintRowAsUpdated(locallyReadable: true, updateAvailable: false, componentAnswered: true, fullyChecked: false),
            "answered row paints green even on partial check");
        Assert(!Catalog.ShouldPaintRowAsUpdated(locallyReadable: false, updateAvailable: false, componentAnswered: true, fullyChecked: true),
            "unreadable local version never paints green");
        Assert(!Catalog.ShouldPaintRowAsUpdated(locallyReadable: true, updateAvailable: true, componentAnswered: true, fullyChecked: true),
            "row with update never paints green");
    }

    private static void VerifyPlaceholderCoverage()
    {
        // AreAllComponentsAnswered ignores catalog-only placeholders (CurrentVersion == "0" or empty).
        var catalogMix = new[]
        {
            new DriverComponent(23, "bios", "BIOS", "1.0", "BIOS"),
            new DriverComponent(10, "gpu", "GPU", "2.0", "DRV"),
            new DriverComponent(30, "npu", "NPU", "0", "DRV"),
            new DriverComponent(31, "nfc", "NFC", "", "DRV")
        };
        Assert(Catalog.AreAllComponentsAnswered(
                catalogMix, Catalog.CollectAnsweredComponentIds([10, 23])),
            "absent catalog placeholders do not mark check incomplete");
        Assert(!Catalog.AreAllComponentsAnswered(
                catalogMix, Catalog.CollectAnsweredComponentIds([10])),
            "missing installed component still marks check incomplete");
    }
}
