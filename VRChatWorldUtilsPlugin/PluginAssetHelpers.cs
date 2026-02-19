using AssetsTools.NET.Extra;
using UABEANext4.AssetWorkspace;

namespace VRChatWorldUtilsPlugin;

internal static class PluginAssetHelpers
{
    public static IEnumerable<AssetInst> EnumerateLoadedMonoBehaviours(Workspace workspace)
    {
        foreach (var wsItem in WorkspaceItem.GetAssetsFileWorkspaceItems(workspace.RootItems))
        {
            if (wsItem.Object is not AssetsFileInstance fileInst)
                continue;

            foreach (var rawInfo in fileInst.file.AssetInfos)
            {
                var asset = rawInfo as AssetInst ?? new AssetInst(fileInst, rawInfo);
                if (asset.Type == AssetClassID.MonoBehaviour)
                    yield return asset;
            }
        }
    }
}
