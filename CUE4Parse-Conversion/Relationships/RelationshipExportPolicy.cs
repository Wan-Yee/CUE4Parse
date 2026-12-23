using System;
using CUE4Parse_Conversion.Options;

namespace CUE4Parse_Conversion.Relationships;

public enum AnimationExportDecisionKind
{
    Export,
    SkippedIncompatibleSkeleton,
    SkippedByRelationshipMode,
    FilteredAnimMontage,
    SkippedBrokenAdditive,
    SkippedMissingMetadata,
    SkippedLoadFailed,
    DeduplicatedAlreadyQueued
}

public sealed class AnimationExportAuditRecord
{
    public string MeshAssetPath { get; init; } = "";
    public string AnimationAssetPath { get; init; } = "";
    public string AnimationName { get; init; } = "";
    public string AnimationType { get; init; } = "";
    public string? SkeletonPath { get; init; }
    public MeshAnimationRelationshipLevel RelationshipLevel { get; init; }
    public MeshAnimationCompatibilityStatus CompatibilityStatus { get; init; }
    public AnimationExportDecisionKind Decision { get; init; }
    public string Reason { get; init; } = "";
    public string? OutputFolder { get; init; }
    public string? OutputFileName { get; init; }
}

/// <summary>
/// Centralized selection, montage filtering, and queue-cache key rules for relationship-driven animation export.
/// </summary>
public static class RelationshipExportPolicy
{
    public static bool IsAnimMontageType(string? assetType) =>
        !string.IsNullOrWhiteSpace(assetType) &&
        assetType.Contains("AnimMontage", StringComparison.OrdinalIgnoreCase);

    public static bool IsSelectedByMode(MeshAnimationRelationshipLevel level, ExportOptions options)
    {
        return options.AnimationRelationshipExportMode switch
        {
            EAnimationRelationshipExportMode.ReferencedAnimationsOnly =>
                level == MeshAnimationRelationshipLevel.DirectReference,
            EAnimationRelationshipExportMode.ReferencedAndStrongCandidates =>
                level is MeshAnimationRelationshipLevel.DirectReference or MeshAnimationRelationshipLevel.StrongCandidate ||
                (options.IncludeWeakCandidates && level == MeshAnimationRelationshipLevel.WeakCandidate),
            EAnimationRelationshipExportMode.AllCandidatesAndManifest =>
                level is MeshAnimationRelationshipLevel.DirectReference
                    or MeshAnimationRelationshipLevel.StrongCandidate
                    or MeshAnimationRelationshipLevel.WeakCandidate
                    or MeshAnimationRelationshipLevel.SkeletonOnly,
            _ => false
        };
    }

    public static (bool ShouldExport, AnimationExportDecisionKind Decision, string Reason) Evaluate(
        MeshAnimationRelationship relationship,
        AnimationMetadata? animationMetadata,
        ExportOptions options)
    {
        if (relationship.CompatibilityStatus != MeshAnimationCompatibilityStatus.Compatible)
        {
            return (false, AnimationExportDecisionKind.SkippedIncompatibleSkeleton,
                $"compatibility_status={relationship.CompatibilityStatus}");
        }

        if (!IsSelectedByMode(relationship.RelationshipLevel, options))
        {
            return (false, AnimationExportDecisionKind.SkippedByRelationshipMode,
                $"mode={options.AnimationRelationshipExportMode}; level={relationship.RelationshipLevel}; include_weak={options.IncludeWeakCandidates}");
        }

        if (options.FilterAnimMontage && IsAnimMontageType(animationMetadata?.AssetType))
        {
            return (false, AnimationExportDecisionKind.FilteredAnimMontage,
                $"filter_anim_montage=true; asset_type={animationMetadata?.AssetType}");
        }

        if (animationMetadata == null)
        {
            return (false, AnimationExportDecisionKind.SkippedMissingMetadata,
                "animation_metadata_missing");
        }

        if (animationMetadata.IsBrokenAdditive)
        {
            return (false, AnimationExportDecisionKind.SkippedBrokenAdditive,
                $"broken_additive=true; additive_type={animationMetadata.AdditiveAnimType ?? "unknown"}; ref_pose_type={animationMetadata.RefPoseType ?? "unknown"}; is_valid_additive={animationMetadata.IsValidAdditive?.ToString() ?? "null"}; contains_broken_segment={animationMetadata.ContainsBrokenAdditiveSegment}");
        }

        return (true, AnimationExportDecisionKind.Export, "selected");
    }

    public static string BuildQueueCacheKey(string animationAssetPath, string? outputFolder, string? outputFileName)
    {
        var normalizedPath = (animationAssetPath ?? string.Empty).Replace('\\', '/').Trim();
        var normalizedFolder = (outputFolder ?? string.Empty).Replace('\\', '/').Trim('/');
        var normalizedFileName = (outputFileName ?? string.Empty).Replace('\\', '/').Trim('/');
        return $"{normalizedPath}|{normalizedFolder}|{normalizedFileName}";
    }
}
