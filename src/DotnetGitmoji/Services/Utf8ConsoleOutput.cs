using System.Text;

namespace DotnetGitmoji.Services;

/// <summary>
/// Switches console output (stdout and stderr) to UTF-8, so that marks and emoji are not printed
/// as "?" on a legacy Windows code page. The code page belongs to the console and outlives the
/// process, so the previous encoding is restored on dispose and on Ctrl+C.
/// </summary>
internal sealed class Utf8ConsoleOutput : IDisposable
{
    private static ConsoleCancelEventHandler? _restoreOnCancel;

    private readonly Encoding _previous = Console.OutputEncoding;

    private Utf8ConsoleOutput()
    {
        // e.Cancel is left false, so Ctrl+C still terminates the process. It does so without
        // running finally blocks, hence the handler.
        _restoreOnCancel = (_, _) => TrySetEncoding(_previous);
        Console.CancelKeyPress += _restoreOnCancel;
        TrySetEncoding(new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
    }

    public static Utf8ConsoleOutput Enable()
    {
        return new Utf8ConsoleOutput();
    }

    /// <summary>
    /// Call after adding a Ctrl+C handler that leaves the alternate screen. Leaving it brings
    /// back the code page that was active on entry, so the restore has to run after that.
    /// </summary>
    public static void KeepRestoreLast()
    {
        Console.CancelKeyPress -= _restoreOnCancel;
        Console.CancelKeyPress += _restoreOnCancel;
    }

    public void Dispose()
    {
        Console.CancelKeyPress -= _restoreOnCancel;
        _restoreOnCancel = null;
        TrySetEncoding(_previous);
    }

    private static void TrySetEncoding(Encoding encoding)
    {
        try
        {
            Console.OutputEncoding = encoding;
        }
        catch (IOException)
        {
            // No usable console, for example a hook run by a GUI git client. Keep what there is.
        }
    }
}
