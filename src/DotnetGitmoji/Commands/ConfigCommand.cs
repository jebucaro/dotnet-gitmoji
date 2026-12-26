using CliFx;
using CliFx.Binding;
using CliFx.Infrastructure;
using DotnetGitmoji.Models;
using DotnetGitmoji.Services;
using DotnetGitmoji.Theming;
using Spectre.Console;
using System.Globalization;
using System.Text.RegularExpressions;

namespace DotnetGitmoji.Commands;

[Command("config")]
public sealed partial class ConfigCommand : ICommand
{
    private readonly IConfigurationService _configurationService;
    private readonly IGitService _gitService;

    public ConfigCommand(IConfigurationService configurationService, IGitService gitService)
    {
        _configurationService = configurationService;
        _gitService = gitService;
    }

    public async ValueTask ExecuteAsync(IConsole console)
    {
        // The wizard saves to .gitmojirc.json at the repo root, so like init it is part of the
        // in-repo setup flow.
        try
        {
            await _gitService.GetRepositoryRootAsync();
        }
        catch (InvalidOperationException ex)
        {
            throw new CommandException(ex.Message, 1);
        }

        ToolConfiguration config = null!;
        try
        {
            await AnsiConsole.Status()
                .StartAsync("Loading configuration...",
                    async _ => { config = await _configurationService.LoadAsync(); });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new CommandException($"Failed to load configuration: {ex.Message}", 1);
        }

        ThemePalette theme = Themes.Resolve(config.Theme);

        WriteSection(theme, "Message Format");
        EmojiFormat emojiFormat = await AnsiConsole.PromptAsync(
            new SelectionPrompt<EmojiFormat>()
                .Title("Select emoji format:")
                .PageSize(5)
                .HighlightStyle(new Style(theme.SelectionMarker))
                .UseConverter(FormatEmojiChoice)
                .AddChoices(EmojiFormat.Emoji, EmojiFormat.Code)
                .DefaultValue(config.EmojiFormat));
        AnsiConsole.MarkupLine($"Emoji format: {Markup.Escape(FormatEmojiChoice(emojiFormat))}");
        bool normalizeCommitFormat = await AnsiConsole.ConfirmAsync(
            "Normalize commit format to 'emoji: title' (adds ': ' even without scope)?",
            config.NormalizeCommitFormat);
        bool capitalizeTitle = await AnsiConsole.ConfirmAsync("Capitalize commit title?", config.CapitalizeTitle);

        WriteSection(theme, "Scope");
        bool scopePrompt = await AnsiConsole.ConfirmAsync("Prompt for scope?", config.ScopePrompt);
        string[]? scopes = await PromptScopesAsync(config);

        WriteSection(theme, "Body & Title");
        bool messagePrompt = await AnsiConsole.ConfirmAsync("Prompt for commit message?", config.MessagePrompt);
        (int? maxTitleLength, bool trimTitleWhenExceeded) = await PromptMaxTitleLengthAsync(config, theme);

        WriteSection(theme, "Display");
        bool showSemverBadge =
            await AnsiConsole.ConfirmAsync("Show semver badge in gitmoji selector?", config.ShowSemverBadge);

        WriteSection(theme, "Git Behavior");
        bool autoAdd =
            await AnsiConsole.ConfirmAsync("Auto-add changes before commit? (client mode only)", config.AutoAdd);
        bool signedCommit =
            await AnsiConsole.ConfirmAsync("Sign commits with GPG? (client mode only)", config.SignedCommit);
        bool enforceConvention = await AnsiConsole.ConfirmAsync(
            "Enforce gitmoji convention on all commits (including IDE/non-interactive)?",
            config.EnforceConvention);

        WriteSection(theme, "Advanced");
        string gitmojisUrl = await AnsiConsole.PromptAsync(
            new TextPrompt<string>("Gitmojis API URL:")
                .DefaultValue(config.GitmojisUrl)
                .Validate(url => ValidateGitmojisUrl(url, theme)));

        WriteSection(theme, "Theme",
            "Personal preference, saved to your global config, never to the team's .gitmojirc.json");
        SelectionPrompt<string> themePrompt = new SelectionPrompt<string>()
            .Title("Select color theme:")
            .PageSize(Themes.Names.Count + 1)
            .HighlightStyle(new Style(theme.SelectionMarker))
            .AddChoices(Themes.Names);
        if (config.Theme is not null)
        {
            themePrompt.DefaultValue(config.Theme);
        }

        string selectedTheme = await AnsiConsole.PromptAsync(themePrompt);
        AnsiConsole.MarkupLine(
            $"Theme: {Markup.Escape(selectedTheme)} (personal setting, saved to the global config)");

        config.EmojiFormat = emojiFormat;
        config.NormalizeCommitFormat = normalizeCommitFormat;
        config.CapitalizeTitle = capitalizeTitle;
        config.ScopePrompt = scopePrompt;
        config.Scopes = scopes;
        config.MessagePrompt = messagePrompt;
        config.MaxTitleLength = maxTitleLength;
        config.TrimTitleWhenExceeded = trimTitleWhenExceeded;
        config.ShowSemverBadge = showSemverBadge;
        config.Theme = null; // personal setting — kept out of .gitmojirc.json, saved globally below
        config.AutoAdd = autoAdd;
        config.SignedCommit = signedCommit;
        config.EnforceConvention = enforceConvention;
        config.GitmojisUrl = gitmojisUrl;

        try
        {
            await AnsiConsole.Status()
                .StartAsync("Saving configuration...",
                    async _ =>
                    {
                        await _configurationService.SaveAsync(config);
                        await _configurationService.SaveThemePreferenceAsync(selectedTheme);
                    });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new CommandException($"Failed to save configuration: {ex.Message}", 1);
        }

        AnsiConsole.MarkupLine(BuildSettingsSummary(
            config, selectedTheme,
            Environment.GetEnvironmentVariable(ConfigurationService.ThemeEnvironmentVariable)));
        AnsiConsole.MarkupLine(
            $"[{theme.SuccessMarkup}]✔[/] Configuration saved to [{theme.MutedMarkup}].gitmojirc.json[/]");
    }

