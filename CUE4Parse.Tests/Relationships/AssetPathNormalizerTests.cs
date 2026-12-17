using System;
using CUE4Parse_Conversion.Relationships;

namespace CUE4Parse.Tests.Relationships;

public class AssetPathNormalizerTests
{
    private static string SimulateProviderFixPath(string path)
    {
        path = path.Replace('\\', '/');
        if (path.Length > 0 && path[0] == '/') path = path[1..];

        var lastPart = path[(path.LastIndexOf('/') + 1)..];
        if (lastPart.Contains('.'))
        {
            var before = lastPart[..lastPart.IndexOf('.')];
            var after = lastPart[(lastPart.IndexOf('.') + 1)..];
            if (string.Equals(before, after, StringComparison.Ordinal))
            {
                path = path[..(path.LastIndexOf('/') + 1)] + before;
            }
        }
        if (path[^1] != '/' && !lastPart.Contains('.'))
        {
            path += ".uasset";
        }

        var slash = path.IndexOf('/');
        var root = slash > 0 ? path[..slash] : path;
        var tree = slash > 0 ? path[(slash + 1)..] : string.Empty;

        if (root.Equals("Game", StringComparison.OrdinalIgnoreCase))
        {
            return $"MyGame/Content/{tree}";
        }
        if (root.Equals("Engine", StringComparison.OrdinalIgnoreCase))
        {
            return $"Engine/Content/{tree}";
        }
        if (root.Equals("MyPlugin", StringComparison.OrdinalIgnoreCase))
        {
            return $"MyGame/Plugins/MyPlugin/Content/{tree}";
        }

        return path;
    }

    [Fact]
    public void Ue5IoStoreAndUe4PakPathsNormalizeToSameCoordinateSpace()
    {
        var ue5IoStorePath = AssetPathNormalizer.NormalizeObjectPath("/Game/Characters/Hero/SK_Hero.SK_Hero", SimulateProviderFixPath);
        var ue4PakPath = AssetPathNormalizer.NormalizeObjectPath("MyGame/Content/Characters/Hero/SK_Hero.SK_Hero", SimulateProviderFixPath);
        var windowsSlashes = AssetPathNormalizer.NormalizeObjectPath("MyGame\\Content\\Characters\\Hero\\SK_Hero.SK_Hero", SimulateProviderFixPath);

        Assert.Equal("MyGame/Content/Characters/Hero/SK_Hero.SK_Hero", ue5IoStorePath);
        Assert.Equal(ue5IoStorePath, ue4PakPath);
        Assert.Equal(ue5IoStorePath, windowsSlashes);
    }

    [Fact]
    public void SoftObjectPathMatchesLoadedAssetPathAcrossUe4AndUe5()
    {
        var withObjectName = AssetPathNormalizer.NormalizeSoftObjectPath("/Game/Animations/Hero/A_Run.A_Run", SimulateProviderFixPath);
        var withoutObjectName = AssetPathNormalizer.NormalizeSoftObjectPath("/Game/Animations/Hero/A_Run", SimulateProviderFixPath);
        var loadedExport = AssetPathNormalizer.NormalizeObjectPath("MyGame/Content/Animations/Hero/A_Run.A_Run", SimulateProviderFixPath);

        Assert.Equal("MyGame/Content/Animations/Hero/A_Run.A_Run", withObjectName);
        Assert.Equal(loadedExport, withObjectName);
        Assert.Equal(loadedExport, withoutObjectName);
    }

    [Fact]
    public void PreservesBlueprintGeneratedClassSubobjectsPluginAndDottedFolders()
    {
        var bpClass = AssetPathNormalizer.NormalizeObjectPath("/Game/BP/BP_Hero.BP_Hero_C", SimulateProviderFixPath);
        var subObj = AssetPathNormalizer.NormalizeObjectPath("/Game/BP/BP_Hero.BP_Hero_C:Mesh_GEN_VARIABLE", SimulateProviderFixPath);
        var plugin = AssetPathNormalizer.NormalizeObjectPath("/MyPlugin/Anims/A_Idle.A_Idle", SimulateProviderFixPath);
        var dottedDir = AssetPathNormalizer.NormalizeObjectPath("/Game/Ver1.2/Hero/SK_Hero.SK_Hero", SimulateProviderFixPath);

        Assert.Equal("MyGame/Content/BP/BP_Hero.BP_Hero_C", bpClass);
        Assert.Equal("MyGame/Content/BP/BP_Hero.BP_Hero_C:Mesh_GEN_VARIABLE", subObj);
        Assert.Equal("MyGame/Plugins/MyPlugin/Content/Anims/A_Idle.A_Idle", plugin);
        Assert.Equal("MyGame/Content/Ver1.2/Hero/SK_Hero.SK_Hero", dottedDir);
    }

    [Fact]
    public void FiltersOutScriptAndEmptyPaths()
    {
        Assert.Equal(string.Empty, AssetPathNormalizer.NormalizeObjectPath("/Script/Engine.SkeletalMesh", SimulateProviderFixPath));
        Assert.Equal(string.Empty, AssetPathNormalizer.NormalizeObjectPath("None", SimulateProviderFixPath));
        Assert.Equal(string.Empty, AssetPathNormalizer.NormalizeObjectPath("", SimulateProviderFixPath));
        Assert.Equal(string.Empty, AssetPathNormalizer.NormalizeObjectPath(null, SimulateProviderFixPath));
    }

    [Fact]
    public void StripsPackageExtensionsWithoutInventingObjectNameForPackagePaths()
    {
        var packageOnly = AssetPathNormalizer.NormalizeObjectPath("MyGame/Content/Maps/Main.umap", SimulateProviderFixPath);
        Assert.Equal("MyGame/Content/Maps/Main", packageOnly);
    }
}
