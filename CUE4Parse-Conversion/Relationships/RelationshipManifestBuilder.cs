using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using CUE4Parse.FileProvider;
using CUE4Parse_Conversion.Exporters;
using CUE4Parse_Conversion.Options;

namespace CUE4Parse_Conversion.Relationships;

/// <summary>
/// Pure payload builders for relationship manifests, shared animation reverse indexes,
/// and delivery/audit manifests aligned with downstream AutoBatch join keys.
/// </summary>
public static class RelationshipManifestBuilder
{
    public const string ManifestSchemaVersion = "1.1";
    public const string SharedAnimationsSchemaVersion = "1.0";
    public const string DeliveryManifestSchemaVersion = "1.0";

    private static readonly string[] PreferredMeshExtensions = [".psk", ".pskx", ".gltf", ".glb", ".uemodel", ".usda"];
    private static readonly string[] PreferredAnimationExtensions = [".psa", ".ueanim", ".usda"];

    /// <summary>
    /// Computes the deterministic lowercase SHA-256 asset ID from a POSIX path relative to the export root,
    /// matching AutoBatch <c>psk_pipeline.py::_stable_asset_id</c>.
    /// </summary>
    public static string? ComputeAssetId(string? exportedPskPath)
    {
        if (string.IsNullOrWhiteSpace(exportedPskPath)) return null;
        var normalized = exportedPskPath.Replace('\\', '/').TrimStart('/');
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(normalized.ToLowerInvariant()));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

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
        var assetId = ComputeAssetId(exportedPskPath);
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
            asset_id = assetId,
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

    public static object BuildSharedAnimationsIndex(
        AssetRelationshipIndex index,
        IReadOnlyDictionary<string, IReadOnlyList<MeshAnimationRelationship>> relationshipsByMesh,
        IReadOnlyDictionary<string, string[]> exportedFiles)
    {
        var meshesByAnimation = new Dictionary<string, List<(SkeletalMeshProfile Mesh, MeshAnimationRelationship Relationship)>>(StringComparer.OrdinalIgnoreCase);

        foreach (var (meshPath, relationships) in relationshipsByMesh)
        {
            if (!index.SkeletalMeshByPath.TryGetValue(meshPath, out var mesh)) continue;

            foreach (var relationship in relationships)
            {
                if (relationship.CompatibilityStatus != MeshAnimationCompatibilityStatus.Compatible) continue;

                if (!meshesByAnimation.TryGetValue(relationship.AnimationAssetPath, out var list))
                {
                    list = [];
                    meshesByAnimation[relationship.AnimationAssetPath] = list;
                }
                list.Add((mesh, relationship));
            }
        }

        var animationKeys = new HashSet<string>(meshesByAnimation.Keys, StringComparer.OrdinalIgnoreCase);
        foreach (var animation in index.Animations)
        {
            if (exportedFiles.ContainsKey(animation.AssetPath))
            {
                animationKeys.Add(animation.AssetPath);
            }
        }

        var records = new List<(string PsaPath, object Record)>();
        foreach (var animationPath in animationKeys)
        {
            if (!exportedFiles.TryGetValue(animationPath, out var animFiles)) continue;
            var psaPath = SelectPrimaryAnimationFile(animFiles);
            if (string.IsNullOrWhiteSpace(psaPath)) continue;

            index.AnimationByPath.TryGetValue(animationPath, out var metadata);
            var skeletonPath = metadata?.SkeletonPath;
            var skeletonId = GroupedExportHelper.GetSkeletonFolderNameFromPath(skeletonPath);
            var animName = metadata?.AssetName ?? AssetReferenceGraph.GetAssetName(animationPath);

            var associatedMeshes = meshesByAnimation.TryGetValue(animationPath, out var linked)
                ? linked
                    .OrderBy(x => x.Mesh.AssetPath, StringComparer.OrdinalIgnoreCase)
                    .Select(x =>
                    {
                        exportedFiles.TryGetValue(x.Mesh.AssetPath, out var meshFiles);
                        var exportedPskPath = SelectPrimaryMeshFile(meshFiles);
                        return new
                        {
                            mesh_asset_path = x.Mesh.AssetPath,
                            mesh_name = x.Mesh.AssetName,
                            exported_psk_path = exportedPskPath,
                            asset_id = ComputeAssetId(exportedPskPath),
                            relationship_level = ToManifestLevel(x.Relationship.RelationshipLevel),
                            compatibility_status = x.Relationship.CompatibilityStatus.ToString()
                        };
                    })
                    .ToArray()
                : [];

            records.Add((psaPath, new
            {
                psa_path = psaPath,
                skeleton_id = skeletonId,
                skeleton_asset_path = skeletonPath,
                animation_asset_path = animationPath,
                animation_name = animName,
                animation_type = metadata?.AssetType ?? string.Empty,
                short_hash = GroupedExportHelper.GetShortHash(animationPath),
                associated_meshes = associatedMeshes
            }));
        }

        var ordered = records
            .OrderBy(x => x.PsaPath, StringComparer.OrdinalIgnoreCase)
            .Select(x => x.Record)
            .ToArray();

        return new
        {
            schema_version = SharedAnimationsSchemaVersion,
            record_count = ordered.Length,
            animations = ordered
        };
    }

