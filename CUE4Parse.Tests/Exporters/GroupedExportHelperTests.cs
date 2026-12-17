using CUE4Parse_Conversion.Exporters;
using CUE4Parse_Conversion.Options;

namespace CUE4Parse.Tests.Exporters;

public class GroupedExportHelperTests
{
    [Fact]
    public void SkeletonFolderNameMatchesBetweenAssetNameAndNormalizedPath()
    {
        var fromNameWithIllegalChars = GroupedExportHelper.GetSkeletonFolderNameFromName("SK_Hero*Rig?1");
        var fromPathWithIllegalChars = GroupedExportHelper.GetSkeletonFolderNameFromPath("MyGame/Content/Rig/SK_Hero_Rig.SK_Hero*Rig?1");
        var fromNameWithSlashes = GroupedExportHelper.GetSkeletonFolderNameFromName("SK_Hero:Main/Rig");
        var fromPlainPath = GroupedExportHelper.GetSkeletonFolderNameFromPath("/Game/Rig/SK_Mannequin_Skeleton.SK_Mannequin_Skeleton");
        var fromNamePlain = GroupedExportHelper.GetSkeletonFolderNameFromName("SK_Mannequin_Skeleton");

        Assert.Equal("SK_Hero_Rig_1", fromNameWithIllegalChars);
        Assert.Equal(fromNameWithIllegalChars, fromPathWithIllegalChars);
        Assert.Equal("SK_Hero_Main_Rig", fromNameWithSlashes);
        Assert.Equal(fromNamePlain, fromPlainPath);
        Assert.Equal("SK_Mannequin_Skeleton", fromPlainPath);
    }

    [Fact]
    public void SkeletonFolderNameFallsBackToUnknownSkeletonWhenEmpty()
    {
        Assert.Equal(GroupedExportHelper.UnknownSkeletonFolder, GroupedExportHelper.GetSkeletonFolderNameFromName(null));
        Assert.Equal(GroupedExportHelper.UnknownSkeletonFolder, GroupedExportHelper.GetSkeletonFolderNameFromName("   "));
        Assert.Equal(GroupedExportHelper.UnknownSkeletonFolder, GroupedExportHelper.GetSkeletonFolderNameFromPath(null));
        Assert.Equal("Have_Skeleton/Unknown_Skeleton/Animations", GroupedExportHelper.GetSkeletonAnimationsFolderFromPath(null));
    }

    [Fact]
    public void RelationshipAnimationOutputRoutesToAutoBatchSkeletonAnimationsFolder()
    {
        var skeletonPath = "MyGame/Content/Characters/SK_Hero_Skeleton.SK_Hero_Skeleton";
        var animPathA = "MyGame/Content/Characters/HeroA/Attack.Attack";
        var animPathB = "MyGame/Content/Characters/HeroB/Attack.Attack";

        var sharedBySkeleton = new ExportOptions(
            exportFolderMode: EExportFolderMode.BySkeleton,
            useSharedAnimationLibrary: true);
        var unsharedBySkeleton = new ExportOptions(
            exportFolderMode: EExportFolderMode.BySkeleton,
            useSharedAnimationLibrary: false);
        var sharedNone = new ExportOptions(
            exportFolderMode: EExportFolderMode.None,
            useSharedAnimationLibrary: true);

        Assert.Equal("Have_Skeleton/SK_Hero_Skeleton/Animations",
            GroupedExportHelper.GetRelationshipAnimationOutputFolder(skeletonPath, "SK_Hero", sharedBySkeleton));
        Assert.Equal("Have_Skeleton/SK_Hero_Skeleton/Animations",
            GroupedExportHelper.GetRelationshipAnimationOutputFolder(skeletonPath, "SK_Hero", unsharedBySkeleton));
        Assert.Equal("Have_Skeleton/SK_Hero_Skeleton/Animations",
            GroupedExportHelper.GetRelationshipAnimationOutputFolder(skeletonPath, "SK_Hero", sharedNone));

        var fileA = GroupedExportHelper.GetRelationshipAnimationOutputFileName("Attack", animPathA, sharedBySkeleton);
        var fileB = GroupedExportHelper.GetRelationshipAnimationOutputFileName("Attack", animPathB, sharedBySkeleton);
        var fileAUnshared = GroupedExportHelper.GetRelationshipAnimationOutputFileName("Attack", animPathA, unsharedBySkeleton);

        Assert.NotNull(fileA);
        Assert.NotNull(fileB);
        Assert.StartsWith("Attack.", fileA);
        Assert.StartsWith("Attack.", fileB);
        Assert.NotEqual(fileA, fileB);
        Assert.Equal(fileA, fileAUnshared);
    }

    [Fact]
    public void RelationshipAnimationOutputRespectsByModelAndNoneWhenSharedLibraryDisabled()
    {
        var skeletonPath = "MyGame/Content/Characters/SK_Hero_Skeleton.SK_Hero_Skeleton";
        var animPath = "MyGame/Content/Characters/HeroA/Attack.Attack";

        var byModel = new ExportOptions(
            exportFolderMode: EExportFolderMode.ByModel,
            useSharedAnimationLibrary: false);
        var none = new ExportOptions(
            exportFolderMode: EExportFolderMode.None,
            useSharedAnimationLibrary: false);

        Assert.Equal("SK_Hero", GroupedExportHelper.GetRelationshipAnimationOutputFolder(skeletonPath, "SK_Hero", byModel));
        Assert.Null(GroupedExportHelper.GetRelationshipAnimationOutputFileName("Attack", animPath, byModel));

        Assert.Null(GroupedExportHelper.GetRelationshipAnimationOutputFolder(skeletonPath, "SK_Hero", none));
        Assert.Null(GroupedExportHelper.GetRelationshipAnimationOutputFileName("Attack", animPath, none));
    }
}
