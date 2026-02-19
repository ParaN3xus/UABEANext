using UABEANext4.AssetWorkspace;
using UABEANext4.Plugins;
using AssetsTools.NET.Extra;
using VRChatWorldUtilsPlugin.ViewModels.Dialogs;

namespace VRChatWorldUtilsPlugin;

public class ModifyBlueprintIdOption : IUavPluginOption
{
    private const string TargetName = "PipelineManager";
    private const uint TargetByteSize = 100;
    private const string TargetFieldName = "blueprintId";

    public string Name => "Modify Blueprint ID";
    public string Description => "Finds PipelineManager and edits blueprintId.";
    public UavPluginMode Options => UavPluginMode.Export;

    public bool SupportsSelection(Workspace workspace, UavPluginMode mode, IList<AssetInst> selection)
    {
        if (mode != UavPluginMode.Export || selection.Count == 0)
            return false;

        var bundles = selection.Select(s => s.FileInstance.parentBundle).Distinct().ToList();
        return bundles.Count == 1 && bundles[0] != null;
    }

    public async Task<bool> Execute(Workspace workspace, IUavPluginFunctions funcs, UavPluginMode mode, IList<AssetInst> selection)
    {
        if (!TryGetTargetBundle(selection, out var targetBundle, out var targetBundleError))
        {
            await funcs.ShowMessageDialog("Modify Blueprint ID", targetBundleError);
            return false;
        }

        var target = FindPipelineManagerAsset(workspace, targetBundle!);
        if (target == null)
        {
            await funcs.ShowMessageDialog(
                "Modify Blueprint ID",
                $"No matching PipelineManager asset was found in bundle '{targetBundle!.name}'.");
            return false;
        }

        var baseField = workspace.GetBaseField(target)!;
        var blueprintIdField = baseField[TargetFieldName];
        var currentBlueprintId = blueprintIdField.AsString;
        var newBlueprintId = await funcs.ShowDialog(new NamedStringEditDialogViewModel(
            title: "Modify Blueprint ID",
            description: "Edit the blueprintId value.",
            fieldName: "blueprintId",
            value: currentBlueprintId,
            valueWatermark: "Enter new blueprintId..."
        ));
        if (newBlueprintId == null)
        {
            return false;
        }

        blueprintIdField.AsString = newBlueprintId;
        target.UpdateAssetDataAndRow(workspace, baseField);
        return true;
    }

    private static bool TryGetTargetBundle(IList<AssetInst> selection, out BundleFileInstance? bundle, out string error)
    {
        bundle = null;
        error = string.Empty;

        var bundles = selection
            .Select(s => s.FileInstance.parentBundle)
            .Distinct()
            .ToList();

        if (bundles.Count == 0 || bundles[0] == null)
        {
            error = "Selection is not from a bundle file.";
            return false;
        }

        if (bundles.Count != 1 || bundles.Any(b => b == null))
        {
            error = "Please select assets from exactly one bundle.";
            return false;
        }

        bundle = bundles[0];
        return true;
    }

    private static AssetInst? FindPipelineManagerAsset(Workspace workspace, BundleFileInstance targetBundle)
    {
        foreach (var asset in PluginAssetHelpers.EnumerateLoadedMonoBehaviours(workspace))
        {
            if (asset.FileInstance.parentBundle != targetBundle)
                continue;

            if (asset.ByteSize != TargetByteSize)
                continue;

            if (asset.AssetName != TargetName)
                continue;

            var baseField = workspace.GetBaseField(asset);
            if (baseField == null)
                continue;

            var nameField = baseField[TargetFieldName];
            if (nameField.IsDummy)
                continue;

            return asset;
        }

        return null;
    }
}
