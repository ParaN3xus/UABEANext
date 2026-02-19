using AssetsTools.NET.Extra;
using UABEANext4.AssetWorkspace;

namespace VRChatWorldUtilsPlugin;

internal static class PluginAssetHelpers
{
    public static bool IsMonoBehaviourOfClass(Workspace workspace, AssetInst asset, string className)
    {
        if (asset.Type != AssetClassID.MonoBehaviour)
            return false;

        if (string.IsNullOrWhiteSpace(className))
            return false;

        if (!TryGetMonoBehaviourScriptIndex(asset, out var scriptIndex))
            return false;

        if (TryGetTypeTreeRootClassName(asset, scriptIndex, out var typeTreeClassName) &&
            string.Equals(typeTreeClassName, className, StringComparison.Ordinal))
        {
            return true;
        }

        if (TryGetMonoScriptClassName(workspace, asset, scriptIndex, out var monoScriptClassName) &&
            string.Equals(monoScriptClassName, className, StringComparison.Ordinal))
        {
            return true;
        }

        return false;
    }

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

    private static bool TryGetMonoBehaviourScriptIndex(AssetInst asset, out ushort scriptIndex)
    {
        scriptIndex = ushort.MaxValue;
        try
        {
            scriptIndex = asset.GetScriptIndex(asset.FileInstance.file);
        }
        catch
        {
            return false;
        }

        return scriptIndex != ushort.MaxValue;
    }

    private static bool TryGetTypeTreeRootClassName(AssetInst asset, ushort scriptIndex, out string className)
    {
        className = string.Empty;
        var ttType = asset.FileInstance.file.Metadata.FindTypeTreeTypeByID((int)AssetClassID.MonoBehaviour, scriptIndex);
        if (ttType == null || ttType.Nodes.Count == 0 || ttType.StringBufferBytes == null)
            return false;

        string rootTypeName = ttType.Nodes[0].GetTypeString(ttType.StringBufferBytes);
        if (string.IsNullOrEmpty(rootTypeName) || string.Equals(rootTypeName, "MonoBehaviour", StringComparison.Ordinal))
            return false;

        className = rootTypeName;
        return true;
    }

    private static bool TryGetMonoScriptClassName(Workspace workspace, AssetInst asset, ushort scriptIndex, out string className)
    {
        className = string.Empty;
        var scriptInfo = AssetHelper.GetAssetsFileScriptInfo(workspace.Manager, asset.FileInstance, scriptIndex);
        if (scriptInfo == null || string.IsNullOrEmpty(scriptInfo.ClassName))
            return false;

        className = scriptInfo.ClassName;
        return true;
    }
}
