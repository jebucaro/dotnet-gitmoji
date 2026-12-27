using CliFx;
using CliFx.Binding;
using CliFx.Infrastructure;
using DotnetGitmoji.Models;
using DotnetGitmoji.Services;
using DotnetGitmoji.Theming;
using DotnetGitmoji.Validators;
using Spectre.Console;

namespace DotnetGitmoji.Commands;

[Command]
public sealed partial class HookCommand : ICommand
{
    private const string NoInteractiveTerminalMessage =
        "⚠ dotnet-gitmoji: no interactive terminal available, keeping original commit message.";

    private const string WriteMessageErrorTemplate =
        "⚠ dotnet-gitmoji: could not write commit message, keeping original. ({0})";

    private readonly ICommitMessageService _commitMessageService;
    private readonly ICommitMessageValidator _validator;
    private readonly IGitmojiProvider _gitmojiProvider;
    private readonly IPromptService _promptService;
    private readonly IConfigurationService _configService;

    public HookCommand(
        ICommitMessageService commitMessageService,
        ICommitMessageValidator validator,
        IGitmojiProvider gitmojiProvider,
        IPromptService promptService,
        IConfigurationService configService)
    {
        _commitMessageService = commitMessageService;
        _validator = validator;
        _gitmojiProvider = gitmojiProvider;
        _promptService = promptService;
        _configService = configService;
    }

    [CommandParameter(0, Name = "commit-msg-file", Description = "Path to the commit message file")]
    public required string CommitMessageFile { get; set; }

    [CommandParameter(1, Name = "commit-source",
        Description = "Source of the commit (message, template, merge, squash, commit)")]
    public string? CommitSource { get; set; }

    public async ValueTask ExecuteAsync(IConsole console)
    {
        if (ShouldSkipCommit(CommitSource, CommitMessageFile))
        {
            return;
        }

        if (!File.Exists(CommitMessageFile))
        {
            throw new CommandException($"Commit message file not found: {CommitMessageFile}");
        }

        CommitMessageContent commitMessage;
        try
        {
            commitMessage = await _commitMessageService.ReadMessageAsync(CommitMessageFile);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await console.Error.WriteLineAsync(
                $"⚠ dotnet-gitmoji: could not read commit message file, skipping. ({ex.Message})");
            return;
        }

        ToolConfiguration config = await _configService.LoadAsync();
        IReadOnlyList<Gitmoji> gitmojis = await _gitmojiProvider.GetAllAsync();

        Validators.ValidationResult result = _validator.Validate(commitMessage, gitmojis);

        if (result.IsValid)
        {
            bool missingScope = config.ScopePrompt && result.ParsedScope is null;
            bool missingBody = config.MessagePrompt && result.ParsedBody is null;

            if (!missingScope && !missingBody)
            {
                return;
            }

            try
            {
                await HandleIncompleteMessageAsync(console, result, config, missingScope, missingBody);
            }
            catch (PromptCancelledException)
            {
                await HandleCancelAsync(console, config);
            }

            return;
        }

        try
        {
            await PrependGitmojiAsync(console, commitMessage.Subject, config, gitmojis);
        }
        catch (PromptCancelledException)
        {
            await HandleCancelAsync(console, config);
        }
    }

    // Pickers throw before the message file is written, so the original message is still in place.
    private static async Task HandleCancelAsync(IConsole console, ToolConfiguration config)
    {
        if (config.EnforceConvention)
        {
            throw new CommandException("dotnet-gitmoji: commit rejected, the selection was cancelled.", 1);
        }

        ThemePalette theme = Themes.Resolve(config.Theme);
        await console.Error.WriteLineAsync(
            RenderWarning(theme, "cancelled, keeping original commit message. The commit continues."));
    }

    private static CancelMode CancelModeFor(ToolConfiguration config)
    {
        return config.EnforceConvention ? CancelMode.Reject : CancelMode.Skip;
    }

    // Skip during an interactive rebase. Git doesn't pass a source argument in
    // this case, but the rebase state directories are present inside .git/.
    private static bool ShouldSkipCommit(string? commitSource, string commitMessageFile)
    {
        if (commitSource is "merge" or "squash" or "commit")
        {
            return true;
        }

        string gitDir = Path.GetDirectoryName(Path.GetFullPath(commitMessageFile))!;
        return Directory.Exists(Path.Combine(gitDir, "rebase-merge")) ||
               Directory.Exists(Path.Combine(gitDir, "rebase-apply"));
    }

