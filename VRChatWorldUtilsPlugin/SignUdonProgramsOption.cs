using AssetsTools.NET;
using AssetsTools.NET.Extra;
using UABEANext4.AssetWorkspace;
using UABEANext4.Plugins;
using UABEANext4.ViewModels.Dialogs;

namespace VRChatWorldUtilsPlugin;

public class SignUdonProgramsOption : IUavPluginOption
{
    private const string SerializedUdonProgramTypeName = "SerializedUdonProgramAsset";
    private static readonly uint[] Crc32Table = BuildCrc32Table();

    public string Name => "Sign Udon Programs";
    public string Description => "Scans Udon program assets and re-signs them.";
    public UavPluginMode Options => UavPluginMode.Export;

    public bool SupportsSelection(Workspace workspace, UavPluginMode mode, IList<AssetInst> selection)
    {
        return true;
    }

    public async Task<bool> Execute(Workspace workspace, IUavPluginFunctions funcs, UavPluginMode mode, IList<AssetInst> selection)
    {
        try
        {
            await SignUdonPrograms(workspace, funcs, selection);
            return true;
        }
        catch (Exception ex)
        {
            await funcs.ShowMessageDialog(Name, ex.ToString());
            return false;
        }
    }

    private async Task SignUdonPrograms(Workspace workspace, IUavPluginFunctions funcs, IList<AssetInst> selection)
    {
        var targetBundle = PluginAssetHelpers.GetTargetBundle(selection);
        var candidates = PluginAssetHelpers
            .EnumerateLoadedMonoBehaviours(workspace)
            .Where(asset => asset.FileInstance.parentBundle == targetBundle)
            .Where(asset => PluginAssetHelpers.IsMonoBehaviourOfClass(workspace, asset, SerializedUdonProgramTypeName))
            .Select(asset => new
            {
                Asset = asset,
                BaseField = workspace.GetBaseField(asset)
            })
            .Where(x => x.BaseField != null)
            .Select(x => new
            {
                x.Asset,
                BaseField = x.BaseField!
            })
            .ToList();

        if (candidates.Count == 0)
            throw new InvalidOperationException($"No {SerializedUdonProgramTypeName} assets were found in bundle '{targetBundle.name}'.");

        var (signingKey, verifyKey) = VrcFastCrypto.GenerateSigningKey();
        string verifyKeyBase64 = Convert.ToBase64String(verifyKey);
        string signingKeyBase64 = Convert.ToBase64String(signingKey);

        int updatedCount = 0;

        foreach (var item in candidates)
        {
            Console.WriteLine(item.Asset.AssetName);

            byte[] programBytes = PluginAssetHelpers.ReadArrayOfByteField(item.BaseField["serializedProgramCompressedBytes.Array"]);
            byte[] signatureBytes = VrcFastCrypto.SignMessage(signingKey, programBytes);

            PluginAssetHelpers.WriteByteArrayToField(item.BaseField["serializedSignature.Array"], signatureBytes);

            item.Asset.UpdateAssetDataAndRow(workspace, item.BaseField);
            updatedCount++;
        }

        string? worldSignatureBase64 = null;
        uint worldCrc = 0;

        var savePrompt = new MessageBoxViewModel(
                        Name,
                        $"Re-signed {updatedCount} asset(s) in '{targetBundle.name}'.\n\nSave this bundle now and compute world signature?",
                        MessageBoxType.YesNo);

        var saveResult = await funcs.ShowDialog(savePrompt);
        if (saveResult == MessageBoxResult.Yes)
        {
            var bundleItem = workspace.FindWorkspaceItemByInstance(targetBundle)!;
            var (saved, failed) = await workspace.Save(bundleItem);
            if (failed || !saved)
            {
                throw new Exception("Failed to save bundle!");
            }
            worldCrc = ComputeBundleRuntimeCrc(targetBundle.file);
            worldSignatureBase64 = BuildWorldSignature(worldCrc, verifyKey);
        }

        await funcs.ShowMessageDialog(
            Name,
            $"CRC: 0x{worldCrc:X8}\n" +
            $"SigningKey: {signingKeyBase64}\n" +
            $"VerifyKey: {verifyKeyBase64}\n" +
            $"Signature: {worldSignatureBase64}"
        );
        return;
    }

    #region CRC
    private static uint ComputeBundleRuntimeCrc(AssetBundleFile bundleFile)
    {
        AssetBundleFile? tempUnpackedBundle = null;
        try
        {
            var crcSourceBundle = bundleFile;
            if (bundleFile.DataIsCompressed)
            {
                tempUnpackedBundle = BundleHelper.UnpackBundle(bundleFile, freeOriginalStream: false);
                crcSourceBundle = tempUnpackedBundle;
            }

            long dataLength = crcSourceBundle.BlockAndDirInfo.BlockInfos.Sum(b => (long)b.DecompressedSize);
            var reader = crcSourceBundle.DataReader;
            long originalPos = reader.Position;
            try
            {
                reader.Position = 0;
                uint state = 0xFFFFFFFF;

                const int chunkSize = 0x8000;
                long consumed = 0;
                while (consumed < dataLength)
                {
                    int toRead = (int)Math.Min(chunkSize, dataLength - consumed);
                    byte[] bytes = reader.ReadBytes(toRead);
                    if (bytes.Length != toRead)
                        throw new InvalidOperationException($"Unexpected end of bundle data stream at 0x{consumed:X}.");

                    state = Crc32Feed(state, bytes);
                    consumed += toRead;
                }

                return ~state;
            }
            finally
            {
                reader.Position = originalPos;
            }
        }
        finally
        {
            tempUnpackedBundle?.Close();
        }
    }

    private static string BuildWorldSignature(uint num, byte[] verifyKey)
    {
        List<byte> list =
        [
            0,
            (byte)(num & 0xFF),
            (byte)((num >> 8) & 0xFF),
            (byte)((num >> 16) & 0xFF),
            (byte)((num >> 24) & 0xFF),
            .. verifyKey,
        ];
        return Convert.ToBase64String(list.ToArray());
    }

    private static uint[] BuildCrc32Table()
    {
        const uint poly = 0xEDB88320;
        uint[] table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint c = i;
            for (int j = 0; j < 8; j++)
                c = (c & 1) != 0 ? (c >> 1) ^ poly : c >> 1;
            table[i] = c;
        }
        return table;
    }

    private static uint Crc32Feed(uint crc, byte[] data)
    {
        for (int i = 0; i < data.Length; i++)
            crc = Crc32Table[(crc ^ data[i]) & 0xFF] ^ (crc >> 8);
        return crc;
    }
    #endregion
}
