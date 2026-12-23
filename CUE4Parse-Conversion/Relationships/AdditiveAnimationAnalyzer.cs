using System;
using System.Collections.Generic;
using System.Linq;

namespace CUE4Parse_Conversion.Relationships;

/// <summary>
/// Propagates graph-derived additive signals onto <see cref="AnimationMetadata"/> using the
/// existing <see cref="AssetReferenceGraph"/> without creating separate index files.
/// </summary>
public static class AdditiveAnimationAnalyzer
{
    public static bool IsAimOffsetAssetType(string? assetType) =>
        !string.IsNullOrWhiteSpace(assetType) &&
        assetType.Contains("AimOffset", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Enriches indexed animations with:
    /// 1) <see cref="AnimationMetadata.IsAimOffsetSample"/> when referenced by an AimOffsetBlendSpace asset;
    /// 2) <see cref="AnimationMetadata.ContainsAdditiveSegment"/> and
    ///    <see cref="AnimationMetadata.ContainsBrokenAdditiveSegment"/> when a composite/montage references
    ///    additive child segments (including nested composites).
    /// </summary>
    public static void EnrichFromGraph(AssetRelationshipIndex index)
    {
        if (index.Animations.Count == 0) return;

        var graph = index.ReferenceGraph;
        var animByPath = index.AnimationByPath;

        foreach (var animation in index.Animations)
        {
            foreach (var incoming in graph.GetIncoming(animation.AssetPath))
            {
                if (graph.TryGetNode(incoming.SourceAsset, out var sourceNode) &&
                    IsAimOffsetAssetType(sourceNode?.AssetType))
                {
                    animation.IsAimOffsetSample = true;
                    break;
                }
            }
        }

        foreach (var animation in index.Animations)
        {
            var (hasAdditive, hasBrokenAdditive) = InspectReferencedSegments(animation.AssetPath, graph, animByPath);
            if (hasAdditive)
            {
                animation.ContainsAdditiveSegment = true;
            }
            if (hasBrokenAdditive)
            {
                animation.ContainsBrokenAdditiveSegment = true;
            }
        }
    }

    private static (bool HasAdditive, bool HasBrokenAdditive) InspectReferencedSegments(
        string rootAnimationPath,
        AssetReferenceGraph graph,
        IReadOnlyDictionary<string, AnimationMetadata> animByPath)
    {
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { rootAnimationPath };
        var queue = new Queue<string>();
        queue.Enqueue(rootAnimationPath);

        var hasAdditive = false;
        var hasBrokenAdditive = false;

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            foreach (var edge in graph.GetOutgoing(current))
            {
                if (edge.ReferenceType != AssetReferenceType.AnimationSegment) continue;
                if (!visited.Add(edge.TargetAsset)) continue;

                if (animByPath.TryGetValue(edge.TargetAsset, out var child))
                {
                    if (child.IsAdditive || child.ContainsAdditiveSegment)
                    {
                        hasAdditive = true;
                    }
                    if (child.IsBrokenAdditive)
                    {
                        hasBrokenAdditive = true;
                    }
                    if (hasAdditive && hasBrokenAdditive)
                    {
                        return (true, true);
                    }
                }

                queue.Enqueue(edge.TargetAsset);
            }
        }

        return (hasAdditive, hasBrokenAdditive);
    }
}
