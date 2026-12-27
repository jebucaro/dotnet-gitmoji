using CliFx.Infrastructure;
using DotnetGitmoji.Commands;
using DotnetGitmoji.Models;
using DotnetGitmoji.Services;
using NSubstitute;
using Spectre.Console;

namespace DotnetGitmoji.Tests;

[Collection(SpectreConsoleCollection.Name)]
public class CommandMarkTests
{
    private readonly IGitService _gitService = Substitute.For<IGitService>();
    private readonly IConfigurationService _configService = Substitute.For<IConfigurationService>();

    public CommandMarkTests()
    {
        _gitService.DetectHuskyKindAsync().Returns(HuskyInstallKind.None);
        _configService.LoadAsync().Returns(new ToolConfiguration());
    }

    [Fact]
    public async Task Init_MarksSuccess()
    {
        _configService.CreateRepoConfigAsync().Returns("/repo/.gitmojirc.json");
        InitCommand command = new(_gitService, _configService) { CreateConfig = true };

        string output = await CaptureAsync(() => command.ExecuteAsync(new FakeInMemoryConsole()));

        Assert.Contains("✔ prepare-commit-msg hook installed", output);
        Assert.Contains("✔ .gitmojirc.json created", output);
    }

    [Fact]
    public async Task Init_WhenHuskyNetDetected_MarksSuccess()
    {
        _gitService.DetectHuskyKindAsync().Returns(HuskyInstallKind.HuskyNetShell);
        InitCommand command = new(_gitService, _configService) { Mode = "shell" };

        string output = await CaptureAsync(() => command.ExecuteAsync(new FakeInMemoryConsole()));

        Assert.Contains("✔ Husky.Net", output);
    }

    [Fact]
    public async Task Init_WhenConfigExists_MarksWarning()
    {
        _configService.CreateRepoConfigAsync().Returns((string?)null);
        InitCommand command = new(_gitService, _configService) { CreateConfig = true };

        string output = await CaptureAsync(() => command.ExecuteAsync(new FakeInMemoryConsole()));

        Assert.Contains("⚠ .gitmojirc.json already exists", output);
    }

    [Fact]
    public async Task Remove_MarksSuccess()
    {
        _gitService.FindHookFileAsync().Returns(Path.Combine(".git", "hooks", "prepare-commit-msg"));
        RemoveCommand command = new(_gitService, _configService);

        string output = await CaptureAsync(() => command.ExecuteAsync(new FakeInMemoryConsole()));

        Assert.Contains("✔ prepare-commit-msg hook removed", output);
    }

    [Fact]
    public async Task Update_MarksSuccess()
    {
        UpdateCommand command = new(Substitute.For<IGitmojiProvider>(), _configService);

        string output = await CaptureAsync(() => command.ExecuteAsync(new FakeInMemoryConsole()));

        Assert.Contains("✔ Gitmoji list updated", output);
    }

    // The commands write to the global console, so swap it for the duration of the call.
    private static async Task<string> CaptureAsync(Func<ValueTask> action)
    {
        StringWriter output = new();
        IAnsiConsole original = AnsiConsole.Console;
        IAnsiConsole console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Out = new AnsiConsoleOutput(output),
            Ansi = AnsiSupport.No,
            ColorSystem = ColorSystemSupport.NoColors,
            Interactive = InteractionSupport.No
        });
        console.Profile.Width = 200;
        console.Profile.Capabilities.Unicode = true;
        AnsiConsole.Console = console;
        try
        {
            await action();
        }
        finally
        {
            AnsiConsole.Console = original;
        }

        return output.ToString();
    }
}