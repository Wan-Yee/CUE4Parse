using System;
using CUE4Parse.FileProvider;

namespace CUE4Parse_Conversion.Relationships;

/// <summary>
/// Canonicalizes UE4 Pak and UE5 IoStore object paths into the same provider-fixed coordinate space
/// used by <see cref="Exporters.ExporterBase.ObjectPath"/> (<c>&lt;ProjectName&gt;/Content/.../Asset.ObjectName</c>).
/// </summary>
public static class AssetPathNormalizer
{
    public static string NormalizeObjectPath(string? rawPath, IFileProvider? provider = null, bool inferObjectNameFromLeaf = false) =>
        NormalizeObjectPath(rawPath, provider != null ? provider.FixPath : null, inferObjectNameFromLeaf);

    public static string NormalizeSoftObjectPath(string? rawPath, IFileProvider? provider = null) =>
        NormalizeObjectPath(rawPath, provider, inferObjectNameFromLeaf: true);

    public static string NormalizeSoftObjectPath(string? rawPath, Func<string, string>? fixPath) =>
        NormalizeObjectPath(rawPath, fixPath, inferObjectNameFromLeaf: true);

    public static string NormalizeObjectPath(string? rawPath, Func<string, string>? fixPath, bool inferObjectNameFromLeaf = false)
    {
        if (string.IsNullOrWhiteSpace(rawPath)) return string.Empty;

        var trimmed = rawPath.Trim().Replace('\\', '/');
        if (trimmed.Equals("None", StringComparison.OrdinalIgnoreCase)) return string.Empty;
        if (trimmed.StartsWith("/Script/", StringComparison.OrdinalIgnoreCase) ||
            trimmed.StartsWith("Script/", StringComparison.OrdinalIgnoreCase))
        {
            return string.Empty;
        }

        var colonIndex = trimmed.IndexOf(':');
        var assetPart = colonIndex > 0 ? trimmed[..colonIndex] : trimmed;
        var subPath = colonIndex > 0 ? trimmed[colonIndex..] : string.Empty;

        var lastSlash = assetPart.LastIndexOf('/');
        var dotAfterSlash = assetPart.IndexOf('.', lastSlash + 1);

        string packagePart;
        string? objectName;
        if (dotAfterSlash > 0)
        {
            packagePart = assetPart[..dotAfterSlash];
            var suffix = assetPart[(dotAfterSlash + 1)..];
            objectName = string.IsNullOrEmpty(suffix) || IsPackageFileExtension(suffix)
                ? null
                : suffix;
        }
        else
        {
            packagePart = assetPart;
            objectName = null;
        }

        if (string.IsNullOrWhiteSpace(packagePart)) return string.Empty;

        if (fixPath != null)
        {
            packagePart = ApplyFixPath(packagePart, fixPath);
        }
        else
        {
            packagePart = StripPackageExtension(packagePart);
        }

        if (string.IsNullOrWhiteSpace(packagePart)) return string.Empty;

        if (string.IsNullOrEmpty(objectName) && string.IsNullOrEmpty(subPath) && inferObjectNameFromLeaf)
        {
            var leaf = packagePart[(packagePart.LastIndexOf('/') + 1)..];
            if (!string.IsNullOrEmpty(leaf))
            {
                objectName = leaf;
            }
        }

        if (!string.IsNullOrEmpty(objectName))
        {
            return $"{packagePart}.{objectName}{subPath}";
        }

        return string.IsNullOrEmpty(subPath) ? packagePart : $"{packagePart}{subPath}";
    }

    public static bool IsPackageFileExtension(string? extension)
    {
        if (string.IsNullOrEmpty(extension)) return false;

        return extension.Equals("uasset", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals("umap", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals("upk", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals("uexp", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals("ubulk", StringComparison.OrdinalIgnoreCase) ||
               extension.Equals("uptnl", StringComparison.OrdinalIgnoreCase);
    }

    public static string StripPackageExtension(string path)
    {
        if (string.IsNullOrEmpty(path)) return string.Empty;

        var normalized = path.Replace('\\', '/');
        var lastSlash = normalized.LastIndexOf('/');
        var lastDot = normalized.LastIndexOf('.');
        if (lastDot > lastSlash && lastDot > 0)
        {
            var ext = normalized[(lastDot + 1)..];
            if (IsPackageFileExtension(ext))
            {
                return normalized[..lastDot];
            }
        }

        return normalized;
    }

    private static string ApplyFixPath(string packagePart, Func<string, string> fixPath)
    {
        try
        {
            var fixedPath = fixPath(packagePart);
            if (!string.IsNullOrWhiteSpace(fixedPath))
            {
                return StripPackageExtension(fixedPath.Trim().Replace('\\', '/'));
            }
        }
        catch
        {
            // Fall back to the normalized raw package path if a provider cannot resolve an exotic path.
        }

        return StripPackageExtension(packagePart);
    }
}
