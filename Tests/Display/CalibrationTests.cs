namespace HonorMagicBookHelper;

internal static partial class VerifyMain
{
    private static void VerifyBiosColorCalibration()
    {
        // Request encoding matches OemWMIfunEx 4128-byte layout.
        var req0 = BiosColorCalibration.BuildReadBlockRequest(0);
        AssertEqual(req0.Length, BiosColorCalibration.BufferSize, "Request buffer is 4128 bytes");
        AssertEqual(req0[0], (byte)0x06, "Cmd byte 0");
        AssertEqual(req0[1], (byte)0x23, "Cmd byte 1");
        AssertEqual(req0[2], (byte)0xAA, "Cmd byte 2");
        AssertEqual(req0[3], (byte)0xBB, "Cmd byte 3");
        AssertEqual(req0[4], (byte)0, "Block index 0");

        var req97 = BiosColorCalibration.BuildReadBlockRequest(97);
        AssertEqual(req97[4], (byte)97, "Block index 97");

        var req127 = BiosColorCalibration.BuildReadBlockRequest(127);
        AssertEqual(req127[4], (byte)127, "Block index 127 allowed");

        var threw = false;
        try { _ = BiosColorCalibration.BuildReadBlockRequest(128); }
        catch (ArgumentOutOfRangeException) { threw = true; }
        Assert(threw, "Out-of-range block index rejected");

        // Block 0 header parsing (matches live ZQC-P capture: 00 CC DD 61 03 D5).
        Assert(BiosColorCalibration.TryParseBlock0Header(new byte[] { 0x00, 0xCC, 0xDD, 0x61, 0x03, 0xD5 }, out var blocks, out var lastBytes)
            && blocks == 97 && lastBytes == 981, "ZQC-P block 0 header parsed");
        Assert(BiosColorCalibration.TryParseBlock0Header(new byte[] { 0x00, 0xCC, 0xDD, 0x7F, 0x03, 0xD5 }, out blocks, out lastBytes)
            && blocks == 127 && lastBytes == 981, "dataBlocks == 127 (0x7F) accepted");
        Assert(BiosColorCalibration.TryParseBlock0Header(new byte[] { 0x00, 0xCC, 0xDD, 0x01, 0x00, 0x00 }, out blocks, out lastBytes)
            && blocks == 1 && lastBytes == 0, "Zero lastBlockBytes accepted as full block");
        Assert(!BiosColorCalibration.TryParseBlock0Header(new byte[] { 0x00, 0xCC, 0xDD, 0x01, 0x00 }, out _, out _), "Short header rejected");
        Assert(!BiosColorCalibration.TryParseBlock0Header(new byte[] { 0x01, 0xCC, 0xDD, 0x61, 0x03, 0xD5 }, out _, out _), "Non-zero status rejected");
        Assert(!BiosColorCalibration.TryParseBlock0Header(new byte[] { 0x00, 0xAA, 0xDD, 0x61, 0x03, 0xD5 }, out _, out _), "Bad magic rejected");
        Assert(!BiosColorCalibration.TryParseBlock0Header(new byte[] { 0x00, 0xCC, 0xDD, 0x00, 0x03, 0xD5 }, out _, out _), "Zero dataBlocks rejected");
        Assert(!BiosColorCalibration.TryParseBlock0Header(new byte[] { 0x00, 0xCC, 0xDD, 0x80, 0x03, 0xD5 }, out _, out _), "dataBlocks > 127 rejected");
        Assert(!BiosColorCalibration.TryParseBlock0Header(new byte[] { 0x00, 0xCC, 0xDD, 0x02, 0x10, 0x01 }, out _, out _), "lastBlockBytes > 4096 rejected");

        AssertEqual(BiosColorCalibration.PayloadLengthForBlock(1, 97, 981), 4096, "Non-last block is full 4096B");
        AssertEqual(BiosColorCalibration.PayloadLengthForBlock(97, 97, 981), 981, "Last block uses BE16 length");
        AssertEqual(BiosColorCalibration.PayloadLengthForBlock(97, 97, 0), 4096, "Last block 0 means full 4096B");

        // Entry basename sanitization blocks traversal and rooted paths.
        AssertEqual(BiosColorCalibration.EntryBaseName(@"xml\icc.zip"), "icc.zip", "Backslash basename");
        AssertEqual(BiosColorCalibration.EntryBaseName("xml/sub/HonorNative.icc"), "HonorNative.icc", "Slash basename");
        Assert(BiosColorCalibration.EntryBaseName(@"..\icc.zip") is null, "Parent traversal rejected");
        Assert(BiosColorCalibration.EntryBaseName("xml/../icc.zip") is null, "Embedded traversal rejected");
        Assert(BiosColorCalibration.EntryBaseName(@"C:\icc.zip") is null, "Drive path rejected");
        Assert(BiosColorCalibration.EntryBaseName("/icc.zip") is null, "Rooted path rejected");

        // Build synthetic valid ICC with acsp signature + rXYZ/gXYZ/bXYZ tags.
        static byte[] BuildSyntheticIcc(bool withAcsp, bool withPrimaries)
        {
            var tagCount = withPrimaries ? 3 : 0;
            var dataOffset = 132 + tagCount * 12;
            var buf = new byte[Math.Max(132, dataOffset + tagCount * 20)];
            if (withAcsp)
            {
                buf[36] = (byte)'a'; buf[37] = (byte)'c'; buf[38] = (byte)'s'; buf[39] = (byte)'p';
            }
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(128, 4), (uint)tagCount);
            if (withPrimaries)
            {
                var sigs = new[] { "rXYZ", "gXYZ", "bXYZ" };
                var vals = new[] { (0.436, 0.222, 0.014), (0.385, 0.717, 0.097), (0.143, 0.061, 0.714) };
                for (var i = 0; i < 3; i++)
                {
                    var entry = 132 + i * 12;
                    var offset = dataOffset + i * 20;
                    System.Text.Encoding.ASCII.GetBytes(sigs[i], buf.AsSpan(entry, 4));
                    System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(entry + 4, 4), (uint)offset);
                    System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(buf.AsSpan(entry + 8, 4), 20u);
                    System.Text.Encoding.ASCII.GetBytes("XYZ ", buf.AsSpan(offset, 4));
                    System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(buf.AsSpan(offset + 8, 4), (int)Math.Round(vals[i].Item1 * 65536.0));
                    System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(buf.AsSpan(offset + 12, 4), (int)Math.Round(vals[i].Item2 * 65536.0));
                    System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(buf.AsSpan(offset + 16, 4), (int)Math.Round(vals[i].Item3 * 65536.0));
                }
            }
            return buf;
        }

        static byte[] BuildNestedZip(string innerEntryName, byte[] innerPayload, string? outerEntryName = @"xml\icc.zip")
        {
            using var innerMs = new System.IO.MemoryStream();
            using (var innerZip = new System.IO.Compression.ZipArchive(innerMs, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
            {
                var entry = innerZip.CreateEntry(innerEntryName);
                using var s = entry.Open();
                s.Write(innerPayload, 0, innerPayload.Length);
            }
            var innerBytes = innerMs.ToArray();

            using var outerMs = new System.IO.MemoryStream();
            using (var outerZip = new System.IO.Compression.ZipArchive(outerMs, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
            {
                if (outerEntryName is not null)
                {
                    var entry = outerZip.CreateEntry(outerEntryName);
                    using var s = entry.Open();
                    s.Write(innerBytes, 0, innerBytes.Length);
                }
            }
            return outerMs.ToArray();
        }

        var validIcc = BuildSyntheticIcc(true, true);
        Assert(BiosColorCalibration.HasAcspSignature(validIcc), "Valid acsp signature");
        Assert(DisplayColorProfile.ReadPrimaries(validIcc) is not null, "Synthetic ICC primaries parsed");

        var validOuter = BuildNestedZip("HonorNative.icc", validIcc);
        Assert(BiosColorCalibration.TryExtractNativeIcc(validOuter, out var extracted, out var err) && err is null,
            $"Valid nested zip extracted: {err}");
        Assert(extracted.SequenceEqual(validIcc), "Extracted ICC matches input byte-for-byte");

        var traversalOuter = BuildNestedZip(@"..\HonorNative.icc", validIcc);
        Assert(!BiosColorCalibration.TryExtractNativeIcc(traversalOuter, out _, out _), "Traversal ICC entry rejected");

        var missingAcsp = BuildNestedZip("HonorNative.icc", BuildSyntheticIcc(false, true));
        Assert(!BiosColorCalibration.TryExtractNativeIcc(missingAcsp, out _, out _), "ICC missing acsp rejected");

        var missingPrimaries = BuildNestedZip("HonorNative.icc", BuildSyntheticIcc(true, false));
        Assert(!BiosColorCalibration.TryExtractNativeIcc(missingPrimaries, out _, out _), "ICC missing primaries rejected");

        var missingInnerZip = BuildNestedZip("HonorNative.icc", validIcc, outerEntryName: "other.zip");
        Assert(!BiosColorCalibration.TryExtractNativeIcc(missingInnerZip, out _, out _), "Missing icc.zip rejected");

        var oversizedIcc = new byte[512 * 1024 + 16];
        oversizedIcc[36] = (byte)'a'; oversizedIcc[37] = (byte)'c'; oversizedIcc[38] = (byte)'s'; oversizedIcc[39] = (byte)'p';
        var oversizedOuter = BuildNestedZip("HonorNative.icc", oversizedIcc);
        Assert(!BiosColorCalibration.TryExtractNativeIcc(oversizedOuter, out _, out _), "Oversized ICC rejected");

        Assert(!BiosColorCalibration.TryExtractNativeIcc(new byte[] { 1, 2, 3, 4 }, out _, out _), "Corrupt zip rejected");
        Assert(!BiosColorCalibration.TryExtractNativeIcc(Array.Empty<byte>(), out _, out _), "Empty zip rejected");

        // Atomic install, rollback on read/checksum failure, and backup retention when restore fails.
        var ioDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "HonorBiosIccTest_" + Guid.NewGuid().ToString("N"));
        try
        {
            System.IO.Directory.CreateDirectory(ioDir);
            var target = System.IO.Path.Combine(ioDir, BiosColorCalibration.NativeIccName);
            var original = new byte[] { 1, 2, 3, 4 };
            var replacement = new byte[] { 5, 6, 7, 8, 9 };

            // 1. Success removes backup.
            System.IO.File.WriteAllBytes(target, original);
            _ = BiosColorCalibration.WriteAtomicallyWithVerify(target, replacement);
            Assert(System.IO.File.ReadAllBytes(target).SequenceEqual(replacement), "Atomic write installed replacement");
            Assert(System.IO.Directory.GetFiles(ioDir, "*.bak").Length == 0, "Backup removed after verified install");

            // 2. Readback exception rolls back original and removes backup.
            System.IO.File.WriteAllBytes(target, original);
            var readExThrew = false;
            try
            {
                _ = BiosColorCalibration.WriteAtomicallyWithVerify(
                    target,
                    replacement,
                    readBack: _ => throw new System.IO.IOException("simulated read failure"));
            }
            catch (PrivilegedCommandException) { readExThrew = true; }
            Assert(readExThrew, "Readback exception surfaced as PrivilegedCommandException");
            Assert(System.IO.File.ReadAllBytes(target).SequenceEqual(original), "Original restored after readback exception");
            Assert(System.IO.Directory.GetFiles(ioDir, "*.bak").Length == 0, "Backup removed after successful rollback");

            // 3. Checksum mismatch rolls back original and removes backup.
            System.IO.File.WriteAllBytes(target, original);
            var mismatchThrew = false;
            try
            {
                _ = BiosColorCalibration.WriteAtomicallyWithVerify(
                    target,
                    replacement,
                    readBack: _ => new byte[] { 9, 9, 9 });
            }
            catch (PrivilegedCommandException) { mismatchThrew = true; }
            Assert(mismatchThrew, "Checksum mismatch surfaced as PrivilegedCommandException");
            Assert(System.IO.File.ReadAllBytes(target).SequenceEqual(original), "Original restored after checksum mismatch");
            Assert(System.IO.Directory.GetFiles(ioDir, "*.bak").Length == 0, "Backup removed after mismatch rollback");

            // 4. Failed restore keeps .bak on disk for manual recovery.
            System.IO.File.WriteAllBytes(target, original);
            var restoreFailThrew = false;
            try
            {
                _ = BiosColorCalibration.WriteAtomicallyWithVerify(
                    target,
                    replacement,
                    readBack: _ => new byte[] { 9, 9, 9 },
                    restoreBackup: (_, _) => throw new System.IO.IOException("simulated restore failure"));
            }
            catch (PrivilegedCommandException) { restoreFailThrew = true; }
            Assert(restoreFailThrew, "Restore failure surfaced as PrivilegedCommandException");
            var remainingBaks = System.IO.Directory.GetFiles(ioDir, "*.bak");
            Assert(remainingBaks.Length == 1 && System.IO.File.ReadAllBytes(remainingBaks[0]).SequenceEqual(original),
                "Backup preserved with original bytes when rollback fails");
            System.IO.File.Delete(remainingBaks[0]);

            // 5. Newly created target removed when verification fails (no prior file).
            var freshTarget = System.IO.Path.Combine(ioDir, "FreshHonorNative.icc");
            var freshFailThrew = false;
            try
            {
                _ = BiosColorCalibration.WriteAtomicallyWithVerify(
                    freshTarget,
                    replacement,
                    readBack: _ => new byte[] { 9, 9, 9 });
            }
            catch (PrivilegedCommandException) { freshFailThrew = true; }
            Assert(freshFailThrew, "New-file checksum mismatch surfaced as PrivilegedCommandException");
            Assert(!System.IO.File.Exists(freshTarget), "Unverified newly created target removed on failure");
            Assert(System.IO.Directory.GetFiles(ioDir, "*.bak").Length == 0, "No stray backup for new target");

            // 6. Newly created target removed when readback throws.
            var freshReadFailThrew = false;
            try
            {
                _ = BiosColorCalibration.WriteAtomicallyWithVerify(
                    freshTarget,
                    replacement,
                    readBack: _ => throw new System.IO.IOException("simulated read failure"));
            }
            catch (PrivilegedCommandException) { freshReadFailThrew = true; }
            Assert(freshReadFailThrew, "New-file readback failure surfaced as PrivilegedCommandException");
            Assert(!System.IO.File.Exists(freshTarget), "Newly created target removed after readback exception");

            // 7. Partial File.Replace failure after original moved to .bak rolls back target.
            // CI-F05: leave source intact when throwing so production finally truly cleans up .tmp.
            System.IO.File.WriteAllBytes(target, original);
            var partialReplaceThrew = false;
            var sourceExistedOnThrow = false;
            try
            {
                _ = BiosColorCalibration.WriteAtomicallyWithVerify(
                    target,
                    replacement,
                    replaceFile: (source, destination, backup) =>
                    {
                        System.IO.File.Move(destination, backup);
                        sourceExistedOnThrow = System.IO.File.Exists(source);
                        throw new System.IO.IOException("simulated partial replace failure");
                    });
            }
            catch (PrivilegedCommandException) { partialReplaceThrew = true; }
            Assert(partialReplaceThrew, "Partial File.Replace failure surfaced as PrivilegedCommandException");
            Assert(sourceExistedOnThrow, "CI-F05: temp source still existed when fake threw");
            Assert(System.IO.File.ReadAllBytes(target).SequenceEqual(original),
                "Original restored after partial File.Replace failure");
            Assert(System.IO.Directory.GetFiles(ioDir, "*.bak").Length == 0,
                "Backup removed after partial replace rollback");
            Assert(System.IO.Directory.GetFiles(ioDir, "*.tmp").Length == 0,
                "Temporary file cleaned after partial replace failure");
        }
        finally
        {
            try { System.IO.Directory.Delete(ioDir, recursive: true); } catch { }
        }

        DisplayColorProfile.InvalidateCache();
    }
}
