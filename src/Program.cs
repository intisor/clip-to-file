using System.Collections.Specialized;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace ClipToFile;

/// <summary>
/// Watches the Windows clipboard and turns large text copies into real files, so a
/// browser's file-paste path picks them up instead of dumping the text into a chat box.
/// </summary>
internal static partial class Program
{
    private static Options _options = Options.Parse(Array.Empty<string>());

    private static int Main(string[] args)
    {
        if (!OperatingSystem.IsWindows())
        {
            Console.Error.WriteLine("clip-to-file uses the Windows clipboard; run it on Windows.");
            return 1;
        }

        if (!Options.TryParse(args, out var options, out var error))
        {
            Console.Error.WriteLine($"error: {error}");
            Console.Error.WriteLine();
            Console.Error.WriteLine(Options.HelpText);
            return 2;
        }

        _options = options;

        if (_options.ShowHelp)
        {
            Console.WriteLine(Options.HelpText);
            return 0;
        }

        Directory.CreateDirectory(_options.Directory);

        if (!_options.Quiet)
        {
            Banner();
        }

        string lastHash = string.Empty;
        using var stop = new ManualResetEventSlim(false);

        Console.CancelKeyPress += (_, eventArgs) =>
        {
            eventArgs.Cancel = true;
            stop.Set();
        };

        do
        {
            try
            {
                string? captured = ReadClipboardText();
                if (!string.IsNullOrWhiteSpace(captured) && captured.Trim().Length >= _options.MinChars)
                {
                    string text = captured.Trim();
                    string hash = Hash(text);

                    if (hash != lastHash)
                    {
                        string fileName = WriteClip(text);
                        PublishAsFileOnClipboard(fileName);
                        lastHash = hash;

                        if (!_options.Quiet)
                        {
                            WriteLine(ConsoleColor.Cyan, $"[+] {text.Length,8:N0} chars -> {Path.GetFileName(fileName)}");
                            Console.Beep(1200, 90);
                        }
                    }
                }
            }
            catch (Exception exception) when (exception is ExternalException or IOException or UnauthorizedAccessException)
            {
                // The clipboard is a shared, lockable resource: another app may hold it.
                // Skip this tick rather than dying.
                if (!_options.Quiet) WriteLine(ConsoleColor.DarkYellow, $"[!] {exception.GetType().Name}: {exception.Message}");
            }
            catch (Exception exception)
            {
                if (!_options.Quiet) WriteLine(ConsoleColor.DarkRed, $"[!] {exception.Message}");
            }
        }
        while (!_options.Once && !stop.Wait(_options.IntervalMs));

        return 0;
    }

    private static string? ReadClipboardText()
    {
        if (!Clipboard.ContainsText()) return null;
        return Clipboard.GetText(TextDataFormat.UnicodeText);
    }

    private static void PublishAsFileOnClipboard(string path)
    {
        var files = new StringCollection { path };
        Clipboard.SetFileDropList(files);
    }

