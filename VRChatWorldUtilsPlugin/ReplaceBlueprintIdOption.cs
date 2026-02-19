using UABEANext4.AssetWorkspace;
using UABEANext4.Plugins;
using AssetsTools.NET.Extra;
using VRChatWorldUtilsPlugin.ViewModels.Dialogs;

namespace VRChatWorldUtilsPlugin;

public class ReplaceBlueprintIdOption : IUavPluginOption
{
    private const string PipelineManagerName = "PipelineManager";
    private const string PipelineManagerTypeName = "PipelineManager";
    private const uint TargetByteSize = 100;
    private const string TargetFieldName = "blueprintId";

    public string Name => "Replace Blueprint ID";
    public string Description => "Finds PipelineManager and replace blueprintId.";
    public UavPluginMode Options => UavPluginMode.Export;

    public bool SupportsSelection(Workspace workspace, UavPluginMode mode, IList<AssetInst> selection)
    {
        return true;
    }

    public async Task<bool> Execute(Workspace workspace, IUavPluginFunctions funcs, UavPluginMode mode, IList<AssetInst> selection)
    {
        var targetBundle = PluginAssetHelpers.GetTargetBundle(selection);

        var target = FindPipelineManagerAsset(workspace, targetBundle!);
        if (target == null)
        {
            await funcs.ShowMessageDialog(
                Name,
                $"No matching PipelineManager asset was found in bundle '{targetBundle!.name}'.");
            return false;
        }

        var baseField = workspace.GetBaseField(target)!;
        var blueprintIdField = baseField[TargetFieldName];
        var currentBlueprintId = blueprintIdField.AsString;
        var newBlueprintId = await funcs.ShowDialog(new NamedStringEditDialogViewModel(
            title: Name,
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
    private static AssetInst? FindPipelineManagerAsset(Workspace workspace, BundleFileInstance targetBundle)
    {
        foreach (var asset in PluginAssetHelpers.EnumerateLoadedMonoBehaviours(workspace))
        {
            if (asset.FileInstance.parentBundle != targetBundle)
                continue;
            if (asset.ByteSize != TargetByteSize)
                continue;
            if (asset.AssetName != PipelineManagerName)
                continue;
            if (!PluginAssetHelpers.IsMonoBehaviourOfClass(workspace, asset, PipelineManagerTypeName))
                continue;

            return asset;
        }

        return null;
    }
}
