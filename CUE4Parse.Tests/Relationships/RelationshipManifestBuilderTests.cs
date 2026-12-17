using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using CUE4Parse_Conversion;
using CUE4Parse_Conversion.Exporters;
using CUE4Parse_Conversion.Options;
using CUE4Parse_Conversion.Relationships;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CUE4Parse.Tests.Relationships;

public class RelationshipManifestBuilderTests
{
    private const string ExportRoot = @"D:\Crack";
    private const string SkeletonPath = "MyGame/Content/Rig/SK_Hero_Skeleton.SK_Hero_Skeleton";
    private const string MeshPathPsk = "MyGame/Content/Chars/HeroA/SK_HeroA.SK_HeroA";
    private const string MeshPathPskx = "MyGame/Content/Chars/HeroB/SK_HeroB_HighPoly.SK_HeroB_HighPoly";
    private const string AnimRunPath = "MyGame/Content/Anims/A_Run.A_Run";
    private const string AnimMontagePath = "MyGame/Content/Anims/AM_Attack.AM_Attack";

    [Fact]
    public void MeshManifestPopulatesPskAndPskxJoinKeysMatchingAutoBatch()
    {
        var index = BuildSampleIndex();
        var results = new List<ExportResult>
        {
            new(true, MeshPathPsk, [Path.Combine(ExportRoot, "Have_Skeleton", "SK_Hero_Skeleton", "SK_HeroA", "SK_HeroA.psk")]),
            new(true, MeshPathPskx, [Path.Combine(ExportRoot, "Have_Skeleton", "SK_Hero_Skeleton", "SK_HeroB_HighPoly", "SK_HeroB_HighPoly.pskx")]),
            new(true, AnimRunPath, [Path.Combine(ExportRoot, "Have_Skeleton", "SK_Hero_Skeleton", "Animations", $"A_Run.{GroupedExportHelper.GetShortHash(AnimRunPath)}.psa")])
        };

        var exportedFiles = RelationshipManifestBuilder.BuildExportedFileMap(ExportRoot, results);

        var relA = new MeshAnimationRelationship
        {
            MeshAssetPath = MeshPathPsk,
            AnimationAssetPath = AnimRunPath,
            RelationshipLevel = MeshAnimationRelationshipLevel.DirectReference,
            CompatibilityStatus = MeshAnimationCompatibilityStatus.Compatible
        };
        var relB = new MeshAnimationRelationship
        {
            MeshAssetPath = MeshPathPskx,
            AnimationAssetPath = AnimRunPath,
            RelationshipLevel = MeshAnimationRelationshipLevel.SkeletonOnly,
            CompatibilityStatus = MeshAnimationCompatibilityStatus.Compatible
        };

        var manifestA = ToJObject(RelationshipManifestBuilder.BuildMeshManifest(
            index.SkeletalMeshByPath[MeshPathPsk], [relA], index, exportedFiles));
        var manifestB = ToJObject(RelationshipManifestBuilder.BuildMeshManifest(
            index.SkeletalMeshByPath[MeshPathPskx], [relB], index, exportedFiles));

        var expectedPsk = "Have_Skeleton/SK_Hero_Skeleton/SK_HeroA/SK_HeroA.psk";
        var expectedPskx = "Have_Skeleton/SK_Hero_Skeleton/SK_HeroB_HighPoly/SK_HeroB_HighPoly.pskx";
        var expectedPsa = $"Have_Skeleton/SK_Hero_Skeleton/Animations/A_Run.{GroupedExportHelper.GetShortHash(AnimRunPath)}.psa";

        Assert.Equal(expectedPsk, manifestA["exported_psk_path"]?.Value<string>());
        Assert.Equal(RelationshipManifestBuilder.ComputeAssetId(expectedPsk), manifestA["asset_id"]?.Value<string>());
        Assert.Equal("SK_Hero_Skeleton", manifestA["skeleton_group"]?.Value<string>());
        Assert.Equal(expectedPsa, manifestA["direct_references"]?[0]?["exported_psa_path"]?.Value<string>());
        Assert.Equal("SK_Hero_Skeleton", manifestA["direct_references"]?[0]?["skeleton_group"]?.Value<string>());

        Assert.Equal(expectedPskx, manifestB["exported_psk_path"]?.Value<string>());
        Assert.Equal(RelationshipManifestBuilder.ComputeAssetId(expectedPskx), manifestB["asset_id"]?.Value<string>());
        Assert.Equal("SK_Hero_Skeleton", manifestB["skeleton_group"]?.Value<string>());
        Assert.Equal(expectedPsa, manifestB["skeleton_only"]?[0]?["exported_psa_path"]?.Value<string>());
    }

