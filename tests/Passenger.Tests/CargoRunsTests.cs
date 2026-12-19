using Passenger.App.Run;

namespace Passenger.Tests;

/// <summary>The programs a Cargo package offers Run, read from <c>cargo metadata --no-deps</c>: its binaries and its
/// examples that are programs, never its library, its tests or a binary that needs features it was not given.</summary>
public class CargoRunsTests
{
    private const string Metadata = """
        {"packages":[
          {"name":"game","manifest_path":"/w/game/Cargo.toml","targets":[
            {"kind":["bin"],"crate_types":["bin"],"name":"game"},
            {"kind":["bin"],"crate_types":["bin"],"name":"tool","required-features":["extra"]},
            {"kind":["lib"],"crate_types":["lib"],"name":"game_lib"},
            {"kind":["example"],"crate_types":["bin"],"name":"demo"},
            {"kind":["example"],"crate_types":["lib"],"name":"not_a_program"},
            {"kind":["test"],"crate_types":["bin"],"name":"it"}]},
          {"name":"other","manifest_path":"/w/other/Cargo.toml","targets":[
            {"kind":["bin"],"crate_types":["bin"],"name":"first"},
            {"kind":["bin"],"crate_types":["bin"],"name":"second"}]}
        ]}
        """;

    [Fact]
    public void A_package_offers_its_binaries_and_its_example_programs() =>
        Assert.Equal(
            ["game: game", "game: example demo", "other: first", "other: second"],
            CargoRuns.Parse(Metadata).Select(t => $"{t.Package}: {(t.Example ? "example " : string.Empty)}{t.Name}"));

    [Fact]
    public void A_configuration_is_named_by_its_package_alone_where_the_binary_shares_its_name() =>
        Assert.Equal(
            ["game", "game: --example demo", "other: first", "other: second"],
            CargoRuns.Parse(Metadata).Select(t => t.Title));

    [Fact]
    public void A_target_runs_from_its_package_by_cargo_run_with_the_arguments_after_two_dashes()
    {
        RunConfiguration configuration = RunConfiguration.OfCargo(new CargoTarget("game", "game", "/w/game/Cargo.toml", Example: false));
        Assert.Equal(["run", "--manifest-path", "/w/game/Cargo.toml", "--bin", "game", "--", "--fast", "3"],
            CargoRuns.Start("cargo", configuration, ["--fast", "3"]).ArgumentList);
        Assert.Equal("/w/game", CargoRuns.Start("cargo", configuration, []).WorkingDirectory);
        RunConfiguration example = RunConfiguration.OfCargo(new CargoTarget("game", "demo", "/w/game/Cargo.toml", Example: true));
        Assert.Equal(["run", "--manifest-path", "/w/game/Cargo.toml", "--example", "demo"], CargoRuns.Start("cargo", example, []).ArgumentList);
    }

    [Fact]
    public void A_generated_cargo_configuration_runs_in_the_terminal_and_is_a_cargo_one() =>
        Assert.True(RunConfiguration.Generate([], cargo: [new CargoTarget("game", "game", "/w/game/Cargo.toml", Example: false)]) is
            [{ IsCargo: true, Generated: true, Console: ConsoleKind.Terminal, Name: "game" }],
            "a Cargo program Run starts is generated as a Cargo configuration in the Terminal window, where a program that reads the keyboard works");
}
