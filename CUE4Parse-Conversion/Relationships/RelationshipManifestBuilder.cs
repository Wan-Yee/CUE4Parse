using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CUE4Parse.FileProvider;
using CUE4Parse_Conversion.Exporters;

namespace CUE4Parse_Conversion.Relationships;

/// <summary>
/// Pure payload builders for FModel's existing relationship manifests (<c>Manifests/*.animmap.json</c>)
/// and normalized export file map (<c>Index/export_index.json</c>), without duplicating downstream AutoBatch indexes.
/// </summary>
public static class RelationshipManifestBuilder
{
    public const string ManifestSchemaVersion = "1.1";

    private static readonly string[] PreferredMeshExtensions = [".psk", ".pskx", ".gltf", ".glb", ".uemodel", ".usda"];
    private static readonly string[] PreferredAnimationExtensions = [".psa", ".ueanim", ".usda"];

    public static string? SelectPrimaryMeshFile(IReadOnlyList<string>? files) =>
        SelectByPreferredExtensions(files, PreferredMeshExtensions);

    public static string? SelectPrimaryAnimationFile(IReadOnlyList<string>? files) =>
        SelectByPreferredExtensions(files, PreferredAnimationExtensions);

    public static IReadOnlyDictionary<string, string[]> BuildExportedFileMap(
        string exportDirectory,
        IReadOnlyList<ExportResult> results,
        IFileProvider? provider = null)
    {
        var grouped = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        var seen = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var result in results)
        {
            if (!result.Success || result.DiskFilePaths == null) continue;

            var normalizedKey = AssetPathNormalizer.NormalizeObjectPath(result.ObjectPath, provider);
            if (string.IsNullOrEmpty(normalizedKey))
            {
                normalizedKey = result.ObjectPath.Replace('\\', '/');
            }

            if (!grouped.TryGetValue(normalizedKey, out var list))
            {
                list = [];
                grouped[normalizedKey] = list;
                seen[normalizedKey] = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            }

            var keySeen = seen[normalizedKey];
            foreach (var path in result.DiskFilePaths)
            {
                var relPath = ToRelativePosixPath(exportDirectory, path);
                if (!string.IsNullOrEmpty(relPath) && keySeen.Add(relPath))
                {
                    list.Add(relPath);
                }
            }
        }

