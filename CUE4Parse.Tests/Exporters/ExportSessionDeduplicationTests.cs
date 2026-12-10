using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using CUE4Parse.UE4.Assets.Exports;
using CUE4Parse_Conversion;
using CUE4Parse_Conversion.Exporters;
using CUE4Parse_Conversion.Options;

namespace CUE4Parse.Tests.Exporters;

public class ExportSessionDeduplicationTests
{
    [Fact]
    public async Task SameObjectWithDifferentOutputFoldersExportsToEachFolder()
    {
        var tempDir = CreateTempDirectory();
        try
        {
            var sharedMaterial = new UObject { Name = "M_Shared" };
            var exporterA = new StubExporter(sharedMaterial, "json")
            {
                OutputFolderOverride = "Have_Skeleton/SK_Human/Mesh_A"
            };
            var exporterB = new StubExporter(sharedMaterial, "json")
            {
                OutputFolderOverride = "Have_Skeleton/SK_Human/Mesh_B"
            };

            var session = new ExportSession();
            session.Add(exporterA);
            session.Add(exporterB);

            Assert.Equal(2, session.TotalQueued);
            Assert.NotEqual(exporterA.DeduplicationKey, exporterB.DeduplicationKey);

            var results = await session.RunAsync(tempDir, new ExportOptions(), ct: TestContext.Current.CancellationToken);

            Assert.Equal(2, results.Count);
            Assert.All(results, r => Assert.True(r.Success));
            Assert.True(File.Exists(Path.Combine(tempDir, "Have_Skeleton", "SK_Human", "Mesh_A", "M_Shared.json")));
            Assert.True(File.Exists(Path.Combine(tempDir, "Have_Skeleton", "SK_Human", "Mesh_B", "M_Shared.json")));
        }
        finally
        {
            DeleteTempDirectory(tempDir);
        }
    }

    [Fact]
    public async Task SameObjectWithEquivalentOutputFolderIsDeduplicated()
    {
        var tempDir = CreateTempDirectory();
        try
        {
            var sharedAnim = new UObject { Name = "Anim_Walk" };
            var first = new StubExporter(sharedAnim, "psa")
            {
                OutputFolderOverride = "Have_Skeleton/SK_Human/Animations",
                OutputFileNameOverride = "Anim_Walk.a1b2c3d4"
            };
            var duplicate = new StubExporter(sharedAnim, "psa")
            {
                OutputFolderOverride = "Have_Skeleton\\SK_Human\\Animations\\",
                OutputFileNameOverride = "Anim_Walk.a1b2c3d4"
            };

            var session = new ExportSession();
            session.Add(first);
            session.Add(duplicate);

            Assert.Equal(first.DeduplicationKey, duplicate.DeduplicationKey);
            Assert.Equal(1, session.TotalQueued);

            var results = await session.RunAsync(tempDir, new ExportOptions(), ct: TestContext.Current.CancellationToken);

            var single = Assert.Single(results);
            Assert.True(single.Success);
            Assert.True(File.Exists(Path.Combine(tempDir, "Have_Skeleton", "SK_Human", "Animations", "Anim_Walk.a1b2c3d4.psa")));
        }
        finally
        {
            DeleteTempDirectory(tempDir);
        }
    }

    [Fact]
    public async Task SameObjectWithoutOutputFolderOverrideDeduplicatesByObjectPath()
    {
        var tempDir = CreateTempDirectory();
        try
        {
            var asset = new UObject { Name = "T_Albedo" };
            var first = new StubExporter(asset, "png");
            var duplicate = new StubExporter(asset, "png");

            Assert.Equal(first.ObjectPath, first.DeduplicationKey);

            var session = new ExportSession();
            session.Add(first);
            session.Add(duplicate);

            Assert.Equal(1, session.TotalQueued);

            var results = await session.RunAsync(tempDir, new ExportOptions(), ct: TestContext.Current.CancellationToken);
            var single = Assert.Single(results);
            Assert.True(single.Success);
        }
        finally
        {
            DeleteTempDirectory(tempDir);
        }
    }

    [Fact]
    public async Task RemoveByObjectPathRemovesUnoverriddenExporter()
    {
        var tempDir = CreateTempDirectory();
        try
        {
            var asset = new UObject { Name = "SK_Hero" };
            var exporter = new StubExporter(asset, "psk");

            var session = new ExportSession();
            session.Add(exporter);
            Assert.Equal(1, session.TotalQueued);

            Assert.True(session.Remove(exporter.ObjectPath));
            Assert.Equal(0, session.TotalQueued);

            var results = await session.RunAsync(tempDir, new ExportOptions(), ct: TestContext.Current.CancellationToken);
            Assert.Empty(results);
        }
        finally
        {
            DeleteTempDirectory(tempDir);
        }
    }

