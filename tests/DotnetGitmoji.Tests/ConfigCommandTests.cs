using CliFx;
using CliFx.Infrastructure;
using DotnetGitmoji.Commands;
using DotnetGitmoji.Services;
using DotnetGitmoji.Theming;
using NSubstitute;
using Spectre.Console;

namespace DotnetGitmoji.Tests;

[Collection(SpectreConsoleCollection.Name)]
public class ConfigCommandTests
{
    private const string PositiveIntegerErrorFragment = "positive integer";
    private const string HttpsUrlErrorFragment = "HTTPS URL";

    private readonly IConfigurationService _configService = Substitute.For<IConfigurationService>();
    private readonly IGitService _gitService = Substitute.For<IGitService>();

    private ConfigCommand CreateCommand()
    {
        return new ConfigCommand(_configService, _gitService);
    }

    [Fact]
    public async Task ExecuteAsync_WhenNotInGitRepository_ThrowsCommandException()
    {
        _gitService.GetRepositoryRootAsync()
            .Returns(Task.FromException<string>(
                new InvalidOperationException("Not a git repository. Run 'git init' to initialize one.")));

        ConfigCommand command = CreateCommand();
        FakeInMemoryConsole console = new();

        CommandException ex = await Assert.ThrowsAsync<CommandException>(() => command.ExecuteAsync(console).AsTask());

        Assert.Contains("Not a git repository", ex.Message, StringComparison.OrdinalIgnoreCase);
        await _configService.DidNotReceive().LoadAsync();
    }