    private static string WriteClip(string text)
    {
        var (extension, prefix) = Language.Infer(text);
        string stamp = DateTime.Now.ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
        string path = UniquePath(Path.Combine(_options.Directory, $"{prefix}_{stamp}.{extension}"));

        File.WriteAllText(path, text, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        Prune();
        return path;
    }

    private static string UniquePath(string path)
    {
        if (!File.Exists(path)) return path;
        string directory = Path.GetDirectoryName(path) ?? ".";
        string stem = Path.GetFileNameWithoutExtension(path);
        string extension = Path.GetExtension(path);
        for (int index = 2; index < 1000; index++)
        {
            string candidate = Path.Combine(directory, $"{stem}_{index}{extension}");
            if (!File.Exists(candidate)) return candidate;
        }
        return path;
    }

    /// <summary>Deletes clips older than <c>--keep-days</c> so the folder cannot grow forever.</summary>
    private static void Prune()
    {
        if (_options.KeepDays <= 0) return;
        DateTime cutoff = DateTime.Now.AddDays(-_options.KeepDays);
        foreach (string file in Directory.EnumerateFiles(_options.Directory))
        {
            try
            {
                if (File.GetLastWriteTime(file) < cutoff) File.Delete(file);
            }
            catch (IOException)
            {
                // A file still on the clipboard is locked by the shell. Leave it.
            }
        }
    }

    private static string Hash(string text)
    {
        byte[] digest = SHA256.HashData(Encoding.UTF8.GetBytes(text));
        return Convert.ToHexString(digest);
    }

    private static void Banner()
    {
        WriteLine(ConsoleColor.DarkCyan, "clip-to-file");
        WriteLine(ConsoleColor.Gray, $"  watching : {Path.GetFullPath(_options.Directory)}");
        WriteLine(ConsoleColor.Gray, $"  threshold: {_options.MinChars:N0} chars (shorter copies are left alone)");
        WriteLine(ConsoleColor.Gray, "  ctrl-c   : stop");
        Console.WriteLine();
    }

    private static void WriteLine(ConsoleColor color, string message)
    {
        Console.ForegroundColor = color;
        Console.WriteLine($" {DateTime.Now:HH:mm:ss} {message}");
        Console.ResetColor();
    }
}

internal sealed record Options(
    string Directory,
    int MinChars,
    int IntervalMs,
    int KeepDays,
    bool Once,
    bool Quiet,
    bool ShowHelp)
{
    public const string HelpText = """
        clip-to-file — turn large clipboard text into a real file, so AI chats attach it.

        Usage
          clip-to-file [options]

        Options
          --dir <path>       where clips are written   (default: %LOCALAPPDATA%\clip-to-file\clips)
          --min-chars <n>    convert at or above n chars (default: 2500)
          --interval <ms>    clipboard poll interval    (default: 700)
          --keep-days <n>    delete clips older than n days; 0 keeps all (default: 7)
          --once             handle one clip and exit, for scripting
          --quiet            no banner, no per-clip line
          --help

        How it works
          Copy a large block of text. The clip is written to disk and put back on the
          clipboard as a file. Pressing Ctrl+V in a browser that accepts file pastes
          attaches the document instead of pasting thousands of lines into the box.

        Examples
          clip-to-file
          clip-to-file --dir D:\clips --min-chars 5000
          clip-to-file --once --quiet
        """;

    public static Options Parse(string[] args) =>
        TryParse(args, out var options, out _) ? options : new Options(DefaultDirectory(), 2500, 700, 7, false, false, true);

    public static bool TryParse(string[] args, out Options options, out string? error)
    {
        string directory = DefaultDirectory();
        int minChars = 2500;
        int interval = 700;
        int keepDays = 7;
        bool once = false;
        bool quiet = false;
        bool help = false;

        for (int index = 0; index < args.Length; index++)
        {
            string argument = args[index];
            string? Value()
            {
                string? next = index + 1 < args.Length ? args[index + 1] : null;
                if (next is null || next.StartsWith("--", StringComparison.Ordinal)) return null;
                index++;
                return next;
            }

            switch (argument)
            {
                case "--dir":
                {
                    string? value = Value();
                    if (value is null) { options = default!; error = "--dir needs a path"; return false; }
                    directory = value;
                    break;
                }
                case "--min-chars":
                {
                    string? value = Value();
                    if (value is null || !int.TryParse(value, out int parsed) || parsed < 1)
                    {
                        options = default!;
                        error = "--min-chars needs a positive integer";
                        return false;
                    }
                    minChars = parsed;
                    break;
                }
                case "--interval":
                {
                    string? value = Value();
                    if (value is null || !int.TryParse(value, out int parsed) || parsed < 50)
                    {
                        options = default!;
                        error = "--interval needs an integer >= 50";
                        return false;
                    }
                    interval = parsed;
                    break;
                }
                case "--keep-days":
                {
                    string? value = Value();
                    if (value is null || !int.TryParse(value, out int parsed) || parsed < 0)
                    {
                        options = default!;
                        error = "--keep-days needs an integer >= 0";
                        return false;
                    }
                    keepDays = parsed;
                    break;
                }
                case "--once": once = true; break;
                case "--quiet": quiet = true; break;
                case "--help" or "-h" or "/?": help = true; break;
                default:
                    options = default!;
                    error = $"unknown option {argument}";
                    return false;
            }
        }

        options = new Options(
            Path.GetFullPath(directory),
            minChars,
            interval,
            keepDays,
            once,
            quiet,
            help);
        error = null;
        return true;
    }

    private static string DefaultDirectory()
    {
        string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(root, "clip-to-file", "clips");
    }
}

/// <summary>Content sniffing, so the file arrives with an extension the target app respects.</summary>
internal static class Language
{
    private static readonly (Regex Pattern, string Extension, string Prefix)[] Rules =
    [
        (new Regex(@"^\s*[\[{][\s\S]*[\]}]\s*$", RegexOptions.Compiled), "json", "data"),
        (new Regex(@"<\?xml|<html|<!DOCTYPE html", RegexOptions.Compiled | RegexOptions.IgnoreCase), "html", "page"),
        (new Regex(@"^\s*(SELECT|INSERT|UPDATE|DELETE|CREATE TABLE|WITH)\b", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.Multiline), "sql", "query"),
        (new Regex(@"^(import |from \S+ import |def |class \w+:|if __name__)", RegexOptions.Compiled | RegexOptions.Multiline), "py", "script"),
        (new Regex(@"(^|\n)\s*(using System|namespace \w+[.;]|public class \w+)", RegexOptions.Compiled), "cs", "code"),
        (new Regex(@"^\s*(function|const |let |var |export |interface |import .* from )", RegexOptions.Compiled | RegexOptions.Multiline), "js", "code"),
        (new Regex(@"(^|\n)\s*(diff --git|@@ -\d+,\d+ \+\d+,\d+ @@)", RegexOptions.Compiled), "diff", "patch"),
        (new Regex(@"(^|\n)\s*(npm |yarn |pnpm |dotnet |git |docker |curl |pip )", RegexOptions.Compiled | RegexOptions.Multiline), "sh", "shell"),
        (new Regex(@"^#{1,6} \S", RegexOptions.Compiled | RegexOptions.Multiline), "md", "doc"),
        (new Regex(@"^(\w+,.*\n){2,}", RegexOptions.Compiled), "csv", "table"),
    ];

    public static (string Extension, string Prefix) Infer(string text)
    {
        // Look at the head only: the tail of a long paste is rarely representative.
        string head = text.Length > 4096 ? text[..4096] : text;

        foreach (var (pattern, extension, prefix) in Rules)
        {
            if (pattern.IsMatch(head)) return (extension, prefix);
        }

        return ("txt", "notes");
    }
}
