using DotnetGitmoji.Models;

namespace DotnetGitmoji.Services;

public interface IPromptService
{
    /// <summary>
    /// Returns true if the terminal supports interactive prompts (stdin is a TTY).
    /// </summary>
    bool IsInteractive { get; }

    /// <exception cref="PromptCancelledException">The user cancelled the picker.</exception>
    Gitmoji SelectGitmoji(IReadOnlyList<Gitmoji> gitmojis, ToolConfiguration config, CancelMode cancelMode);

    /// <summary>
    /// Returns null when no scope is wanted.
    /// </summary>
    /// <exception cref="PromptCancelledException">The user cancelled the scope picker.</exception>
    string? AskScope(ToolConfiguration config, CancelMode cancelMode);

    string? AskTitle(ToolConfiguration config, string? defaultValue = null);
    string? AskMessage(ToolConfiguration config);
}