    [Fact]
    public void BuildExportedFileMapMergesSharedAssetPathsAcrossMultipleDestinations()
    {
        const string sharedTexture = "MyGame/Content/Textures/T_Shared_D.T_Shared_D";
        var results = new List<ExportResult>
        {
            new(true, sharedTexture, [Path.Combine(ExportRoot, "Have_Skeleton", "Rig", "MeshA", "T_Shared_D.png")]),
            new(true, sharedTexture, [Path.Combine(ExportRoot, "Have_Skeleton", "Rig", "MeshB", "T_Shared_D.png")])
        };

        var map = RelationshipManifestBuilder.BuildExportedFileMap(ExportRoot, results);

        Assert.True(map.TryGetValue(sharedTexture, out var paths));
        Assert.Equal(2, paths!.Length);
        Assert.Contains("Have_Skeleton/Rig/MeshA/T_Shared_D.png", paths);
        Assert.Contains("Have_Skeleton/Rig/MeshB/T_Shared_D.png", paths);
    }

    [Fact]
    public void SharedAnimationsIndexReverseMapsAssociatedMeshesAndJoinKeys()
    {
        var index = BuildSampleIndex();
        var expectedPsa = $"Have_Skeleton/SK_Hero_Skeleton/Animations/A_Run.{GroupedExportHelper.GetShortHash(AnimRunPath)}.psa";
        var results = new List<ExportResult>
        {
            new(true, MeshPathPsk, [Path.Combine(ExportRoot, "Have_Skeleton", "SK_Hero_Skeleton", "SK_HeroA", "SK_HeroA.psk")]),
            new(true, MeshPathPskx, [Path.Combine(ExportRoot, "Have_Skeleton", "SK_Hero_Skeleton", "SK_HeroB_HighPoly", "SK_HeroB_HighPoly.pskx")]),
            new(true, AnimRunPath, [Path.Combine(ExportRoot, "Have_Skeleton", "SK_Hero_Skeleton", "Animations", $"A_Run.{GroupedExportHelper.GetShortHash(AnimRunPath)}.psa")])
        };
        var exportedFiles = RelationshipManifestBuilder.BuildExportedFileMap(ExportRoot, results);

        var relationshipsByMesh = new Dictionary<string, IReadOnlyList<MeshAnimationRelationship>>(StringComparer.OrdinalIgnoreCase)
        {
            [MeshPathPsk] =
            [
                new MeshAnimationRelationship
                {
                    MeshAssetPath = MeshPathPsk,
                    AnimationAssetPath = AnimRunPath,
                    RelationshipLevel = MeshAnimationRelationshipLevel.DirectReference,
                    CompatibilityStatus = MeshAnimationCompatibilityStatus.Compatible
                }
            ],
            [MeshPathPskx] =
            [
                new MeshAnimationRelationship
                {
                    MeshAssetPath = MeshPathPskx,
                    AnimationAssetPath = AnimRunPath,
                    RelationshipLevel = MeshAnimationRelationshipLevel.StrongCandidate,
                    CompatibilityStatus = MeshAnimationCompatibilityStatus.Compatible
                }
            ]
        };

        var payload = ToJObject(RelationshipManifestBuilder.BuildSharedAnimationsIndex(index, relationshipsByMesh, exportedFiles));

        Assert.Equal(1, payload["record_count"]?.Value<int>());
        var anim = payload["animations"]?[0];
        Assert.NotNull(anim);
        Assert.Equal(expectedPsa, anim!["psa_path"]?.Value<string>());
        Assert.Equal("SK_Hero_Skeleton", anim["skeleton_id"]?.Value<string>());
        Assert.Equal(AnimRunPath, anim["animation_asset_path"]?.Value<string>());
        Assert.Equal(GroupedExportHelper.GetShortHash(AnimRunPath), anim["short_hash"]?.Value<string>());

        var meshes = anim["associated_meshes"] as JArray;
        Assert.NotNull(meshes);
        Assert.Equal(2, meshes!.Count);
        Assert.Equal("Have_Skeleton/SK_Hero_Skeleton/SK_HeroA/SK_HeroA.psk", meshes[0]["exported_psk_path"]?.Value<string>());
        Assert.Equal("DIRECT_REFERENCE", meshes[0]["relationship_level"]?.Value<string>());
        Assert.Equal("Have_Skeleton/SK_Hero_Skeleton/SK_HeroB_HighPoly/SK_HeroB_HighPoly.pskx", meshes[1]["exported_psk_path"]?.Value<string>());
        Assert.Equal("STRONG_CANDIDATE", meshes[1]["relationship_level"]?.Value<string>());
    }

