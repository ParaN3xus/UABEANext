using UABEANext4.AssetWorkspace;
using UABEANext4.Plugins;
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
        return mode == UavPluginMode.Export && selection.Count > 0;
    }

    public async Task<bool> Execute(Workspace workspace, IUavPluginFunctions funcs, UavPluginMode mode, IList<AssetInst> selection)
    {
        var target = FindPipelineManagerAsset(workspace);
        if (target == null)
        {
            await funcs.ShowMessageDialog("Modify Blueprint ID", "No matching PipelineManager asset was found.");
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

    private static AssetInst? FindPipelineManagerAsset(Workspace workspace)
    {
        foreach (var asset in PluginAssetHelpers.EnumerateLoadedMonoBehaviours(workspace))
        {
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