    [Fact]
    public async Task RemoveByObjectPathRemovesOverriddenExporter()
    {
        var tempDir = CreateTempDirectory();
        try
        {
            var anim = new UObject { Name = "Anim_Idle" };
            var exporter = new StubExporter(anim, "psa")
            {
                OutputFolderOverride = "Have_Skeleton/SK_Human/Animations",
                OutputFileNameOverride = "Anim_Idle.12345678"
            };

            var session = new ExportSession();
            session.Add(exporter);
            Assert.Equal(1, session.TotalQueued);

            Assert.True(session.Remove(exporter.ObjectPath));
            Assert.Equal(0, session.TotalQueued);

            var results = await session.RunAsync(tempDir, new ExportOptions(), ct: TestContext.Current.CancellationToken);
            Assert.Empty(results);
            Assert.False(File.Exists(Path.Combine(tempDir, "Have_Skeleton", "SK_Human", "Animations", "Anim_Idle.12345678.psa")));
        }
        finally
        {
            DeleteTempDirectory(tempDir);
        }
    }

    [Fact]
    public async Task NestedSharedMaterialAndTextureExportersWriteIntoEachMeshFolder()
    {
        var tempDir = CreateTempDirectory();
        try
        {
            var sharedMaterial = new UObject { Name = "M_SharedSkin" };
            var sharedTexture = new UObject { Name = "T_SharedSkin_D" };

            var meshA = new ParentMeshStubExporter(
                new UObject { Name = "Mesh_A" },
                "Have_Skeleton/SK_Human/Mesh_A",
                sharedMaterial,
                sharedTexture);
            var meshB = new ParentMeshStubExporter(
                new UObject { Name = "Mesh_B" },
                "Have_Skeleton/SK_Human/Mesh_B",
                sharedMaterial,
                sharedTexture);

            var session = new ExportSession();
            session.Add(meshA);
            session.Add(meshB);

            var results = await session.RunAsync(tempDir, new ExportOptions(), ct: TestContext.Current.CancellationToken);

            Assert.Equal(6, results.Count);
            Assert.All(results, r => Assert.True(r.Success));
            Assert.True(File.Exists(Path.Combine(tempDir, "Have_Skeleton", "SK_Human", "Mesh_A", "Mesh_A.psk")));
            Assert.True(File.Exists(Path.Combine(tempDir, "Have_Skeleton", "SK_Human", "Mesh_A", "M_SharedSkin.json")));
            Assert.True(File.Exists(Path.Combine(tempDir, "Have_Skeleton", "SK_Human", "Mesh_A", "T_SharedSkin_D.png")));
            Assert.True(File.Exists(Path.Combine(tempDir, "Have_Skeleton", "SK_Human", "Mesh_B", "Mesh_B.psk")));
            Assert.True(File.Exists(Path.Combine(tempDir, "Have_Skeleton", "SK_Human", "Mesh_B", "M_SharedSkin.json")));
            Assert.True(File.Exists(Path.Combine(tempDir, "Have_Skeleton", "SK_Human", "Mesh_B", "T_SharedSkin_D.png")));
        }
        finally
        {
            DeleteTempDirectory(tempDir);
        }
    }

    private static string CreateTempDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "CUE4Parse_ExportSessionTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private static void DeleteTempDirectory(string path)
    {
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }
    }

    private sealed class StubExporter(UObject export, string extension) : ExporterBase(export)
    {
        protected override IReadOnlyList<ExportFile> BuildExportFiles(CancellationToken ct = default)
        {
            return [new ExportFile(extension, Encoding.UTF8.GetBytes(ObjectName))];
        }
    }

    private sealed class ParentMeshStubExporter(UObject mesh, string targetFolder, UObject sharedMaterial, UObject sharedTexture) : ExporterBase(mesh)
    {
        protected override IReadOnlyList<ExportFile> BuildExportFiles(CancellationToken ct = default)
        {
            OutputFolderOverride = targetFolder;
            Session.Add(new MaterialWithTextureStubExporter(sharedMaterial, sharedTexture)
            {
                OutputFolderOverride = OutputFolderOverride
            });
            return [new ExportFile("psk", Encoding.UTF8.GetBytes(ObjectName))];
        }
    }

    private sealed class MaterialWithTextureStubExporter(UObject material, UObject texture) : ExporterBase(material)
    {
        protected override IReadOnlyList<ExportFile> BuildExportFiles(CancellationToken ct = default)
        {
            Session.Add(new StubExporter(texture, "png")
            {
                OutputFolderOverride = OutputFolderOverride
            });
            return [new ExportFile("json", Encoding.UTF8.GetBytes(ObjectName))];
        }
    }
}
