using DotnetGitmoji.Models;
using DotnetGitmoji.Services;
using Spectre.Console;

namespace DotnetGitmoji.Tests;

[Collection(SpectreConsoleCollection.Name)]
public class PromptServiceCancelTests
{
    private static readonly Gitmoji ArtGitmoji = new("🎨", "entity", ":art:", "desc", "art", null);
    private static readonly Gitmoji BugGitmoji = new("🐛", "entity", ":bug:", "desc", "bug", null);
    private static readonly ConsoleKeyInfo Escape = new('\u001b', ConsoleKey.Escape, false, false, false);
    private static readonly ConsoleKeyInfo Enter = new('\r', ConsoleKey.Enter, false, false, false);
    private static readonly ConsoleKeyInfo LetterB = new('b', ConsoleKey.B, false, false, false);

    private readonly StringWriter _output = new();
    private readonly Queue<ConsoleKeyInfo> _keys = new();

    private PromptService CreateService(bool alternateBuffer, params ConsoleKeyInfo[] keys)
    {
        IAnsiConsole console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Out = new AnsiConsoleOutput(_output), Ansi = AnsiSupport.Yes, Interactive = InteractionSupport.Yes
        });
        console.Profile.Width = 200;
        console.Profile.Capabilities.AlternateBuffer = alternateBuffer;
        foreach (ConsoleKeyInfo key in keys)
        {
            _keys.Enqueue(key);
        }

        return new PromptService(new GitmojiFuzzyMatcher(), console, () => _keys.Dequeue(), () => { });
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SelectGitmoji_WhenEscapeWithEmptyQuery_Cancels(bool alternateBuffer)
    {
        PromptService service = CreateService(alternateBuffer, Escape);

        Assert.Throws<PromptCancelledException>(() =>
            service.SelectGitmoji([ArtGitmoji, BugGitmoji], new ToolConfiguration(), CancelMode.Cancel));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SelectGitmoji_WhenEscapeWithQuery_ClearsQueryFirst(bool alternateBuffer)
    {
        PromptService service = CreateService(alternateBuffer, LetterB, Escape, Enter);

        Gitmoji selected =
            service.SelectGitmoji([ArtGitmoji, BugGitmoji], new ToolConfiguration(), CancelMode.Cancel);

        Assert.Equal(ArtGitmoji, selected);
        Assert.Empty(_keys);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AskScope_WhenEscapeWithEmptyQuery_Cancels(bool alternateBuffer)
    {
        PromptService service = CreateService(alternateBuffer, Escape);

        Assert.Throws<PromptCancelledException>(() =>
            service.AskScope(new ToolConfiguration { Scopes = ["api"] }, CancelMode.Cancel));
    }

    [Fact]
    public void AskScope_WhenNoneSelected_ReturnsNull()
    {
        PromptService service = CreateService(true, Enter);

        string? scope = service.AskScope(new ToolConfiguration { Scopes = ["api"] }, CancelMode.Cancel);

        Assert.Null(scope);
    }

    [Theory]
    [InlineData(CancelMode.Cancel, "Esc to cancel.")]
    [InlineData(CancelMode.Skip, "Esc to skip.")]
    [InlineData(CancelMode.Reject, "Esc to reject.")]
    public void SelectGitmoji_InstructionLine_NamesWhatEscapeDoes(CancelMode cancelMode, string hint)
    {
        PromptService service = CreateService(true, Enter);

        service.SelectGitmoji([ArtGitmoji], new ToolConfiguration(), cancelMode);

        Assert.Contains(hint, _output.ToString());
    }

    [Fact]
    public void SelectGitmoji_WhenQueryTyped_InstructionLineSaysEscapeClears()
    {
        PromptService service = CreateService(true, LetterB, Enter);

        service.SelectGitmoji([ArtGitmoji, BugGitmoji], new ToolConfiguration(), CancelMode.Reject);

        Assert.Contains("Esc to clear.", _output.ToString());
    }

    [Fact]
    public void SelectGitmoji_WhenCancelledOnAlternateScreen_RestoresTheMainScreen()
    {
        PromptService service = CreateService(true, Escape);

        Assert.Throws<PromptCancelledException>(() =>
            service.SelectGitmoji([ArtGitmoji], new ToolConfiguration(), CancelMode.Cancel));

        string output = _output.ToString();
        Assert.True(output.LastIndexOf("\u001b[?1049l", StringComparison.Ordinal) >
                    output.LastIndexOf("\u001b[?1049h", StringComparison.Ordinal));
        Assert.Contains("\u001b[?25h", output);
    }
}
