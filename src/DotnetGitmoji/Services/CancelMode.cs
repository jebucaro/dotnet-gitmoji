namespace DotnetGitmoji.Services;

/// <summary>
/// What cancelling a picker means for the caller. Sets the Esc hint shown in the picker.
/// </summary>
public enum CancelMode
{
    Cancel,
    Skip,
    Reject
}