    internal const int RecommendedMaxTitleLength = 72;

    private static async Task<(int? MaxTitleLength, bool TrimTitleWhenExceeded)> PromptMaxTitleLengthAsync(
        ToolConfiguration config, ThemePalette theme)
    {
        bool limitTitleLength = await AnsiConsole.ConfirmAsync(
            "Limit maximum commit title length?", config.MaxTitleLength is not null);

        int? maxTitleLength = null;
        if (limitTitleLength)
        {
            string hint = config.MaxTitleLength is not null
                ? $"current: {config.MaxTitleLength.Value}, recommended: {RecommendedMaxTitleLength}"
                : $"recommended: {RecommendedMaxTitleLength}";
            int suggestedLength = config.MaxTitleLength ?? RecommendedMaxTitleLength;
            string input = await AnsiConsole.PromptAsync(
                new TextPrompt<string>($"Maximum commit title length ({hint}):")
                    .DefaultValue(suggestedLength.ToString(CultureInfo.InvariantCulture))
                    .Validate(value => ValidateMaxTitleLengthInput(value, theme)));
            maxTitleLength = int.Parse(input, NumberStyles.None, CultureInfo.InvariantCulture);
        }

        bool trim = false;
        if (maxTitleLength is not null)
        {
            trim = await AnsiConsole.ConfirmAsync(
                "Trim titles that exceed the maximum length? (interactive prompts only)",
                config.TrimTitleWhenExceeded);
        }

        return (maxTitleLength, trim);
    }

    private static async Task<string[]?> PromptScopesAsync(ToolConfiguration config)
    {
        if (config.Scopes is not { Length: > 0 })
        {
            string input = await AnsiConsole.PromptAsync(
                new TextPrompt<string>("Predefined scopes (comma-separated, leave empty to skip):")
                    .AllowEmpty());
            return ParseScopes(input);
        }

        bool keep = await AnsiConsole.ConfirmAsync(
            $"Keep existing predefined scopes ({string.Join(", ", config.Scopes)})?", true);
        if (keep)
        {
            return config.Scopes;
        }

        string scopesInput = await AnsiConsole.PromptAsync(
            new TextPrompt<string>("Enter predefined scopes (comma-separated, leave empty to clear):")
                .AllowEmpty());
        return ParseScopes(scopesInput);
    }

