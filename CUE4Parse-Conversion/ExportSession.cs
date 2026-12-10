using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using CUE4Parse.GameTypes.Nascar.Assets.Exports;
using CUE4Parse.UE4.Assets.Exports;
using CUE4Parse.UE4.Assets.Exports.Actor;
using CUE4Parse.UE4.Assets.Exports.Animation;
using CUE4Parse.UE4.Assets.Exports.Component.Landscape;
using CUE4Parse.UE4.Assets.Exports.Component.SplineMesh;
using CUE4Parse.UE4.Assets.Exports.Engine;
using CUE4Parse.UE4.Assets.Exports.GeometryCollection;
using CUE4Parse.UE4.Assets.Exports.Houdini;
using CUE4Parse.UE4.Assets.Exports.Material;
using CUE4Parse.UE4.Assets.Exports.Rig;
using CUE4Parse.UE4.Assets.Exports.StaticMesh;
using CUE4Parse.UE4.Assets.Exports.Texture;
using CUE4Parse.UE4.Objects.Engine;
using CUE4Parse.UE4.Objects.Engine.Animation;
using CUE4Parse_Conversion.Exporters;
using CUE4Parse_Conversion.Exporters.Custom;
using CUE4Parse_Conversion.Options;

namespace CUE4Parse_Conversion;

public sealed class ExportSession(Action<StreamingLevelFilterArgs, CancellationToken>? streamingLevelFilter = null) : INotifyPropertyChanged
{
    internal readonly Action<StreamingLevelFilterArgs, CancellationToken>? _streamingLevelFilter = streamingLevelFilter;
    internal readonly SemaphoreSlim _streamingLevelFilterLock = new(1, 1);

    public int MaxDegreeOfParallelism { get; init; } = Environment.ProcessorCount;

    private DirectoryInfo? _baseDirectory;
    internal DirectoryInfo BaseDirectory => _baseDirectory ?? throw new InvalidOperationException("Session is not currently running.");

    private ExportOptions? _options;
    internal ExportOptions Options => _options ?? throw new InvalidOperationException("Session is not currently running.");

    private int _totalQueued;
    public int TotalQueued => Volatile.Read(ref _totalQueued);
    public bool HasQueuedItems => TotalQueued > 0;

    private int _running;
    public bool IsRunning => Volatile.Read(ref _running) == 1;

    private readonly ConcurrentQueue<(IExporter Exporter, string Key)> _roots = new();
    private readonly ConcurrentDictionary<string, string> _paths = new(StringComparer.OrdinalIgnoreCase);

    public ExportSession Add(UObject export)
    {
        return export switch
        {
            UTexture texture => Add(new TextureExporter(texture)),
            UMaterialInterface material => Add(new MaterialExporter(material)),
            USkinnedAsset skinnedAsset => Add(new SkinnedAssetExporter(skinnedAsset)),
            UStaticMesh staticMesh => Add(new StaticMeshExporter(staticMesh)),
            UHoudiniAsset houdiniAsset => Add(new HoudiniAssetExporter(houdiniAsset)),
            UHoudiniStaticMesh houdiniMesh => Add(new HoudiniStaticMeshExporter(houdiniMesh)),
            UIRMesh irMesh => Add(new IRMeshExporter(irMesh)),
            UGeometryCollection geometryCollection => Add(new GeometryCollectionExporter(geometryCollection)),
            USkeleton skeleton => Add(new SkeletonExporter(skeleton)),
            UPoseAsset poseAsset => Add(new PoseAssetExporter(poseAsset)),
            UAnimationAsset animation => Add(new AnimationExporter(animation)),
            UDNAAsset dna => Add(new DnaExporter(dna)),
            UWorld world => Add(new WorldExporter(world)),
            ALandscapeProxy landscape => Add(new LandscapeMeshExporter(landscape)),
            ULandscapeComponent landscape => Add(new LandscapeMeshExporter2(landscape)),
            USplineMeshComponent spline => Add(new SplineMeshExporter(spline)),
            _ => throw new NotSupportedException($"Could not create exporter for export of type '{export.GetType().Name}'.")
        };
    }

    public ExportSession Add(ExporterBase exporter)
    {
        // Scope deduplication by output destination when OutputFolderOverride is set so shared materials/textures
        // are written into each grouped mesh folder, while identical destinations (e.g. shared Animations) stay deduplicated.
        var key = exporter.DeduplicationKey;
        if (!_paths.TryAdd(key, exporter.ObjectPath)) return this;

        exporter._session = this;
        _roots.Enqueue((exporter, key));

        Interlocked.Increment(ref _totalQueued);
        OnPropertyChanged(nameof(TotalQueued));
        OnPropertyChanged(nameof(HasQueuedItems));
        exporter.Log.Debug("Queued for export");
        return this;
    }

