namespace DotnetGitmoji.Services;

/// <summary>
/// Thrown by a picker when the user cancels it.
/// </summary>
public sealed class PromptCancelledException : Exception
{
    public PromptCancelledException() : base("The prompt was cancelled.")
    {
    }
}
