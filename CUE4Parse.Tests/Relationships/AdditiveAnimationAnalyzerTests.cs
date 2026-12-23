using System.Collections.Generic;
using System.IO;
using CUE4Parse_Conversion;
using CUE4Parse_Conversion.Options;
using CUE4Parse_Conversion.Relationships;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace CUE4Parse.Tests.Relationships;

public class AdditiveAnimationAnalyzerTests
{
    private const string SkeletonPath = "MyGame/Content/Rig/SK_Hero_Skeleton.SK_Hero_Skeleton";
    private const string MeshPath = "MyGame/Content/Chars/SK_Hero.SK_Hero";

    [Fact]
    public void BrokenAdditiveIsSkippedWhileValidAdditiveIsExportedWithTags()
    {
        var options = new ExportOptions(
            exportAnimations: true,
            animationRelationshipExportMode: EAnimationRelationshipExportMode.AllCandidatesAndManifest);

        var validAdditive = new AnimationMetadata
        {
            AssetPath = "MyGame/Content/Anims/A_Breathe_Add.A_Breathe_Add",
            AssetName = "A_Breathe_Add",
            AssetType = "AnimSequence",
            SkeletonPath = SkeletonPath,
            IsAdditive = true,
            AdditiveAnimType = "AAT_LocalSpaceBase",
            RefPoseType = "ABPT_RefPose",
            IsValidAdditive = true
        };

        var brokenAdditive = new AnimationMetadata
        {
            AssetPath = "MyGame/Content/Anims/A_HitReact_Stripped.A_HitReact_Stripped",
            AssetName = "A_HitReact_Stripped",
            AssetType = "AnimSequence",
            SkeletonPath = SkeletonPath,
            IsAdditive = true,
            AdditiveAnimType = "AAT_LocalSpaceBase",
            RefPoseType = "ABPT_AnimFrame",
            RefPoseSeq = null,
            IsValidAdditive = false,
            GameStripAdditiveRefPose = true
        };

        Assert.False(validAdditive.IsBrokenAdditive);
        Assert.True(brokenAdditive.IsBrokenAdditive);

        var validDecision = RelationshipExportPolicy.Evaluate(
            CompatibleRelationship(validAdditive.AssetPath),
            validAdditive,
            options);
        Assert.True(validDecision.ShouldExport);
        Assert.Equal(AnimationExportDecisionKind.Export, validDecision.Decision);

        var brokenDecision = RelationshipExportPolicy.Evaluate(
            CompatibleRelationship(brokenAdditive.AssetPath),
            brokenAdditive,
            options);
        Assert.False(brokenDecision.ShouldExport);
        Assert.Equal(AnimationExportDecisionKind.SkippedBrokenAdditive, brokenDecision.Decision);
        Assert.Contains("broken_additive=true", brokenDecision.Reason);
    }

    [Fact]
    public void EnrichFromGraphMarksAimOffsetSamplesEvenWhenEdgeAddedBeforeNodeType()
    {
        var index = new AssetRelationshipIndex();
        var aimSample = new AnimationMetadata
        {
            AssetPath = "MyGame/Content/Anims/AO_LookUp.AO_LookUp",
            AssetName = "AO_LookUp",
            AssetType = "AnimSequence",
            SkeletonPath = SkeletonPath
        };
        var normalAnim = new AnimationMetadata
        {
            AssetPath = "MyGame/Content/Anims/A_Run.A_Run",
            AssetName = "A_Run",
            AssetType = "AnimSequence",
            SkeletonPath = SkeletonPath
        };
        index.Animations.Add(aimSample);
        index.Animations.Add(normalAnim);

        const string aimOffsetAsset = "MyGame/Content/Anims/AO_Rifle.AO_Rifle";
        const string normalBlendSpace = "MyGame/Content/Anims/BS_Locomotion.BS_Locomotion";

        // Add edge BEFORE AddNode to verify AddNode upgrades Unknown -> AimOffsetBlendSpace.
        index.ReferenceGraph.AddEdge(new AssetEdge
        {
            SourceAsset = aimOffsetAsset,
            TargetAsset = aimSample.AssetPath,
            ReferenceType = AssetReferenceType.HardReference
        });
        index.ReferenceGraph.AddNode(aimOffsetAsset, "AimOffsetBlendSpace");

        index.ReferenceGraph.AddNode(normalBlendSpace, "BlendSpace");
        index.ReferenceGraph.AddEdge(new AssetEdge
        {
            SourceAsset = normalBlendSpace,
            TargetAsset = normalAnim.AssetPath,
            ReferenceType = AssetReferenceType.HardReference
        });

        AdditiveAnimationAnalyzer.EnrichFromGraph(index);

        Assert.True(aimSample.IsAimOffsetSample);
        Assert.False(normalAnim.IsAimOffsetSample);
    }

