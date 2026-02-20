using AssetsTools.NET;
using UABEANext4.AssetWorkspace;
using UABEANext4.Plugins;
using UABEANext4.ViewModels.Dialogs;

namespace VRChatWorldUtilsPlugin;

public class SignUdonProgramsOption : IUavPluginOption
{
    private const string SerializedUdonProgramTypeName = "SerializedUdonProgramAsset";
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
        var targetBundle = Utils.GetTargetBundle(selection);
        var candidates = Utils
            .EnumerateLoadedMonoBehaviours(workspace)
            .Where(asset => asset.FileInstance.parentBundle == targetBundle)
            .Where(asset => Utils.IsMonoBehaviourOfClass(workspace, asset, SerializedUdonProgramTypeName))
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

        var signableCandidates = candidates
            .Where(c => !c.BaseField["serializedSignature.Array"].IsDummy)
            .ToList();
        int skippedCount = candidates.Count - signableCandidates.Count;

        if (signableCandidates.Count == 0)
        {
            await funcs.ShowMessageDialog(
                Name,
                $"Detected legacy SerializedUdonProgram format in '{targetBundle.name}'.\n" +
                $"Field 'serializedSignature.Array' is missing on all {candidates.Count} asset(s), so signing is not required.\n" +
                "Operation skipped.");
            return;
        }

        var (signingKey, verifyKey) = VrcFastCrypto.GenerateSigningKey();
        string verifyKeyBase64 = Convert.ToBase64String(verifyKey);
        string signingKeyBase64 = Convert.ToBase64String(signingKey);

        int updatedCount = 0;

        foreach (var item in signableCandidates)
        {
            byte[] programBytes = Utils.ReadByteArrayField(item.BaseField["serializedProgramCompressedBytes.Array"]);
            byte[] signatureBytes = VrcFastCrypto.SignMessage(signingKey, programBytes);
            Utils.WriteByteArrayToField(item.BaseField["serializedSignature.Array"], signatureBytes);

            item.Asset.UpdateAssetDataAndRow(workspace, item.BaseField);
            updatedCount++;
        }

        string? worldSignatureBase64 = null;
        uint worldCrc = 0;

        var savePrompt = new MessageBoxViewModel(
                        Name,
                        $"Re-signed {updatedCount} asset(s) in '{targetBundle.name}'.\n" +
                        $"Skipped {skippedCount} asset(s) missing 'serializedSignature.Array'.\n\n" +
                        "Save this bundle now and compute world signature?",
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
            worldCrc = Utils.ComputeBundleRuntimeCrc(targetBundle.file);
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
}