        return grouped.ToDictionary(kvp => kvp.Key, kvp => kvp.Value.ToArray(), StringComparer.OrdinalIgnoreCase);
    }

    public static object BuildMeshManifest(
        SkeletalMeshProfile mesh,
        IReadOnlyList<MeshAnimationRelationship> relationships,
        AssetRelationshipIndex index,
        IReadOnlyDictionary<string, string[]> exportedFiles)
    {
        exportedFiles.TryGetValue(mesh.AssetPath, out var meshFiles);
        var exportedPskPath = SelectPrimaryMeshFile(meshFiles);
        var meshSkeletonGroup = string.IsNullOrWhiteSpace(mesh.SkeletonPath)
            ? null
            : GroupedExportHelper.GetSkeletonFolderNameFromPath(mesh.SkeletonPath);

        var records = relationships.Select(relationship =>
        {
            index.AnimationByPath.TryGetValue(relationship.AnimationAssetPath, out var animation);
            exportedFiles.TryGetValue(relationship.AnimationAssetPath, out var animFiles);
            var animSkeletonPath = animation?.SkeletonPath;
            var animSkeletonGroup = string.IsNullOrWhiteSpace(animSkeletonPath)
                ? null
                : GroupedExportHelper.GetSkeletonFolderNameFromPath(animSkeletonPath);

            return new
            {
                animation_asset_path = relationship.AnimationAssetPath,
                animation_name = animation?.AssetName ?? AssetReferenceGraph.GetAssetName(relationship.AnimationAssetPath),
                skeleton_asset_path = animSkeletonPath,
                skeleton_group = animSkeletonGroup,
                exported_psa_path = SelectPrimaryAnimationFile(animFiles),
                is_additive = animation?.IsAdditive ?? false,
                additive_anim_type = animation?.AdditiveAnimType,
                is_valid_additive = animation?.IsValidAdditive,
                is_broken_additive = animation?.IsBrokenAdditive ?? false,
                contains_additive_segment = animation?.ContainsAdditiveSegment ?? false,
                is_aim_offset_sample = animation?.IsAimOffsetSample ?? false,
                relationship_level = ToManifestLevel(relationship.RelationshipLevel),
                evidence = relationship.Evidence.Select(e => new
                {
                    type = e.Type,
                    source = e.Source,
                    target = e.Target,
                    detail = e.Detail,
                    is_inference = e.IsInference
                }).ToArray(),
                compatibility_status = relationship.CompatibilityStatus.ToString()
            };
        }).ToArray();

        return new
        {
            schema_version = ManifestSchemaVersion,
            mesh_asset_path = mesh.AssetPath,
            mesh_name = mesh.AssetName,
            exported_psk_path = exportedPskPath,
            skeleton_asset_path = mesh.SkeletonPath,
            skeleton_group = meshSkeletonGroup,
            direct_references = records.Where(x => x.relationship_level == "DIRECT_REFERENCE").ToArray(),
            strong_candidates = records.Where(x => x.relationship_level == "STRONG_CANDIDATE").ToArray(),
            weak_candidates = records.Where(x => x.relationship_level == "WEAK_CANDIDATE").ToArray(),
            skeleton_only = records.Where(x => x.relationship_level == "SKELETON_ONLY").ToArray(),
            unresolved = records.Where(x => x.relationship_level == "UNRESOLVED").ToArray(),
            index_version = ManifestSchemaVersion
        };
    }

    public static object[] BuildSkippedAnimationRecords(IReadOnlyList<AnimationExportAuditRecord>? auditRecords)
    {
        if (auditRecords == null || auditRecords.Count == 0) return [];

        return auditRecords
            .Where(r => r.Decision is not AnimationExportDecisionKind.Export
                     and not AnimationExportDecisionKind.DeduplicatedAlreadyQueued
                     and not AnimationExportDecisionKind.SkippedIncompatibleSkeleton)
            .Select(r => (object) new
            {
                mesh_asset_path = r.MeshAssetPath,
                animation_asset_path = r.AnimationAssetPath,
                animation_name = r.AnimationName,
                animation_type = r.AnimationType,
                skeleton_group = string.IsNullOrWhiteSpace(r.SkeletonPath)
                    ? null
                    : GroupedExportHelper.GetSkeletonFolderNameFromPath(r.SkeletonPath),
                relationship_level = ToManifestLevel(r.RelationshipLevel),
                decision = r.Decision.ToString(),
                reason = r.Reason
            })
            .ToArray();
    }

    public static string ToManifestLevel(MeshAnimationRelationshipLevel level) => level switch
    {
        MeshAnimationRelationshipLevel.DirectReference => "DIRECT_REFERENCE",
        MeshAnimationRelationshipLevel.StrongCandidate => "STRONG_CANDIDATE",
        MeshAnimationRelationshipLevel.WeakCandidate => "WEAK_CANDIDATE",
        MeshAnimationRelationshipLevel.SkeletonOnly => "SKELETON_ONLY",
        _ => "UNRESOLVED"
    };

    private static string? SelectByPreferredExtensions(IReadOnlyList<string>? files, string[] preferredExtensions)
    {
        if (files == null || files.Count == 0) return null;

        foreach (var ext in preferredExtensions)
        {
            var match = files.FirstOrDefault(path => path.EndsWith(ext, StringComparison.OrdinalIgnoreCase));
            if (match != null) return match;
        }

        return files[0];
    }

    private static string ToRelativePosixPath(string exportDirectory, string diskPath)
    {
        if (string.IsNullOrWhiteSpace(diskPath)) return string.Empty;
        var relative = Path.GetRelativePath(exportDirectory, diskPath).Replace('\\', '/');
        return relative.TrimStart('/');
    }
}