    internal static string[]? ParseScopes(string input)
    {
        return string.IsNullOrWhiteSpace(input)
            ? null
            : input.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    internal static string FormatEmojiChoice(EmojiFormat format)
    {
        return format == EmojiFormat.Emoji ? "Emoji (🐛)" : "Code (:\u200Bbug:)";
        // zero-width space breaks Spectre.Console :name: emoji pattern
    }

    internal static ValidationResult ValidateMaxTitleLengthInput(string input, ThemePalette theme)
    {
        return string.IsNullOrWhiteSpace(input) ||
               (int.TryParse(input, NumberStyles.None, CultureInfo.InvariantCulture, out int value) && value > 0)
            ? ValidationResult.Success()
            : ValidationResult.Error($"[{theme.ErrorMarkup}]Must be a positive integer or empty[/]");
    }

    internal static ValidationResult ValidateGitmojisUrl(string url, ThemePalette theme)
    {
        return Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) && uri.Scheme == Uri.UriSchemeHttps
            ? ValidationResult.Success()
            : ValidationResult.Error($"[{theme.ErrorMarkup}]Must be a valid HTTPS URL[/]");
    }

    // envTheme is the raw DOTNET_GITMOJI_THEME value. An unknown name is ignored on load, so it
    // overrides nothing.
    internal static string BuildSettingsSummary(ToolConfiguration config, string theme, string? envTheme)
    {
        List<string> lines =
        [
            "",
            "[bold]Saved to .gitmojirc.json:[/]",
            Setting("Emoji format", FormatEmojiChoice(config.EmojiFormat)),
            Setting("Normalize commit format", YesNo(config.NormalizeCommitFormat)),
            Setting("Capitalize title", YesNo(config.CapitalizeTitle)),
            Setting("Prompt for scope", YesNo(config.ScopePrompt)),
            Setting("Scopes", config.Scopes is { Length: > 0 } ? string.Join(", ", config.Scopes) : "(none)"),
            Setting("Prompt for message", YesNo(config.MessagePrompt)),
            Setting("Max title length",
                config.MaxTitleLength?.ToString(CultureInfo.InvariantCulture) ?? "no limit"),
            Setting("Trim long titles", YesNo(config.TrimTitleWhenExceeded)),
            Setting("Semver badge", YesNo(config.ShowSemverBadge)),
            Setting("Auto-add", YesNo(config.AutoAdd)),
            Setting("Signed commits", YesNo(config.SignedCommit)),
            Setting("Enforce convention", YesNo(config.EnforceConvention)),
            Setting("Gitmojis API URL", config.GitmojisUrl),
            "[bold]Saved to global config:[/]",
            Setting("Theme", theme)
        ];

        if (Themes.IsKnown(envTheme))
        {
            lines.Add(Markup.Escape(
                $"  Note: {ConfigurationService.ThemeEnvironmentVariable} is set to '{envTheme}' " +
                "and overrides the saved theme."));
        }

        return string.Join('\n', lines);

        static string Setting(string name, string value)
        {
            // A zero-width space keeps a value such as ":bug:" from being shown as an emoji.
            string literal = EmojiShortcodeStart().Replace(value, ":\u200B");
            return $"  {name}: {Markup.Escape(literal)}";
        }

        static string YesNo(bool value)
        {
            return value ? "yes" : "no";
        }
    }

    // The opening colon of a ":name:" shortcode. URL ports and "https://" do not match.
    [GeneratedRegex(@":(?=[A-Za-z0-9_+\-]+:)")]
    private static partial Regex EmojiShortcodeStart();

    private static void WriteSection(ThemePalette theme, string title, string? note = null)
    {
        AnsiConsole.WriteLine();
        AnsiConsole.Write(
            new Rule($"[bold {theme.BorderMarkup}]{Markup.Escape(title)}[/]")
                .LeftJustified()
                .RuleStyle(new Style(theme.Border)));

        if (note is not null)
        {
            AnsiConsole.MarkupLine($"[{theme.MutedMarkup}]{Markup.Escape(note)}[/]");
        }
    }
}