    [Fact]
    public void EnrichFromGraphPropagatesAdditiveAndBrokenAdditiveThroughNestedCompositesSafely()
    {
        var index = new AssetRelationshipIndex();
        var brokenLeaf = new AnimationMetadata
        {
            AssetPath = "MyGame/Content/Anims/A_BrokenAdd.A_BrokenAdd",
            AssetName = "A_BrokenAdd",
            AssetType = "AnimSequence",
            SkeletonPath = SkeletonPath,
            IsAdditive = true,
            AdditiveAnimType = "AAT_LocalSpaceBase",
            RefPoseType = "ABPT_AnimScaled",
            IsValidAdditive = false
        };
        var validLeaf = new AnimationMetadata
        {
            AssetPath = "MyGame/Content/Anims/A_ValidAdd.A_ValidAdd",
            AssetName = "A_ValidAdd",
            AssetType = "AnimSequence",
            SkeletonPath = SkeletonPath,
            IsAdditive = true,
            AdditiveAnimType = "AAT_LocalSpaceBase",
            RefPoseType = "ABPT_RefPose",
            IsValidAdditive = true
        };
        var innerComposite = new AnimationMetadata
        {
            AssetPath = "MyGame/Content/Anims/AC_Inner.AC_Inner",
            AssetName = "AC_Inner",
            AssetType = "AnimComposite",
            SkeletonPath = SkeletonPath
        };
        var outerMontage = new AnimationMetadata
        {
            AssetPath = "MyGame/Content/Anims/AM_Outer.AM_Outer",
            AssetName = "AM_Outer",
            AssetType = "AnimMontage",
            SkeletonPath = SkeletonPath
        };
        var validComposite = new AnimationMetadata
        {
            AssetPath = "MyGame/Content/Anims/AC_ValidOnly.AC_ValidOnly",
            AssetName = "AC_ValidOnly",
            AssetType = "AnimComposite",
            SkeletonPath = SkeletonPath
        };

        index.Animations.AddRange([brokenLeaf, validLeaf, innerComposite, outerMontage, validComposite]);

        // Nested composite with a deliberate cycle edge to verify cycle safety.
        index.ReferenceGraph.AddEdge(new AssetEdge
        {
            SourceAsset = outerMontage.AssetPath,
            TargetAsset = innerComposite.AssetPath,
            ReferenceType = AssetReferenceType.AnimationSegment
        });
        index.ReferenceGraph.AddEdge(new AssetEdge
        {
            SourceAsset = innerComposite.AssetPath,
            TargetAsset = brokenLeaf.AssetPath,
            ReferenceType = AssetReferenceType.AnimationSegment
        });
        index.ReferenceGraph.AddEdge(new AssetEdge
        {
            SourceAsset = innerComposite.AssetPath,
            TargetAsset = outerMontage.AssetPath,
            ReferenceType = AssetReferenceType.AnimationSegment
        });
        index.ReferenceGraph.AddEdge(new AssetEdge
        {
            SourceAsset = validComposite.AssetPath,
            TargetAsset = validLeaf.AssetPath,
            ReferenceType = AssetReferenceType.AnimationSegment
        });

        AdditiveAnimationAnalyzer.EnrichFromGraph(index);

        Assert.True(innerComposite.ContainsAdditiveSegment);
        Assert.True(innerComposite.ContainsBrokenAdditiveSegment);
        Assert.True(innerComposite.IsBrokenAdditive);

        Assert.True(outerMontage.ContainsAdditiveSegment);
        Assert.True(outerMontage.ContainsBrokenAdditiveSegment);
        Assert.True(outerMontage.IsBrokenAdditive);

        Assert.True(validComposite.ContainsAdditiveSegment);
        Assert.False(validComposite.ContainsBrokenAdditiveSegment);
        Assert.False(validComposite.IsBrokenAdditive);

        var options = new ExportOptions(
            exportAnimations: true,
            animationRelationshipExportMode: EAnimationRelationshipExportMode.AllCandidatesAndManifest);

        Assert.Equal(AnimationExportDecisionKind.SkippedBrokenAdditive,
            RelationshipExportPolicy.Evaluate(CompatibleRelationship(outerMontage.AssetPath), outerMontage, options).Decision);
        Assert.Equal(AnimationExportDecisionKind.Export,
            RelationshipExportPolicy.Evaluate(CompatibleRelationship(validComposite.AssetPath), validComposite, options).Decision);
    }

