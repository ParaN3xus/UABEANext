using AssetsTools.NET;
using System.IO.Compression;
using UABEANext4.AssetWorkspace;
using UABEANext4.Plugins;
using VRChatWorldUtilsPlugin.ViewModels.Dialogs;

namespace VRChatWorldUtilsPlugin;

public class UdonSerializedAssetEditor : IUavPluginOption
{
    private const string SerializedUdonProgramAssetClassName = "SerializedUdonProgramAsset";
    private const string UdonBehaviourClassName = "UdonBehaviour";

    public static string StaticName => "Udon Serialized Asset Editor";
    public string Name => StaticName;
    public string Description => "Edit Udon serialized assets.";
    public UavPluginMode Options => UavPluginMode.Export;

    public bool SupportsSelection(Workspace workspace, UavPluginMode mode, IList<AssetInst> selection)
    {
        if (mode != UavPluginMode.Export || selection.Count != 1)
            return false;

        var asset = selection[0];
        return PluginAssetHelpers.IsMonoBehaviourOfClass(workspace, asset, SerializedUdonProgramAssetClassName) ||
               PluginAssetHelpers.IsMonoBehaviourOfClass(workspace, asset, UdonBehaviourClassName);
    }

    public async Task<bool> Execute(Workspace workspace, IUavPluginFunctions funcs, UavPluginMode mode, IList<AssetInst> selection)
    {
        try
        {
            await EditUdonSerializedAsset(workspace, funcs, selection);
            return true;
        }
        catch (Exception ex)
        {
            await funcs.ShowMessageDialog(Name, ex.ToString());
            return false;
        }
    }

    private static async Task EditUdonSerializedAsset(Workspace workspace, IUavPluginFunctions funcs, IList<AssetInst> selection)
    {
        var asset = selection[0];
        var baseField = workspace.GetBaseField(asset)
            ?? throw new InvalidOperationException("Failed to read selected asset data.");

        byte[] odinBytes;
        AssetTypeValueField fieldToUpdate;
        bool writeCompressedBytes;

        if (PluginAssetHelpers.IsMonoBehaviourOfClass(workspace, asset, SerializedUdonProgramAssetClassName))
        {
            var compressedProgramField = baseField["serializedProgramCompressedBytes.Array"];
            byte[] compressedBytes = PluginAssetHelpers.ReadArrayOfByteField(compressedProgramField);
            odinBytes = DecompressGzip(compressedBytes);
            fieldToUpdate = compressedProgramField;
            writeCompressedBytes = true;
        }
        else if (PluginAssetHelpers.IsMonoBehaviourOfClass(workspace, asset, UdonBehaviourClassName))
        {
            var publicVarsField = baseField["serializedPublicVariablesBytesString"];
            string base64 = publicVarsField.AsString;
            odinBytes = Convert.FromBase64String(base64);
            fieldToUpdate = publicVarsField;
            writeCompressedBytes = false;
        }
        else
        {
            throw new InvalidOperationException("Unsupported asset type.");
        }

        var entries = OdinBinaryInspector.ParseBytes(odinBytes);
        var patchedBytes = await funcs.ShowDialog(new UdonSerializedAssetEditorDialogViewModel(
            assetName: asset.DisplayName,
            originalBytes: odinBytes,
            entries: entries));

        if (patchedBytes == null)
            return;

        if (patchedBytes.AsSpan().SequenceEqual(odinBytes))
            return;

        if (writeCompressedBytes)
        {
            byte[] compressedBytes = CompressGzip(patchedBytes);
            PluginAssetHelpers.WriteByteArrayToField(fieldToUpdate, compressedBytes);
        }
        else
        {
            fieldToUpdate.AsString = Convert.ToBase64String(patchedBytes);
        }

        asset.UpdateAssetDataAndRow(workspace, baseField);
    }

    private static byte[] DecompressGzip(byte[]? compressedBytes)
    {
        if (compressedBytes == null || compressedBytes.Length == 0)
            throw new InvalidOperationException("Compressed payload is empty.");

        try
        {
            using var input = new MemoryStream(compressedBytes);
            using var gzip = new GZipStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            gzip.CopyTo(output);

            byte[] decompressedBytes = output.ToArray();
            if (decompressedBytes.Length == 0)
                throw new InvalidOperationException("Decompressed payload is empty.");

            return decompressedBytes;
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Failed to decompress gzip payload: {ex.Message}", ex);
        }
    }

    private static byte[] CompressGzip(byte[]? inputBytes)
    {
        if (inputBytes == null)
            throw new InvalidOperationException("Input payload is null.");

        try
        {
            using var output = new MemoryStream();
            using (var gzip = new GZipStream(output, CompressionLevel.Optimal, leaveOpen: true))
            {
                gzip.Write(inputBytes, 0, inputBytes.Length);
            }

            return output.ToArray();
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Failed to gzip payload: {ex.Message}", ex);
        }
    }
}
