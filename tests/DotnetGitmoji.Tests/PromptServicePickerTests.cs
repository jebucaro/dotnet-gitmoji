using DotnetGitmoji.Models;
using DotnetGitmoji.Services;
using DotnetGitmoji.Theming;
using Spectre.Console;
using System.Text.RegularExpressions;

namespace DotnetGitmoji.Tests;

[Collection(SpectreConsoleCollection.Name)]
public class PromptServicePickerTests
{
    private const int ItemCount = 40;
    private const string ShowCursor = "\u001b[?25h";
    private const string EnterAlternateScreen = "\u001b[?1049h";
    private const string LeaveAlternateScreen = "\u001b[?1049l";
    private const string EndSynchronizedUpdate = "\u001b[?2026l";

    private static readonly Gitmoji[] Gitmojis = Enumerable.Range(0, ItemCount)
        .Select(index => new Gitmoji("🎨", "entity", $":item{index}:", "desc", $"item{index}", null))
        .ToArray();

    private static readonly ConsoleKeyInfo Enter = new('\r', ConsoleKey.Enter, false, false, false);
    private static readonly ConsoleKeyInfo Escape = new('\u001b', ConsoleKey.Escape, false, false, false);
    private static readonly ConsoleKeyInfo PageUp = Navigation(ConsoleKey.PageUp);
    private static readonly ConsoleKeyInfo PageDown = Navigation(ConsoleKey.PageDown);
    private static readonly ConsoleKeyInfo Home = Navigation(ConsoleKey.Home);
    private static readonly ConsoleKeyInfo End = Navigation(ConsoleKey.End);
    private static readonly ConsoleKeyInfo Up = Navigation(ConsoleKey.UpArrow);
    private static readonly ConsoleKeyInfo Down = Navigation(ConsoleKey.DownArrow);

    private readonly StringWriter _output = new();
    private readonly Queue<ConsoleKeyInfo> _keys = new();
    private Action? _cancelKeyHandler;
    private bool _cancelKeyRegisteredWhileReading;

    private static ConsoleKeyInfo Navigation(ConsoleKey key)
    {
        return new ConsoleKeyInfo('\0', key, false, false, false);
    }

