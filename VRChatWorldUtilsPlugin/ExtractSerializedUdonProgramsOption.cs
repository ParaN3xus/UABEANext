using AssetsTools.NET;
using UABEANext4.AssetWorkspace;
using UABEANext4.Plugins;
using VRChatWorldUtilsPlugin.ViewModels.Dialogs;

namespace VRChatWorldUtilsPlugin;

public class ExtractSerializedUdonProgramsOption : IUavPluginOption
{
    private const string SerializedUdonProgramTypeName = "SerializedUdonProgramAsset";
    private const string OutputFolderName = "extracted_programs";

    public string Name => "Extract Serialized Udon Programs";
    public string Description => "Extracts serializedProgramCompressedBytes.Array, gunzips it, and writes base64 files.";
    public UavPluginMode Options => UavPluginMode.Export;

    public bool SupportsSelection(Workspace workspace, UavPluginMode mode, IList<AssetInst> selection)
    {
        return true;
    }

    public async Task<bool> Execute(Workspace workspace, IUavPluginFunctions funcs, UavPluginMode mode, IList<AssetInst> selection)
    {
        return await ExtractPrograms(workspace, funcs, selection);
    }

    private async Task<bool> ExtractPrograms(Workspace workspace, IUavPluginFunctions funcs, IList<AssetInst> selection)
    {
        try
        {
            return await ExtractProgramsCore(workspace, funcs, selection);
        }
        catch (Exception ex)
        {
            await funcs.ShowMessageDialog(Name, ex.ToString());
            return false;
        }
    }

    private async Task<bool> ExtractProgramsCore(Workspace workspace, IUavPluginFunctions funcs, IList<AssetInst> selection)
    {
        var targetBundle = Utils.GetTargetBundle(selection);
        string defaultOutputDir = BuildDefaultOutputDir(targetBundle.path);

        string? outputDir = await funcs.ShowDialog(new NamedStringEditDialogViewModel(
            title: Name,
            description: "Choose output directory for extracted .b64 files.",
            fieldName: "Output Directory",
            value: defaultOutputDir,
            valueWatermark: "Enter output directory path...",
            confirmButtonText: "Extract"));
        if (outputDir == null)
            return false;
        outputDir = outputDir.Trim();
        if (string.IsNullOrWhiteSpace(outputDir))
            outputDir = defaultOutputDir;

        Directory.CreateDirectory(outputDir);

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

        int extractedCount = 0;
        int failedCount = 0;

        for (int i = 0; i < candidates.Count; i++)
        {
            var item = candidates[i];
            float progress = (float)i / candidates.Count;
            workspace.SetProgressThreadSafe(progress, $"Extracting {item.Asset.DisplayName} ({i + 1}/{candidates.Count})");

            try
            {
                var compressedField = item.BaseField["serializedProgramCompressedBytes.Array"];
                if (compressedField.IsDummy)
                {
                    failedCount++;
                    continue;
                }

                byte[] compressedBytes = Utils.ReadByteArrayField(compressedField);
                if (compressedBytes.Length == 0)
                {
                    failedCount++;
                    continue;
                }

                byte[] rawBytes = Utils.DecompressGzip(compressedBytes);
                string base64 = Convert.ToBase64String(rawBytes);
                string assetName = item.Asset.AssetName
                    ?? throw new InvalidOperationException("Asset name is null.");
                string outputPath = Path.Combine(outputDir, $"{assetName}.b64");
                File.WriteAllText(outputPath, base64);
                extractedCount++;
            }
            catch
            {
                failedCount++;
            }
        }

        workspace.SetProgressThreadSafe(1f, $"Extraction finished ({extractedCount}/{candidates.Count})");

        await funcs.ShowMessageDialog(
            Name,
            $"Bundle: {targetBundle.name}\n" +
            $"Output Directory: {outputDir}\n" +
            $"Extracted: {extractedCount}\n" +
            $"Failed: {failedCount}");

        return true;
    }

    private static string BuildDefaultOutputDir(string bundlePath)
    {
        string? bundleDir = Path.GetDirectoryName(bundlePath);
        if (string.IsNullOrWhiteSpace(bundleDir))
            return OutputFolderName;

        return Path.Combine(bundleDir, OutputFolderName);
    }
}
