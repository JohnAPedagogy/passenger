using System.Diagnostics;
using System.Text.Json;
using Passenger.App.Web;
using Passenger.Core;

namespace Passenger.App.Run;

/// <summary>A program a Cargo package builds that Run starts: one of its binaries, or one of its examples.</summary>
public sealed record CargoTarget(string Package, string Name, string Manifest, bool Example)
{
    /// <summary>The configuration's name as the toolbar says it: "package: name", an example's "package: example name".</summary>
    public string Title => Example ? $"{Package}: {ExampleFlag} {Name}" : Package == Name ? Package : $"{Package}: {Name}";

    [VerbatimWords("Cargo's own flag for an example, which a configuration of one is named by as a person types it in a shell")]
    private const string ExampleFlag = "--example";
}

/// <summary>Cargo's packages run as Rust programs: the binaries and examples of a folder's packages read from
/// <c>cargo metadata --no-deps</c> (which resolves and fetches nothing and runs no build script), and a target started by
/// <c>cargo run</c>, in the Run window's console or the Terminal window's.</summary>
public static class CargoRuns
{
    /// <summary>The longest <c>cargo metadata</c> is waited for.</summary>
    private static readonly TimeSpan MetadataLimit = TimeSpan.FromSeconds(30);

    /// <summary>The cargo a read or a run would use, null where none is installed.</summary>
    public static string? Find() => RustToolchain.Find("cargo");

    /// <summary>The binaries and examples of the packages <c>cargo metadata --no-deps</c> printed, in the order it lists them.
    /// A binary that needs features (<c>required-features</c>) is left out: <c>cargo run</c> would refuse it as it stands.</summary>
    public static IReadOnlyList<CargoTarget> Parse(string json)
    {
        List<CargoTarget> found = [];
        using JsonDocument document = JsonDocument.Parse(json);
        foreach (JsonElement package in JsonMembers.Items(document.RootElement, "packages"))
        {
            string? name = JsonMembers.Text(package, "name");
            string? manifest = JsonMembers.Text(package, "manifest_path");
            if (name is null || manifest is null)
            {
                continue;
            }
            foreach (JsonElement target in JsonMembers.Items(package, "targets"))
            {
                string? targetName = JsonMembers.Text(target, "name");
                if (targetName is null || JsonMembers.Texts(target, "required-features").Count > 0)
                {
                    continue;
                }
                IReadOnlyList<string> kind = JsonMembers.Texts(target, "kind");
                if (kind.Contains("bin"))
                {
                    found.Add(new CargoTarget(name, targetName, manifest, Example: false));
                }
                else if (kind.Contains("example") && JsonMembers.Texts(target, "crate_types").Contains("bin"))
                {
                    found.Add(new CargoTarget(name, targetName, manifest, Example: true));
                }
            }
        }
        return found;
    }

    /// <summary>The targets of the packages <paramref name="manifest"/> belongs to, read by <paramref name="cargo"/> in its
    /// folder; the reason it could not be read where it could not (a package that believes it is in a workspace that does not
    /// name it, for one).</summary>
    public static async Task<(IReadOnlyList<CargoTarget> Targets, string? Problem)> ReadAsync(string cargo, string manifest, CancellationToken cancel)
    {
        ProcessStartInfo start = ChildProcesses.Command(cargo,
            ["metadata", "--no-deps", "--offline", "--format-version", "1", "--manifest-path", manifest], Path.GetDirectoryName(manifest));
        ChildResult result = await ChildProcesses.RunAsync(start, limit: MetadataLimit, cancel: cancel);
        if (!result.Succeeded)
        {
            return ([], result.Error.Length > 0 ? ChildResult.FirstLineOf(result.Error) : "cargo metadata exited with " + result.ExitCode.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        try
        {
            return (Parse(result.Output), null);
        }
        catch (JsonException error)
        {
            return ([], $"cargo metadata's output did not read: {error.Message}");
        }
    }

    /// <summary>How a target starts: <c>cargo run</c> on its package's manifest, the arguments after <c>--</c>, in the
    /// configuration's working folder (relative to its package's), else its package's own.</summary>
    public static ProcessStartInfo Start(string cargo, RunConfiguration configuration, IReadOnlyList<string> extra)
    {
        List<string> arguments = ["run", "--manifest-path", configuration.Project, configuration.CargoExample ? "--example" : "--bin", configuration.CargoTarget];
        if (extra.Count > 0)
        {
            arguments.Add("--");
            arguments.AddRange(extra);
        }
        string own = Path.GetDirectoryName(configuration.Project)!;
        return ChildProcesses.Command(cargo, arguments, configuration.WorkingDirectory.Length > 0 ? Path.Combine(own, configuration.WorkingDirectory) : own);
    }
}