    private PromptService CreateService(bool alternateBuffer, params ConsoleKeyInfo[] keys)
    {
        IAnsiConsole console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Out = new AnsiConsoleOutput(_output),
            Ansi = AnsiSupport.Yes,
            Interactive = InteractionSupport.Yes
        });
        console.Profile.Width = 200;
        console.Profile.Capabilities.AlternateBuffer = alternateBuffer;
        foreach (ConsoleKeyInfo key in keys)
        {
            _keys.Enqueue(key);
        }

        return new PromptService(
            new GitmojiFuzzyMatcher(),
            console,
            () =>
            {
                _cancelKeyRegisteredWhileReading = _cancelKeyHandler is not null;
                return _keys.Dequeue();
            },
            () => { },
            handler =>
            {
                _cancelKeyHandler = handler;
                return new Registration(() => _cancelKeyHandler = null);
            });
    }

    private static Gitmoji Select(PromptService service)
    {
        return service.SelectGitmoji(Gitmojis, new ToolConfiguration(), CancelMode.Cancel);
    }

    // The page size depends on the window height of the test host, so read it from the first frame.
    private int VisiblePageSize()
    {
        Match match = Regex.Match(_output.ToString(), $@"Showing 1-(\d+) of {ItemCount} matches");
        Assert.True(match.Success);
        return int.Parse(match.Groups[1].Value);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SelectGitmoji_PageDown_MovesByTheVisiblePageSize(bool alternateBuffer)
    {
        PromptService service = CreateService(alternateBuffer, PageDown, Enter);

        Gitmoji selected = Select(service);

        Assert.Equal(Gitmojis[VisiblePageSize()], selected);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SelectGitmoji_PageUp_MovesByTheVisiblePageSize(bool alternateBuffer)
    {
        PromptService service = CreateService(alternateBuffer, End, PageUp, Enter);

        Gitmoji selected = Select(service);

        Assert.Equal(Gitmojis[ItemCount - 1 - VisiblePageSize()], selected);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SelectGitmoji_EndAndHome_GoToLastAndFirst(bool alternateBuffer)
    {
        PromptService service = CreateService(alternateBuffer, End, Enter, End, Home, Enter);

        Assert.Equal(Gitmojis[^1], Select(service));
        Assert.Equal(Gitmojis[0], Select(service));
    }

    [Fact]
    public void SelectGitmoji_PageUpOnFirstItem_DoesNotWrap()
    {
        PromptService service = CreateService(true, PageUp, Enter);

        Assert.Equal(Gitmojis[0], Select(service));
    }

    [Fact]
    public void SelectGitmoji_PageDownOnLastItem_DoesNotWrap()
    {
        PromptService service = CreateService(true, End, PageDown, Enter);

        Assert.Equal(Gitmojis[^1], Select(service));
    }

    [Fact]
    public void SelectGitmoji_UpAndDown_StillWrap()
    {
        PromptService service = CreateService(true, Up, Enter, End, Down, Enter);

        Assert.Equal(Gitmojis[^1], Select(service));
        Assert.Equal(Gitmojis[0], Select(service));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SelectGitmoji_PagingWithNoMatches_DoesNothing(bool alternateBuffer)
    {
        ConsoleKeyInfo unmatched = new('z', ConsoleKey.Z, false, false, false);
        PromptService service = CreateService(
            alternateBuffer, unmatched, PageDown, PageUp, Home, End, Enter, Escape, Enter);

        Gitmoji selected = Select(service);

        Assert.Contains("No matches.", _output.ToString());
        Assert.Equal(Gitmojis[0], selected);
        Assert.Empty(_keys);
    }

    [Fact]
    public void SelectGitmoji_HandlesCancelKeyOnlyWhileAlternateScreenIsOpen()
    {
        PromptService service = CreateService(true, Enter);

        Select(service);

        Assert.True(_cancelKeyRegisteredWhileReading);
        Assert.Null(_cancelKeyHandler);
    }

    [Fact]
    public void SelectGitmoji_WhenCancelled_UnregistersCancelKeyHandler()
    {
        PromptService service = CreateService(true, Escape);

        Assert.Throws<PromptCancelledException>(() => Select(service));

        Assert.True(_cancelKeyRegisteredWhileReading);
        Assert.Null(_cancelKeyHandler);
    }

    [Fact]
    public void SelectGitmoji_WithoutAlternateScreen_DoesNotHandleCancelKey()
    {
        PromptService service = CreateService(false, Enter);

        Select(service);

        Assert.False(_cancelKeyRegisteredWhileReading);
    }

    [Fact]
    public void CancelKeyHandler_ShowsTheCursorAndLeavesTheAlternateScreen()
    {
        string writtenByHandler = string.Empty;
        PromptService interrupted = CreateInterruptedService(text => writtenByHandler = text);

        Select(interrupted);

        Assert.Contains(ShowCursor, writtenByHandler);
        Assert.Contains(LeaveAlternateScreen, writtenByHandler);
        Assert.Contains(EndSynchronizedUpdate, writtenByHandler);
        Assert.DoesNotContain(EnterAlternateScreen, writtenByHandler);
    }

    // Runs the registered handler while the picker waits for a key, as Ctrl+C would.
    private PromptService CreateInterruptedService(Action<string> capture)
    {
        IAnsiConsole console = AnsiConsole.Create(new AnsiConsoleSettings
        {
            Out = new AnsiConsoleOutput(_output),
            Ansi = AnsiSupport.Yes,
            Interactive = InteractionSupport.Yes
        });
        console.Profile.Capabilities.AlternateBuffer = true;
        Action? registered = null;

        return new PromptService(
            new GitmojiFuzzyMatcher(),
            console,
            () =>
            {
                int before = _output.GetStringBuilder().Length;
                Assert.NotNull(registered);
                registered();
                capture(_output.ToString()[before..]);
                return Enter;
            },
            () => { },
            handler =>
            {
                registered = handler;
                return new Registration(() => registered = null);
            });
    }

    [Theory]
    [InlineData(null, "Enter commit title:")]
    [InlineData(48, "Enter commit title (max 48):")]
    public void BuildTitlePromptLabel_NamesTheMaximumOnlyWhenSet(int? maxTitleLength, string expected)
    {
        Assert.Equal(expected, PromptService.BuildTitlePromptLabel(maxTitleLength));
    }

    [Theory]
    [InlineData("patch")]
    [InlineData("minor")]
    [InlineData("major")]
    public void FormatSemverBadge_UsesTheTableColors(string semver)
    {
        Gitmoji gitmoji = new("🎨", "entity", ":art:", "desc", "art", semver);

        string badge = PromptService.FormatSemverBadge(gitmoji, true, Themes.Default);

        Assert.Equal($" ({GitmojiTableFormatting.FormatSemver(semver, Themes.Default)})", badge);
    }

    [Theory]
    [InlineData(false, "patch")]
    [InlineData(true, null)]
    public void FormatSemverBadge_WhenHiddenOrMissing_IsEmpty(bool showSemverBadge, string? semver)
    {
        Gitmoji gitmoji = new("🎨", "entity", ":art:", "desc", "art", semver);

        Assert.Equal(string.Empty, PromptService.FormatSemverBadge(gitmoji, showSemverBadge, Themes.Default));
    }

    [Fact]
    public void SelectGitmoji_WithPatchGitmoji_DoesNotSuggestBoom()
    {
        PromptService service = CreateService(true, Enter);

        service.SelectGitmoji(
            [new Gitmoji("🐛", "entity", ":bug:", "desc", "bug", "patch")],
            new ToolConfiguration { ShowSemverBadge = true },
            CancelMode.Cancel);

        Assert.DoesNotContain("breaking changes", _output.ToString());
    }

    private sealed class Registration(Action dispose) : IDisposable
    {
        public void Dispose()
        {
            dispose();
        }
    }
}