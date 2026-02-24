using AssetsTools.NET;
using AssetsTools.NET.Extra;
using UABEANext4.AssetWorkspace;
using UABEANext4.Plugins;
using VRChatWorldUtilsPlugin.ViewModels.Dialogs;

namespace VRChatWorldUtilsPlugin;

public sealed class FixDwrBundlesOption : IUavPluginOption
{
    private const uint DefaultHeaderVersion = 7;
    private const string DefaultGenerationVersion = "5.x.x";
    private const string DefaultUnityVersion = "2019.4.31f1";
    private const string OutputSuffix = "_fixed";
    private const AssetBundleCompressionType FixedCompression = AssetBundleCompressionType.LZ4;

    public string Name => "Fix VRChat Bundle Header";
    public string Description => "Edits bundle header with custom versions.";
    public UavPluginMode Options => UavPluginMode.Export;

    public bool SupportsSelection(Workspace workspace, UavPluginMode mode, IList<AssetInst> selection)
    {
        return true;
    }

    public async Task<bool> Execute(Workspace workspace, IUavPluginFunctions funcs, UavPluginMode mode, IList<AssetInst> selection)
    {
        try
        {
            var targetBundle = Utils.GetTargetBundle(selection);
            string defaultOutputPath = BuildDefaultOutputPath(targetBundle.path, targetBundle.name);
            var dialogResult = await funcs.ShowDialog(new BundleHeaderFixDialogViewModel(
                title: Name,
                sourceBundleName: targetBundle.name,
                defaultHeaderVersion: DefaultHeaderVersion,
                defaultGenerationVersion: DefaultGenerationVersion,
                defaultUnityVersion: DefaultUnityVersion,
                defaultOutputPath: defaultOutputPath));
            if (dialogResult == null)
            {
                return false;
            }

            var bundleFile = targetBundle.file;
            string outputPath = dialogResult.OutputPath;

            bool blockDirAtEnd = (bundleFile.Header.FileStreamHeader.Flags & AssetBundleFSHeaderFlags.BlockAndDirAtEnd) != 0;

            // BundleFile.Write/Pack requires decompressed data reader.
            if (bundleFile.DataIsCompressed)
            {
                bundleFile = BundleHelper.UnpackBundle(bundleFile, freeOriginalStream: false);
                targetBundle.file = bundleFile;
            }

            bundleFile.Header.Version = dialogResult.HeaderVersion;
            bundleFile.Header.GenerationVersion = dialogResult.GenerationVersion;
            bundleFile.Header.EngineVersion = dialogResult.UnityVersion;

            workspace.SetProgressThreadSafe(0f, $"Compressing {targetBundle.name}...");
            await Task.Run(() =>
            {
                using var outputStream = File.Create(outputPath);
                var writer = new AssetsFileWriter(outputStream);
                bundleFile.Pack(
                    writer,
                    FixedCompression,
                    blockDirAtEnd: blockDirAtEnd,
                    progress: new WorkspaceCompressProgress(workspace, Path.GetFileName(outputPath)));
            });

            workspace.SetProgressThreadSafe(1f, $"Saved {Path.GetFileName(outputPath)}");
            await funcs.ShowMessageDialog(
                Name,
                $"Saved: {outputPath}\n");
            return true;
        }
        catch (Exception ex)
        {
            workspace.SetProgressThreadSafe(0f, "Bundle fix failed");
            await funcs.ShowMessageDialog(Name, ex.ToString());
            return false;
        }
    }

    private static string BuildDefaultOutputPath(string sourcePath, string sourceName)
    {
        string ext = Path.GetExtension(sourceName);
        string stem = Path.GetFileNameWithoutExtension(sourceName);
        string outputName = string.IsNullOrEmpty(ext)
            ? $"{sourceName}{OutputSuffix}"
            : $"{stem}{OutputSuffix}{ext}";
        string? directory = Path.GetDirectoryName(sourcePath);
        if (string.IsNullOrEmpty(directory))
            return outputName;

        return Path.Combine(directory, outputName);
    }

    private sealed class WorkspaceCompressProgress(Workspace workspace, string outputFileName) : IAssetBundleCompressProgress
    {
        private readonly Workspace _workspace = workspace;
        private readonly string _outputFileName = outputFileName;

        public void SetProgress(float progress)
        {
            if (progress < 0f)
                progress = 0f;
            else if (progress > 1f)
                progress = 1f;

            _workspace.SetProgressThreadSafe(progress, $"Compressing {_outputFileName} ({progress * 100f:0}%)");
        }
    }
}
