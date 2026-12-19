using Passenger.Core;
using Passenger.Workspace;

namespace Passenger.App.Run;

/// <summary>Run of a Cargo package's binary or example (<see cref="RunKind.Cargo"/>): <c>cargo run</c> on its package,
/// started in the Terminal window (or the Run window's console where the configuration says), as Run's program: Stop and
/// Rerun end it as they end any. A folder not trusted runs none, as cargo runs the package's build scripts.</summary>
public sealed partial class BuildRunController
{
    /// <summary>Runs a Cargo configuration; null once it runs, else why it could not, said.</summary>
    private async Task<Words?> RunCargoAsync(RunConfiguration chosen, string? arguments, Working work)
    {
        using IDisposable held = BackgroundWork.Scope();
        if (Untrusted() is { } untrusted)
        {
            return Said(untrusted);
        }
        if (await parts.Editors.SaveAllLandedAsync(work, work.Stopping) is { } unsaved)
        {
            return Said(unsaved);
        }
        if (!File.Exists(chosen.Project))
        {
            return Said(LaunchWords.CannotRun(chosen.Name, CargoWords.ManifestGone(PathNames.Shown(chosen.Project, session.Folder))));
        }
        if (CargoRuns.Find() is not { } cargo)
        {
            return Said(LaunchWords.CannotRun(chosen.Name, CargoWords.NoCargo));
        }
        IReadOnlyList<string> extra = CommandLine.Split(arguments ?? chosen.Arguments);
        System.Diagnostics.ProcessStartInfo start = CargoRuns.Start(cargo, chosen, extra);
        Words running = CargoWords.Running(chosen.Name, string.Join(' ', start.ArgumentList));
        ran = chosen.Name;
        RunProject = Path.GetDirectoryName(chosen.Project)!;
        session.RunPlan = null;
        parts.Views.Run.Fold = null;
        UnfollowWatched();
        Dictionary<string, string> variables = new(chosen.Environment);
        if (chosen.Console == ConsoleKind.Terminal)
        {
            return await RunInTerminalAsync(chosen.Name, start, variables, running, work);
        }
        parts.Views.Run.Clear();
        editorConsole = string.Empty;
        ShowInRun(null);
        session.InTerminal = null;
        parts.Views.Run.SetRunning(true);
        parts.Dock.Show(ToolWindowIds.Run);
        Running(work, running);
        return Started(await session.Runner.StartAsync(start, variables));
    }
}