    public static object BuildDeliveryManifest(
        ExportOptions options,
        AssetRelationshipIndex index,
        IReadOnlyDictionary<string, IReadOnlyList<MeshAnimationRelationship>> relationshipsByMesh,
        IReadOnlyList<ExportResult> results,
        IReadOnlyDictionary<string, string[]> exportedFiles,
        IReadOnlyList<AnimationExportAuditRecord>? auditRecords = null,
        DateTimeOffset? generatedAtUtc = null)
    {
        var audit = auditRecords ?? [];

        var exportedMeshes = relationshipsByMesh.Keys
            .OrderBy(path => path, StringComparer.OrdinalIgnoreCase)
            .Select(meshPath =>
            {
                index.SkeletalMeshByPath.TryGetValue(meshPath, out var mesh);
                exportedFiles.TryGetValue(meshPath, out var meshFiles);
                var exportedPskPath = SelectPrimaryMeshFile(meshFiles);
                var skeletonPath = mesh?.SkeletonPath;
                return new
                {
                    mesh_asset_path = meshPath,
                    mesh_name = mesh?.AssetName ?? AssetReferenceGraph.GetAssetName(meshPath),
                    skeleton_group = string.IsNullOrWhiteSpace(skeletonPath)
                        ? null
                        : GroupedExportHelper.GetSkeletonFolderNameFromPath(skeletonPath),
                    exported_psk_path = exportedPskPath,
                    asset_id = ComputeAssetId(exportedPskPath)
                };
            })
            .ToArray();

        var exportedAnimations = index.Animations
            .Where(anim => exportedFiles.ContainsKey(anim.AssetPath))
            .Select(anim => new
            {
                animation_asset_path = anim.AssetPath,
                animation_name = anim.AssetName,
                animation_type = anim.AssetType,
                skeleton_id = GroupedExportHelper.GetSkeletonFolderNameFromPath(anim.SkeletonPath),
                exported_psa_path = SelectPrimaryAnimationFile(exportedFiles[anim.AssetPath])
            })
            .Where(x => !string.IsNullOrWhiteSpace(x.exported_psa_path))
            .OrderBy(x => x.exported_psa_path, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var failedExports = results
            .Where(r => !r.Success)
            .Select(r => new
            {
                object_path = r.ObjectPath,
                error = r.Error?.Message ?? "unknown_export_error"
            })
            .ToArray();

        var skippedOrFiltered = audit
            .Where(r => r.Decision is not AnimationExportDecisionKind.Export
                     and not AnimationExportDecisionKind.DeduplicatedAlreadyQueued
                     and not AnimationExportDecisionKind.SkippedIncompatibleSkeleton)
            .Select(r => new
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

        var succeededCount = results.Count(r => r.Success);
        var failedCount = results.Count - succeededCount;

        return new
        {
            schema_version = DeliveryManifestSchemaVersion,
            generated_at_utc = (generatedAtUtc ?? DateTimeOffset.UtcNow).ToString("O"),
            export_options = new
            {
                mesh_format = options.MeshFormat.ToString(),
                mesh_quality = options.MeshQuality.ToString(),
                socket_format = options.SocketFormat.ToString(),
                texture_format = options.TextureFormat.ToString(),
                export_materials = options.ExportMaterials,
                export_morph_targets = options.ExportMorphTargets,
                export_folder_mode = options.ExportFolderMode.ToString(),
                export_animations = options.ExportAnimations,
                animation_export_mode = options.AnimationExportMode.ToString(),
                filter_anim_montage = options.FilterAnimMontage,
                animation_relationship_export_mode = options.AnimationRelationshipExportMode.ToString(),
                export_mesh_profiles = options.ExportMeshProfiles,
                export_relationship_manifest = options.ExportRelationshipManifest,
                use_shared_animation_library = options.UseSharedAnimationLibrary,
                include_weak_candidates = options.IncludeWeakCandidates
            },
            summary = new
            {
                total_export_results = results.Count,
                succeeded_export_results = succeededCount,
                failed_export_results = failedCount,
                exported_mesh_count = exportedMeshes.Count(x => !string.IsNullOrWhiteSpace(x.exported_psk_path)),
                exported_animation_count = exportedAnimations.Length,
                queued_animation_decisions = audit.Count(r => r.Decision == AnimationExportDecisionKind.Export),
                deduplicated_animation_decisions = audit.Count(r => r.Decision == AnimationExportDecisionKind.DeduplicatedAlreadyQueued),
                filtered_anim_montage_count = audit.Count(r => r.Decision == AnimationExportDecisionKind.FilteredAnimMontage),
                skipped_by_mode_count = audit.Count(r => r.Decision == AnimationExportDecisionKind.SkippedByRelationshipMode),
                skipped_load_failed_count = audit.Count(r => r.Decision == AnimationExportDecisionKind.SkippedLoadFailed),
                skipped_missing_metadata_count = audit.Count(r => r.Decision == AnimationExportDecisionKind.SkippedMissingMetadata)
            },
            exported_meshes = exportedMeshes,
            exported_animations = exportedAnimations,
            failed_exports = failedExports,
            skipped_or_filtered_animations = skippedOrFiltered
        };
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
