using Passenger.App.Web;
using Passenger.Core;
using Passenger.Workspace;

namespace Passenger.App.Run;

/// <summary>The open folder's Cargo packages: its Cargo.toml files found among those the index's walk lists, never by a walk
/// of their own, each read by <c>cargo metadata --no-deps</c> (<see cref="CargoRuns.ReadAsync"/>) off the window's thread, in a
/// folder trusted alone, and again as a Cargo.toml comes, goes or is written or the folder comes to be trusted; the run
/// configurations take their binaries and examples. A UI-thread object of its <see cref="ProjectSession"/>.</summary>
public sealed class CargoFiles(ProjectSession session)
{
    /// <summary>The most Cargo.toml files asked about, so a folder of thousands of fixtures cannot flood the configurations.</summary>
    private const int ManifestLimit = 50;

    private const string ManifestName = "Cargo.toml";

    /// <summary>The Cargo.toml files the index lists, outside hidden and build folders, by their full paths; touched only by the reads.</summary>
    private readonly SortedSet<string> manifests = new(StringComparer.Ordinal);

    private readonly TaskCompletionSource firstWalk = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Task reading = Task.CompletedTask;
    private bool saidNoCargo;

    /// <summary>The targets as last read, by their packages' manifests' order.</summary>
    public IReadOnlyList<CargoTarget> Targets { get; private set; } = [];

    /// <summary>The targets read changed.</summary>
    public event EventHandler? Changed;

    /// <summary>Done once the folder's first walk has been read for its packages, and after it each later read.</summary>
    public Task Read => firstWalk.Task.IsCompleted ? reading : firstWalk.Task;

    /// <summary>A walk of the folder landed: its Cargo.toml files are those it lists.</summary>
    public void Walked(string root, IReadOnlyList<string> files)
    {
        UiThread.Check();
        ReadAgain(walk: true, () =>
        {
            manifests.Clear();
            foreach (string relative in files.Where(IsManifest))
            {
                manifests.Add(Path.Join(root, relative));
            }
        });
    }

    /// <summary>Files the index put in and took out after a walk.</summary>
    public void CameAndWent(string root, IReadOnlyList<string> came, IReadOnlyList<string> gone)
    {
        UiThread.Check();
        if (!came.Concat(gone).Any(relative => IsManifest(relative) || IsTargetSource(relative)))
        {
            return;
        }
        ReadAgain(walk: false, () =>
        {
            foreach (string relative in gone)
            {
                manifests.Remove(Path.Join(root, relative));
            }
            foreach (string relative in came.Where(IsManifest))
            {
                manifests.Add(Path.Join(root, relative));
            }
        });
    }

    /// <summary>Files the folder watcher saw written: read again where a Cargo.toml is among them, or every change was lost.</summary>
    public void FilesChanged(IEnumerable<string> paths, bool every)
    {
        UiThread.Check();
        if (every || paths.Any(p => Path.GetFileName(p) == ManifestName))
        {
            ReadAgain(walk: false, null);
        }
    }

    /// <summary>The folder's trust changed: read again, as a folder not trusted has no targets.</summary>
    public void TrustChanged()
    {
        UiThread.Check();
        ReadAgain(walk: false, null);
    }

    /// <summary>Whether a file a package's targets come from, that Cargo finds by where it stands (a <c>src/main.rs</c>, a file
    /// of <c>src/bin</c> or <c>examples</c>), came or went: its binaries or examples change with it, so the packages are read again.</summary>
    private static bool IsTargetSource(string relative)
    {
        string[] steps = relative.Split('/', '\\');
        return relative.EndsWith(".rs", StringComparison.Ordinal) && !IgnoredFolders.AnyHidden(Path.GetDirectoryName(relative.AsSpan())) && !steps.SkipLast(1).Contains("target")
            && (steps[^1] == "main.rs" || steps.SkipLast(1).Contains("examples") || steps.Length >= 3 && steps[^3] == "src" && steps[^2] == "bin");
    }

    private static bool IsManifest(string relative) =>
        Path.GetFileName(relative) == ManifestName && !IgnoredFolders.AnyHidden(Path.GetDirectoryName(relative.AsSpan()))
        && !relative.Split('/', '\\').SkipLast(1).Contains("target");

    private void ReadAgain(bool walk, Action? change)
    {
        if (session.Folder is not { } top)
        {
            return;
        }
        Task previous = reading;
        reading = ReadAsync();

        async Task ReadAsync()
        {
            try
            {
                await previous;
                if (session.IsEnded)
                {
                    return;
                }
                bool trusted = WorkspaceTrust.Trusts(top);
                IReadOnlyList<CargoTarget> found = await BackgroundWork.Run(async () =>
                {
                    change?.Invoke();
                    return trusted ? await ReadManifestsAsync(top) : [];
                });
                if (!session.IsEnded && !Same(found, Targets))
                {
                    Targets = found;
                    session.Configurations.ConfigureCargo(found);
                    Changed?.Invoke(this, EventArgs.Empty);
                }
            }
            catch (Exception error)
            {
                IdeErrors.Report(error);
            }
            finally
            {
                if (walk)
                {
                    firstWalk.TrySetResult();
                }
            }
        }
    }

    /// <summary>Every manifest asked, the outermost first, one that an earlier read already found a package of left out (a
    /// workspace's members come with its root); one that cargo cannot read left out, said in the IDE's log.</summary>
    private async Task<IReadOnlyList<CargoTarget>> ReadManifestsAsync(string top)
    {
        List<string> asked = [.. manifests.OrderBy(m => m.Count(c => c is '/' or '\\')).ThenBy(m => m, StringComparer.Ordinal).Take(ManifestLimit)];
        if (asked.Count == 0)
        {
            return [];
        }
        if (CargoRuns.Find() is not { } cargo)
        {
            if (!saidNoCargo)
            {
                saidNoCargo = true;
                IdeErrors.Write($"Cargo is not installed (not in CARGO_HOME, ~/.cargo/bin or the PATH), so the Rust programs of {top} are not offered to Run");
            }
            return [];
        }
        List<CargoTarget> targets = [];
        HashSet<string> covered = new(StringComparer.Ordinal);
        foreach (string manifest in asked)
        {
            if (covered.Contains(PathNames.Canonical(manifest)))
            {
                continue;
            }
            (IReadOnlyList<CargoTarget> read, string? problem) = await CargoRuns.ReadAsync(cargo, manifest, CancellationToken.None);
            if (problem is not null)
            {
                IdeErrors.Write($"Cargo could not read {manifest}: {problem}");
                continue;
            }
            foreach (CargoTarget target in read)
            {
                covered.Add(PathNames.Canonical(target.Manifest));
                if (!targets.Any(t => t.Manifest == target.Manifest && t.Name == target.Name && t.Example == target.Example))
                {
                    targets.Add(target);
                }
            }
        }
        return targets;
    }

    private static bool Same(IReadOnlyList<CargoTarget> one, IReadOnlyList<CargoTarget> other) => one.SequenceEqual(other);
}