    [Fact]
    public void MeshManifestIncludesAdditiveFlagsOnAnimationRecords()
    {
        var index = new AssetRelationshipIndex();
        var mesh = new SkeletalMeshProfile
        {
            AssetPath = MeshPath,
            AssetName = "SK_Hero",
            SkeletonPath = SkeletonPath
        };
        var anim = new AnimationMetadata
        {
            AssetPath = "MyGame/Content/Anims/AO_LookUp.AO_LookUp",
            AssetName = "AO_LookUp",
            AssetType = "AnimSequence",
            SkeletonPath = SkeletonPath,
            IsAdditive = true,
            AdditiveAnimType = "AAT_RotationOffsetMeshSpace",
            RefPoseType = "ABPT_RefPose",
            IsValidAdditive = true,
            IsAimOffsetSample = true
        };
        index.SkeletalMeshes.Add(mesh);
        index.Animations.Add(anim);

        var exportedFiles = RelationshipManifestBuilder.BuildExportedFileMap(@"D:\Crack",
        [
            new ExportResult(true, MeshPath, [Path.Combine(@"D:\Crack", "Have_Skeleton", "SK_Hero_Skeleton", "SK_Hero", "SK_Hero.psk")]),
            new ExportResult(true, anim.AssetPath, [Path.Combine(@"D:\Crack", "Have_Skeleton", "SK_Hero_Skeleton", "Animations", "AO_LookUp.abcd1234.psa")])
        ]);

        var manifest = JObject.Parse(JsonConvert.SerializeObject(
            RelationshipManifestBuilder.BuildMeshManifest(mesh, [CompatibleRelationship(anim.AssetPath)], index, exportedFiles)));

        var record = manifest["direct_references"]?[0];
        Assert.NotNull(record);
        Assert.True(record!["is_additive"]?.Value<bool>());
        Assert.Equal("AAT_RotationOffsetMeshSpace", record["additive_anim_type"]?.Value<string>());
        Assert.True(record["is_valid_additive"]?.Value<bool>());
        Assert.False(record["is_broken_additive"]?.Value<bool>());
        Assert.True(record["is_aim_offset_sample"]?.Value<bool>());
    }

    private static MeshAnimationRelationship CompatibleRelationship(string animationPath) => new()
    {
        MeshAssetPath = MeshPath,
        AnimationAssetPath = animationPath,
        RelationshipLevel = MeshAnimationRelationshipLevel.DirectReference,
        CompatibilityStatus = MeshAnimationCompatibilityStatus.Compatible
    };
}
