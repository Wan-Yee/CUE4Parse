using CUE4Parse_Conversion.Options;
using CUE4Parse_Conversion.Relationships;

namespace CUE4Parse.Tests.Relationships;

public class RelationshipExportPolicyTests
{
    private static MeshAnimationRelationship Relationship(
        MeshAnimationRelationshipLevel level,
        MeshAnimationCompatibilityStatus compatibility = MeshAnimationCompatibilityStatus.Compatible) => new()
    {
        MeshAssetPath = "MyGame/Content/Chars/SK_Hero.SK_Hero",
        AnimationAssetPath = "MyGame/Content/Anims/A_Test.A_Test",
        RelationshipLevel = level,
        CompatibilityStatus = compatibility
    };

    private static AnimationMetadata AnimMeta(string assetType = "AnimSequence") => new()
    {
        AssetPath = "MyGame/Content/Anims/A_Test.A_Test",
        AssetName = "A_Test",
        AssetType = assetType,
        SkeletonPath = "MyGame/Content/Rig/SK_Hero_Skeleton.SK_Hero_Skeleton"
    };

    [Fact]
    public void AllCandidatesAndManifestExportsWeakAndSkeletonOnlyEvenWhenIncludeWeakIsFalse()
    {
        var options = new ExportOptions(
            exportAnimations: true,
            animationRelationshipExportMode: EAnimationRelationshipExportMode.AllCandidatesAndManifest,
            includeWeakCandidates: false);

        var meta = AnimMeta();
        Assert.True(RelationshipExportPolicy.Evaluate(Relationship(MeshAnimationRelationshipLevel.DirectReference), meta, options).ShouldExport);
        Assert.True(RelationshipExportPolicy.Evaluate(Relationship(MeshAnimationRelationshipLevel.StrongCandidate), meta, options).ShouldExport);
        Assert.True(RelationshipExportPolicy.Evaluate(Relationship(MeshAnimationRelationshipLevel.WeakCandidate), meta, options).ShouldExport);
        Assert.True(RelationshipExportPolicy.Evaluate(Relationship(MeshAnimationRelationshipLevel.SkeletonOnly), meta, options).ShouldExport);
    }

    [Fact]
    public void ReferencedAndStrongCandidatesHonorsIncludeWeakCandidatesToggle()
    {
        var withoutWeak = new ExportOptions(
            exportAnimations: true,
            animationRelationshipExportMode: EAnimationRelationshipExportMode.ReferencedAndStrongCandidates,
            includeWeakCandidates: false);
        var withWeak = new ExportOptions(
            exportAnimations: true,
            animationRelationshipExportMode: EAnimationRelationshipExportMode.ReferencedAndStrongCandidates,
            includeWeakCandidates: true);

        var meta = AnimMeta();

        var weakDisabled = RelationshipExportPolicy.Evaluate(Relationship(MeshAnimationRelationshipLevel.WeakCandidate), meta, withoutWeak);
        Assert.False(weakDisabled.ShouldExport);
        Assert.Equal(AnimationExportDecisionKind.SkippedByRelationshipMode, weakDisabled.Decision);

        var weakEnabled = RelationshipExportPolicy.Evaluate(Relationship(MeshAnimationRelationshipLevel.WeakCandidate), meta, withWeak);
        Assert.True(weakEnabled.ShouldExport);
        Assert.Equal(AnimationExportDecisionKind.Export, weakEnabled.Decision);

        var skeletonOnly = RelationshipExportPolicy.Evaluate(Relationship(MeshAnimationRelationshipLevel.SkeletonOnly), meta, withWeak);
        Assert.False(skeletonOnly.ShouldExport);
        Assert.Equal(AnimationExportDecisionKind.SkippedByRelationshipMode, skeletonOnly.Decision);
    }

    [Fact]
    public void FilterAnimMontageSkipsMontagesAndAllowsSequencesAndComposites()
    {
        var options = new ExportOptions(
            exportAnimations: true,
            filterAnimMontage: true,
            animationRelationshipExportMode: EAnimationRelationshipExportMode.AllCandidatesAndManifest);

        var montageDecision = RelationshipExportPolicy.Evaluate(
            Relationship(MeshAnimationRelationshipLevel.DirectReference),
            AnimMeta("AnimMontage"),
            options);
        Assert.False(montageDecision.ShouldExport);
        Assert.Equal(AnimationExportDecisionKind.FilteredAnimMontage, montageDecision.Decision);

        var sequenceDecision = RelationshipExportPolicy.Evaluate(
            Relationship(MeshAnimationRelationshipLevel.DirectReference),
            AnimMeta("AnimSequence"),
            options);
        Assert.True(sequenceDecision.ShouldExport);

        var compositeDecision = RelationshipExportPolicy.Evaluate(
            Relationship(MeshAnimationRelationshipLevel.DirectReference),
            AnimMeta("AnimComposite"),
            options);
        Assert.True(compositeDecision.ShouldExport);
    }

    [Fact]
    public void IncompatibleSkeletonIsAlwaysRejected()
    {
        var options = new ExportOptions(
            exportAnimations: true,
            animationRelationshipExportMode: EAnimationRelationshipExportMode.AllCandidatesAndManifest);

        var decision = RelationshipExportPolicy.Evaluate(
            Relationship(MeshAnimationRelationshipLevel.DirectReference, MeshAnimationCompatibilityStatus.Incompatible),
            AnimMeta(),
            options);

        Assert.False(decision.ShouldExport);
        Assert.Equal(AnimationExportDecisionKind.SkippedIncompatibleSkeleton, decision.Decision);
    }

    [Fact]
    public void QueueCacheKeyDistinguishesOutputFolderAndFileName()
    {
        var keyA = RelationshipExportPolicy.BuildQueueCacheKey("MyGame/Content/A.A", "Have_Skeleton/Rig/Animations", "A.12345678");
        var keyB = RelationshipExportPolicy.BuildQueueCacheKey("MyGame\\Content\\A.A", "/Have_Skeleton/Rig/Animations/", "A.12345678");
        var keyC = RelationshipExportPolicy.BuildQueueCacheKey("MyGame/Content/A.A", "ModelB", null);

        Assert.Equal(keyA, keyB);
        Assert.NotEqual(keyA, keyC);
    }
}