    [Fact]
    public void DeliveryManifestRecordsConfigSnapshotSummaryAndFilteredDetails()
    {
        var index = BuildSampleIndex();
        var options = new ExportOptions(
            meshFormat: EMeshFormat.ActorX,
            meshQuality: EMeshQuality.Highest,
            exportFolderMode: EExportFolderMode.BySkeleton,
            exportAnimations: true,
            filterAnimMontage: true,
            animationRelationshipExportMode: EAnimationRelationshipExportMode.AllCandidatesAndManifest,
            exportMeshProfiles: true,
            exportRelationshipManifest: true,
            useSharedAnimationLibrary: true,
            includeWeakCandidates: true);

        var results = new List<ExportResult>
        {
            new(true, MeshPathPsk, [Path.Combine(ExportRoot, "Have_Skeleton", "SK_Hero_Skeleton", "SK_HeroA", "SK_HeroA.psk")]),
            new(true, AnimRunPath, [Path.Combine(ExportRoot, "Have_Skeleton", "SK_Hero_Skeleton", "Animations", $"A_Run.{GroupedExportHelper.GetShortHash(AnimRunPath)}.psa")]),
            ExportResult.Failure("MyGame/Content/Broken/SK_Broken.SK_Broken", new InvalidOperationException("No LODs"))
        };
        var exportedFiles = RelationshipManifestBuilder.BuildExportedFileMap(ExportRoot, results);

        var relationshipsByMesh = new Dictionary<string, IReadOnlyList<MeshAnimationRelationship>>(StringComparer.OrdinalIgnoreCase)
        {
            [MeshPathPsk] = []
        };

        var auditRecords = new List<AnimationExportAuditRecord>
        {
            new()
            {
                MeshAssetPath = MeshPathPsk,
                AnimationAssetPath = AnimRunPath,
                AnimationName = "A_Run",
                AnimationType = "AnimSequence",
                SkeletonPath = SkeletonPath,
                RelationshipLevel = MeshAnimationRelationshipLevel.DirectReference,
                CompatibilityStatus = MeshAnimationCompatibilityStatus.Compatible,
                Decision = AnimationExportDecisionKind.Export,
                Reason = "queued"
            },
            new()
            {
                MeshAssetPath = MeshPathPskx,
                AnimationAssetPath = AnimRunPath,
                AnimationName = "A_Run",
                AnimationType = "AnimSequence",
                SkeletonPath = SkeletonPath,
                RelationshipLevel = MeshAnimationRelationshipLevel.SkeletonOnly,
                CompatibilityStatus = MeshAnimationCompatibilityStatus.Compatible,
                Decision = AnimationExportDecisionKind.DeduplicatedAlreadyQueued,
                Reason = "already_queued_in_session"
            },
            new()
            {
                MeshAssetPath = MeshPathPsk,
                AnimationAssetPath = AnimMontagePath,
                AnimationName = "AM_Attack",
                AnimationType = "AnimMontage",
                SkeletonPath = SkeletonPath,
                RelationshipLevel = MeshAnimationRelationshipLevel.DirectReference,
                CompatibilityStatus = MeshAnimationCompatibilityStatus.Compatible,
                Decision = AnimationExportDecisionKind.FilteredAnimMontage,
                Reason = "filter_anim_montage=true; asset_type=AnimMontage"
            }
        };

        var payload = ToJObject(RelationshipManifestBuilder.BuildDeliveryManifest(
            options,
            index,
            relationshipsByMesh,
            results,
            exportedFiles,
            auditRecords,
            new DateTimeOffset(2026, 12, 17, 7, 30, 0, TimeSpan.Zero)));

        Assert.Equal("ActorX", payload["export_options"]?["mesh_format"]?.Value<string>());
        Assert.Equal("Highest", payload["export_options"]?["mesh_quality"]?.Value<string>());
        Assert.Equal("BySkeleton", payload["export_options"]?["export_folder_mode"]?.Value<string>());
        Assert.True(payload["export_options"]?["filter_anim_montage"]?.Value<bool>());

        Assert.Equal(3, payload["summary"]?["total_export_results"]?.Value<int>());
        Assert.Equal(2, payload["summary"]?["succeeded_export_results"]?.Value<int>());
        Assert.Equal(1, payload["summary"]?["failed_export_results"]?.Value<int>());
        Assert.Equal(1, payload["summary"]?["queued_animation_decisions"]?.Value<int>());
        Assert.Equal(1, payload["summary"]?["deduplicated_animation_decisions"]?.Value<int>());
        Assert.Equal(1, payload["summary"]?["filtered_anim_montage_count"]?.Value<int>());

        var failed = Assert.IsType<JArray>(payload["failed_exports"]);
        Assert.Single(failed);
        Assert.Equal("No LODs", failed[0]["error"]?.Value<string>());

        var skipped = Assert.IsType<JArray>(payload["skipped_or_filtered_animations"]);
        Assert.Single(skipped);
        Assert.Equal("FilteredAnimMontage", skipped[0]["decision"]?.Value<string>());
        Assert.Equal(AnimMontagePath, skipped[0]["animation_asset_path"]?.Value<string>());
    }

    private static AssetRelationshipIndex BuildSampleIndex()
    {
        var index = new AssetRelationshipIndex();
        index.SkeletalMeshes.Add(new SkeletalMeshProfile
        {
            AssetPath = MeshPathPsk,
            AssetName = "SK_HeroA",
            SkeletonPath = SkeletonPath
        });
        index.SkeletalMeshes.Add(new SkeletalMeshProfile
        {
            AssetPath = MeshPathPskx,
            AssetName = "SK_HeroB_HighPoly",
            SkeletonPath = SkeletonPath
        });
        index.Animations.Add(new AnimationMetadata
        {
            AssetPath = AnimRunPath,
            AssetName = "A_Run",
            AssetType = "AnimSequence",
            SkeletonPath = SkeletonPath
        });
        index.Animations.Add(new AnimationMetadata
        {
            AssetPath = AnimMontagePath,
            AssetName = "AM_Attack",
            AssetType = "AnimMontage",
            SkeletonPath = SkeletonPath
        });
        return index;
    }

    private static JObject ToJObject(object payload) => JObject.Parse(JsonConvert.SerializeObject(payload));
}