    public bool Remove(string objectPath)
    {
        // the exporter stays in _roots but we won't process it, it's fine because nothing actually relies on _roots.Count
        if (IsRunning)
            return false;

        if (_paths.TryRemove(objectPath, out _))
        {
            Interlocked.Decrement(ref _totalQueued);
            OnPropertyChanged(nameof(TotalQueued));
            OnPropertyChanged(nameof(HasQueuedItems));
            return true;
        }

        var removed = 0;
        foreach (var entry in _paths)
        {
            if (string.Equals(entry.Value, objectPath, StringComparison.OrdinalIgnoreCase) &&
                _paths.TryRemove(entry.Key, out _))
            {
                removed++;
            }
        }

        if (removed == 0)
            return false;

        Interlocked.Add(ref _totalQueued, -removed);
        OnPropertyChanged(nameof(TotalQueued));
        OnPropertyChanged(nameof(HasQueuedItems));
        return true;
    }

    public void Clear()
    {
        _roots.Clear();
        _paths.Clear();
        Interlocked.Exchange(ref _totalQueued, 0);
        OnPropertyChanged(nameof(TotalQueued));
        OnPropertyChanged(nameof(HasQueuedItems));
    }

    public async Task<IReadOnlyList<ExportResult>> RunAsync(string baseDirectory, ExportOptions options, IProgress<ExportProgress>? progress = null, CancellationToken ct = default)
    {
        if (Interlocked.Exchange(ref _running, 1) == 1)
            throw new InvalidOperationException("Session is already running.");

        OnPropertyChanged(nameof(IsRunning));
        _baseDirectory = new DirectoryInfo(baseDirectory);
        _options = options;

        var results = new ConcurrentQueue<ExportResult>();
        try
        {
            var parallelOptions = new ParallelOptions { MaxDegreeOfParallelism = MaxDegreeOfParallelism, CancellationToken = ct };
            var current = new List<IExporter>();
            while (true)
            {
                current.Clear();
                while (_roots.TryDequeue(out var entry))
                {
                    ct.ThrowIfCancellationRequested();
                    if (_paths.ContainsKey(entry.Key)) // false = exporter was added but then manually removed
                        current.Add(entry.Exporter);
                }
                if (current.Count == 0) break;

                await Parallel.ForEachAsync(current, parallelOptions, Process).ConfigureAwait(false);
            }
        }
        finally // just in case cancellation is requested, we still need to clear things up
        {
            var stillQueued = TotalQueued;
            var count = results.Count;

            Clear();
            progress?.Report(new ExportProgress(count, count + stillQueued)); // this ensure the last progress reports the actual numbers

            _options = null;
            _baseDirectory = null;
            Interlocked.Exchange(ref _running, 0);
            OnPropertyChanged(nameof(IsRunning));
        }

        return [.. results];

        async ValueTask Process(IExporter exporter, CancellationToken token)
        {
            var result = await exporter.ExportAsync(token).ConfigureAwait(false);
            results.Enqueue(result);

            var stillQueued = Interlocked.Decrement(ref _totalQueued);
            var count = results.Count;
            OnPropertyChanged(nameof(TotalQueued));
            OnPropertyChanged(nameof(HasQueuedItems));

            progress?.Report(new ExportProgress(count, count + stillQueued, result));

        }
    }

    internal string ResolveOutputPath(string savePath, string ext, string? nameSuffix = null)
    {
        var fullPath = Path.Combine(BaseDirectory.FullName, savePath) + nameSuffix + '.' + ext.ToLower();
        var dir = Path.GetDirectoryName(fullPath) ?? throw new InvalidOperationException($"Cannot determine directory for path: {fullPath}");
        Directory.CreateDirectory(dir);
        return fullPath.Replace('/', '\\');
    }

    internal string ResolveOutputPathInFolder(string folder, string fileName, string ext, string? nameSuffix = null)
    {
        var fullPath = Path.Combine(BaseDirectory.FullName, folder, fileName) + nameSuffix + '.' + ext.ToLower();
        var dir = Path.GetDirectoryName(fullPath) ?? throw new InvalidOperationException($"Cannot determine directory for path: {fullPath}");
        Directory.CreateDirectory(dir);
        return fullPath.Replace('/', '\\');
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