    private async Task HandleIncompleteMessageAsync(
        IConsole console,
        Validators.ValidationResult result,
        ToolConfiguration config,
        bool missingScope,
        bool missingBody)
    {
        if (!_promptService.IsInteractive)
        {
            if (config.EnforceConvention)
            {
                string missing = BuildMissingPartsList(missingScope, missingBody);
                throw new CommandException(
                    $"dotnet-gitmoji: commit rejected — {missing}.\n" +
                    "Add the required parts to your commit message or disable the corresponding prompt option.",
                    1);
            }

            await console.Error.WriteLineAsync(NoInteractiveTerminalMessage);
            return;
        }

        string? scope = result.ParsedScope
                        ?? (missingScope ? _promptService.AskScope(config, CancelModeFor(config)) : null);
        string? body = result.ParsedBody
                       ?? (missingBody ? _promptService.AskMessage(config) : null);

        string prefix = config.EmojiFormat == EmojiFormat.Emoji
            ? result.MatchedGitmoji!.Emoji
            : result.MatchedGitmoji!.Code;

        string rawTitle = result.ParsedTitle ?? string.Empty;
        string title = config.CapitalizeTitle && rawTitle.Length > 0
            ? char.ToUpper(rawTitle[0]) + rawTitle[1..]
            : rawTitle;

        string newSubject = CommitCommand.BuildSubject(prefix, scope, title, config.NormalizeCommitFormat);

        try
        {
            await _commitMessageService.WriteMessageAsync(CommitMessageFile, newSubject, body);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await console.Error.WriteLineAsync(string.Format(WriteMessageErrorTemplate, ex.Message));
        }
    }

    private async Task PrependGitmojiAsync(
        IConsole console,
        string message,
        ToolConfiguration config,
        IReadOnlyList<Gitmoji> gitmojis)
    {
        if (!_promptService.IsInteractive)
        {
            if (config.EnforceConvention)
            {
                throw new CommandException(
                    "dotnet-gitmoji: commit rejected — message does not follow the gitmoji convention.\n" +
                    "Start your commit title with a gitmoji emoji or shortcode (e.g. \":bug: Fix login crash\").",
                    1);
            }

            await console.Error.WriteLineAsync(NoInteractiveTerminalMessage);
            return;
        }

        Gitmoji selectedGitmoji = _promptService.SelectGitmoji(gitmojis, config, CancelModeFor(config));

        string prefix = config.EmojiFormat == EmojiFormat.Emoji
            ? selectedGitmoji.Emoji
            : selectedGitmoji.Code;

        string? scope = config.ScopePrompt
            ? _promptService.AskScope(config, CancelModeFor(config))
            : null;

        string? rawTitle = _promptService.AskTitle(config, message);

        if (string.IsNullOrWhiteSpace(rawTitle))
        {
            ThemePalette theme = Themes.Resolve(config.Theme);
            await console.Error.WriteLineAsync(
                RenderWarning(theme, "empty title, keeping original commit message."));
            return;
        }

        string? titleValidationError = CommitTitlePolicy.ValidateExplicitTitle(rawTitle, config);
        if (titleValidationError is not null)
        {
            ThemePalette theme = Themes.Resolve(config.Theme);
            await console.Error.WriteLineAsync(
                RenderWarning(theme, $"{titleValidationError} Keeping original commit message."));
            return;
        }

        string title = config.CapitalizeTitle
            ? char.ToUpper(rawTitle[0]) + rawTitle[1..]
            : rawTitle;
        string newSubject = CommitCommand.BuildSubject(prefix, scope, title, config.NormalizeCommitFormat);

        string? body = config.MessagePrompt ? _promptService.AskMessage(config) : null;

        try
        {
            await _commitMessageService.WriteMessageAsync(CommitMessageFile, newSubject, body);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            await console.Error.WriteLineAsync(string.Format(WriteMessageErrorTemplate, ex.Message));
        }
    }

    internal static string BuildWarningMarkup(ThemePalette theme, string message)
    {
        return $"[{theme.WarningMarkup}]⚠[/] [{theme.MutedMarkup}]dotnet-gitmoji:[/] {message}";
    }

    private static string RenderWarning(ThemePalette theme, string message)
    {
        StringWriter writer = new();
        IAnsiConsole console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Out = new AnsiConsoleOutput(writer), Ansi = AnsiSupport.Yes, Interactive = InteractionSupport.Yes
        });
        // A StringWriter reports no terminal width, so Spectre falls back to wrapping at 80
        // columns. These warnings must stay a single line, so the profile width is uncapped.
        console.Profile.Width = int.MaxValue;

        console.Markup(BuildWarningMarkup(theme, message));
        return writer.ToString();
    }

    private static string BuildMissingPartsList(bool missingScope, bool missingBody)
    {
        if (missingScope && missingBody)
        {
            return "scope and message body are required";
        }

        if (missingScope)
        {
            return "scope is required (scopePrompt is enabled)";
        }

        return "message body is required (messagePrompt is enabled)";
    }
}