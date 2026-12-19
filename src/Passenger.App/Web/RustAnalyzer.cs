using System.Diagnostics;
using Passenger.App.Godot;
using Passenger.Core;
using Passenger.Lsp;

namespace Passenger.App.Web;

/// <summary>Rust's language server, rust-analyzer, which runs as a program of its own rather than on Node.js: the one of
/// CARGO_HOME's or <c>~/.cargo/bin</c> (rustup's, or <c>cargo install</c>'s), else the first on the PATH, started on a
/// folder trusted alone, as it runs the project's build scripts and procedural macros through cargo.</summary>
internal static class RustAnalyzer
{
    private const string Program = "rust-analyzer";

    /// <summary>The rust-analyzer a start would run, null where none is installed.</summary>
    public static string? Find() => RustToolchain.Find(Program);

    /// <summary>The server for a folder, connected and initialized: none (<see cref="GodotScripts.Unstarted"/>, its files
    /// Passenger's own reading's) while the folder is not trusted, none to run (<see cref="GodotScripts.Unavailable"/>) where
    /// rust-analyzer is not installed.</summary>
    public static Func<CancellationToken, Task<LanguageSession>> Start(string folder, string logFolder) => cancel =>
    {
        if (!WorkspaceTrust.Trusts(folder))
        {
            throw new GodotScripts.Unstarted();
        }
        string program = Find() ?? throw new GodotScripts.Unavailable(
            Words.Verbatim("rust-analyzer is not installed: install it with `rustup component add rust-analyzer` or your system's package."),
            Words.Verbatim("rust-analyzer is not installed"));
        Directory.CreateDirectory(logFolder);
        ProcessStartInfo process = ChildProcesses.Command(program, [], folder);
        return LanguageSession.StartAsync(new ServerStart(process, folder, logFolder, ClientCapabilities.Web, new { }), cancel);
    };
}

/// <summary>Where Rust's programs are found: CARGO_HOME's <c>bin</c> or <c>~/.cargo/bin</c> (rustup's, or <c>cargo install</c>'s),
/// else the first on the PATH.</summary>
internal static class RustToolchain
{
    /// <summary>The program of that name (<c>cargo</c>, <c>rust-analyzer</c>), null where none is installed.</summary>
    public static string? Find(string program)
    {
        string name = OperatingSystem.IsWindows() ? program + ".exe" : program;
        List<string> homes = [];
        if (Environment.GetEnvironmentVariable("CARGO_HOME") is { Length: > 0 } cargo)
        {
            homes.Add(cargo);
        }
        homes.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".cargo"));
        foreach (string home in homes)
        {
            string candidate = Path.Combine(home, "bin", name);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }
        return Programs.OnPath(program);
    }
}
