using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using CUE4Parse.UE4.Assets.Exports.Animation;
using CUE4Parse_Conversion.Options;
using CUE4Parse_Conversion.Relationships;

namespace CUE4Parse_Conversion.Exporters;

/// <summary>
/// Shared naming helpers for grouped export modes ("By Model" / "By Skeleton").
/// Keeps folder names consistent between mesh exports, animation collection, and relationship manifests.
/// </summary>
public static class GroupedExportHelper
{
    public const string HaveSkeletonRoot = "Have_Skeleton";
    public const string NoSkeletonRoot = "No_Skeleton";
    public const string AnimationsFolder = "Animations";
    public const string UnknownSkeletonFolder = "Unknown_Skeleton";

    public static string SanitizeFolderName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return string.Empty;

        foreach (var c in Path.GetInvalidFileNameChars())
        {
            name = name.Replace(c, '_');
        }
        return name.Replace('/', '_').Replace('\\', '_').Trim();
    }

    public static string GetSkeletonFolderNameFromName(string? skeletonName)
    {
        var sanitized = SanitizeFolderName(skeletonName);
        return string.IsNullOrEmpty(sanitized) ? UnknownSkeletonFolder : sanitized;
    }

    public static string GetSkeletonFolderName(USkeleton? skeleton) =>
        GetSkeletonFolderNameFromName(skeleton?.Name);

    public static string GetSkeletonFolderNameFromPath(string? skeletonPath)
    {
        if (string.IsNullOrWhiteSpace(skeletonPath)) return UnknownSkeletonFolder;
        return GetSkeletonFolderNameFromName(AssetReferenceGraph.GetAssetName(skeletonPath));
    }

    /// <summary>Have_Skeleton/&lt;SkeletonName&gt;/Animations</summary>
    public static string GetSkeletonAnimationsFolder(USkeleton? skeleton) =>
        $"{HaveSkeletonRoot}/{GetSkeletonFolderName(skeleton)}/{AnimationsFolder}";

    /// <summary>Have_Skeleton/&lt;SkeletonName&gt;/Animations (resolved from a skeleton asset path).</summary>
    public static string GetSkeletonAnimationsFolderFromPath(string? skeletonPath) =>
        $"{HaveSkeletonRoot}/{GetSkeletonFolderNameFromPath(skeletonPath)}/{AnimationsFolder}";

    public static string GetShortHash(string value)
    {
        var bytes = SHA1.HashData(Encoding.UTF8.GetBytes(value ?? string.Empty));
        return Convert.ToHexString(bytes, 0, 4).ToLowerInvariant();
    }

    public static string GetSharedAnimationFileName(string? assetName, string assetPath)
    {
        var baseName = SanitizeFolderName(assetName);
        if (string.IsNullOrEmpty(baseName))
        {
            baseName = SanitizeFolderName(AssetReferenceGraph.GetAssetName(assetPath));
        }
        if (string.IsNullOrEmpty(baseName))
        {
            baseName = "Animation";
        }

        return $"{baseName}.{GetShortHash(assetPath)}";
    }

    /// <summary>
    /// Resolves the output folder for animations queued by relationship export.
    /// Aligns shared library and BySkeleton exports to <c>Have_Skeleton/&lt;Rig&gt;/Animations</c>
    /// so downstream AutoBatch scanners always discover the exported animations.
    /// </summary>
    public static string? GetRelationshipAnimationOutputFolder(string? skeletonPath, string? meshName, ExportOptions options)
    {
        if (options.UseSharedAnimationLibrary || options.ExportFolderMode == EExportFolderMode.BySkeleton)
        {
            return GetSkeletonAnimationsFolderFromPath(skeletonPath);
        }

        if (options.ExportFolderMode == EExportFolderMode.ByModel)
        {
            var sanitizedMesh = SanitizeFolderName(meshName);
            return string.IsNullOrEmpty(sanitizedMesh) ? null : sanitizedMesh;
        }

        return null;
    }

    /// <summary>
    /// Resolves the output file name override (without extension) for animations queued by relationship export.
    /// Uses <c>&lt;AnimName&gt;.&lt;shortHash&gt;</c> whenever animations are grouped into a shared skeleton folder
    /// to prevent cross-package filename collisions.
    /// </summary>
    public static string? GetRelationshipAnimationOutputFileName(string? animationName, string animationAssetPath, ExportOptions options)
    {
        if (options.UseSharedAnimationLibrary || options.ExportFolderMode == EExportFolderMode.BySkeleton)
        {
            return GetSharedAnimationFileName(animationName, animationAssetPath);
        }

        return null;
    }
}
