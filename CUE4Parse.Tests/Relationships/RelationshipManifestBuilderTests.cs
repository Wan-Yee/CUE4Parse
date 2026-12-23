using System.Collections.Generic;
using System.IO;
using CUE4Parse_Conversion;
using CUE4Parse_Conversion.Exporters;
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
    public void MeshManifestPopulatesRelativePskPskxAndPsaPathsWithoutDuplicatingBatchAssetId()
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
        Assert.Null(manifestA["asset_id"]);
        Assert.Equal("SK_Hero_Skeleton", manifestA["skeleton_group"]?.Value<string>());
        Assert.Equal(expectedPsa, manifestA["direct_references"]?[0]?["exported_psa_path"]?.Value<string>());
        Assert.Equal("SK_Hero_Skeleton", manifestA["direct_references"]?[0]?["skeleton_group"]?.Value<string>());

        Assert.Equal(expectedPskx, manifestB["exported_psk_path"]?.Value<string>());
        Assert.Null(manifestB["asset_id"]);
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
    public void BuildSkippedAnimationRecordsOnlyRetainsFilteredOrSkippedEntries()
    {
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

        var skipped = JArray.Parse(JsonConvert.SerializeObject(
            RelationshipManifestBuilder.BuildSkippedAnimationRecords(auditRecords)));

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