    [Fact]
    public async Task ExecuteAsync_WhenLoadConfigThrowsIoException_ThrowsFriendlyCommandException()
    {
        _configService.LoadAsync()
            .Returns(Task.FromException<Models.ToolConfiguration>(
                new IOException("config file locked")));

        ConfigCommand command = CreateCommand();
        FakeInMemoryConsole console = new();

        CommandException ex = await Assert.ThrowsAsync<CommandException>(() => command.ExecuteAsync(console).AsTask());

        Assert.Contains("Failed to load configuration", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("config file locked", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ValidateMaxTitleLengthInput_WhenEmpty_ReturnsSuccess()
    {
        ValidationResult result = ConfigCommand.ValidateMaxTitleLengthInput(string.Empty, Themes.Default);

        Assert.True(result.Successful);
    }

    [Fact]
    public void ValidateMaxTitleLengthInput_WhenPositiveInteger_ReturnsSuccess()
    {
        ValidationResult result = ConfigCommand.ValidateMaxTitleLengthInput("72", Themes.Default);

        Assert.True(result.Successful);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("abc")]
    [InlineData("1.5")]
    public void ValidateMaxTitleLengthInput_WhenInvalidInput_ReturnsError(string input)
    {
        ValidationResult result = ConfigCommand.ValidateMaxTitleLengthInput(input, Themes.Default);

        Assert.False(result.Successful);
        Assert.Contains(PositiveIntegerErrorFragment, result.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ValidateGitmojisUrl_WhenHttpsUrl_ReturnsSuccess()
    {
        ValidationResult result = ConfigCommand.ValidateGitmojisUrl("https://gitmoji.dev/api/gitmojis", Themes.Default);

        Assert.True(result.Successful);
    }

    [Theory]
    [InlineData("http://gitmoji.dev/api/gitmojis")]
    [InlineData("ftp://gitmoji.dev")]
    [InlineData("not-a-url")]
    public void ValidateGitmojisUrl_WhenNonHttpsOrInvalidUrl_ReturnsError(string url)
    {
        ValidationResult result = ConfigCommand.ValidateGitmojisUrl(url, Themes.Default);

        Assert.False(result.Successful);
        Assert.Contains(HttpsUrlErrorFragment, result.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void FormatEmojiChoice_WhenEmoji_ReturnsEmojiLabel()
    {
        string result = ConfigCommand.FormatEmojiChoice(Models.EmojiFormat.Emoji);

        Assert.Contains("Emoji", result);
    }

    [Fact]
    public void FormatEmojiChoice_WhenCode_ReturnsCodeLabel()
    {
        string result = ConfigCommand.FormatEmojiChoice(Models.EmojiFormat.Code);

        Assert.Contains("Code", result);
    }

    [Fact]
    public void ParseScopes_WhenInputIsEmpty_ReturnsNull()
    {
        Assert.Null(ConfigCommand.ParseScopes(string.Empty));
    }

    [Fact]
    public void ParseScopes_WhenInputIsWhitespace_ReturnsNull()
    {
        Assert.Null(ConfigCommand.ParseScopes("   "));
    }

    [Theory]
    [InlineData("api,core", new[] { "api", "core" })]
    [InlineData(" api , core , ui ", new[] { "api", "core", "ui" })]
    [InlineData("single", new[] { "single" })]
    public void ParseScopes_WhenCommaSeparated_ReturnsTrimmedArray(string input, string[] expected)
    {
        string[]? result = ConfigCommand.ParseScopes(input);

        Assert.Equal(expected, result);
    }

    [Fact]
    public void BuildSettingsSummary_SplitsRepoSettingsFromGlobalTheme()
    {
        Models.ToolConfiguration config = new() { MaxTitleLength = 60, Scopes = ["api", "core"] };

        string summary = Render(ConfigCommand.BuildSettingsSummary(config, "monokai", null));

        int repoHeader = summary.IndexOf(".gitmojirc.json", StringComparison.Ordinal);
        int globalHeader = summary.IndexOf("global config", StringComparison.Ordinal);
        Assert.True(repoHeader >= 0 && globalHeader > repoHeader);
        Assert.InRange(summary.IndexOf("Max title length: 60", StringComparison.Ordinal), repoHeader, globalHeader);
        Assert.InRange(summary.IndexOf("Scopes: api, core", StringComparison.Ordinal), repoHeader, globalHeader);
        Assert.True(summary.IndexOf("Theme: monokai", StringComparison.Ordinal) > globalHeader);
        Assert.DoesNotContain("DOTNET_GITMOJI_THEME", summary);
    }

    [Fact]
    public void BuildSettingsSummary_WithoutLimitOrScopes_SaysSo()
    {
        Models.ToolConfiguration config = new() { MaxTitleLength = null, Scopes = null };

        string summary = Render(ConfigCommand.BuildSettingsSummary(config, "default", null));

        Assert.Contains("Max title length: no limit", summary);
        Assert.Contains("Scopes: (none)", summary);
    }

    [Fact]
    public void BuildSettingsSummary_EscapesMarkupInUserValues()
    {
        Models.ToolConfiguration config = new()
        {
            Scopes = ["[api]", "a[/]"],
            GitmojisUrl = "https://example.com/[x]"
        };

        string summary = Render(ConfigCommand.BuildSettingsSummary(config, "default", null));

        Assert.Contains("[api], a[/]", summary);
        Assert.Contains("https://example.com/[x]", summary);
    }

    [Fact]
    public void BuildSettingsSummary_ShowsEmojiShortcodesInUserValuesLiterally()
    {
        Models.ToolConfiguration config = new()
        {
            Scopes = [":bug:", ":sparkles:"],
            GitmojisUrl = "https://example.com:8080/:art:"
        };

        string summary = Render(ConfigCommand.BuildSettingsSummary(config, "default", null))
            .Replace("\u200B", string.Empty);

        Assert.Contains("Scopes: :bug:, :sparkles:", summary);
        Assert.Contains("Gitmojis API URL: https://example.com:8080/:art:", summary);
    }

    [Fact]
    public void BuildSettingsSummary_WhenThemeEnvironmentVariableSet_NotesTheOverride()
    {
        string summary = Render(ConfigCommand.BuildSettingsSummary(new(), "monokai", "catppuccin-mocha"));

        Assert.Contains("DOTNET_GITMOJI_THEME is set to 'catppuccin-mocha' and overrides the saved theme", summary);
    }

    [Theory]
    [InlineData("")]
    [InlineData("no-such-theme")]
    public void BuildSettingsSummary_WhenThemeEnvironmentVariableIsIgnored_HasNoOverrideNote(string envTheme)
    {
        string summary = Render(ConfigCommand.BuildSettingsSummary(new(), "monokai", envTheme));

        Assert.DoesNotContain("DOTNET_GITMOJI_THEME", summary);
    }

    private static string Render(string markup)
    {
        StringWriter output = new();
        IAnsiConsole console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Out = new AnsiConsoleOutput(output),
            Ansi = AnsiSupport.No,
            ColorSystem = ColorSystemSupport.NoColors
        });
        console.Profile.Width = 200;
        console.MarkupLine(markup);
        return output.ToString();
    }
}