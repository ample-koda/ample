using System.IO;
using System.Net.Http;
using System.Text.Json.Nodes;
using System.Windows;
using Ample.Audio.IO;
using Ample.Storage.Library;

namespace Ample.Stairway;

/// <summary>
/// <c>ample_install_pack</c>, the web's: a .zip with a pack.json, installed into the person's library, so every project can use it. It outlives the task, so the person is
/// asked every time, whatever the mode (finding 75). Public addresses only, at most 200 MB, unpacked with <see cref="SafeZip"/>.
/// </summary>
public sealed partial class AssistantTools
{
    /// <summary>The largest pack archive.</summary>
    public const int MaxPackBytes = 200_000_000;

    /// <summary>Asks the person about a pack address (the tests answer themselves).</summary>
    public Func<string, bool> ConfirmPack { get; set; } = address => MessageBox.Show(
        "The assistant wants to install a sound pack from this address into your library, for all your projects:\n\n" + address
            + "\n\nThe pack is not checked for what it holds or who made it. Install it?",
        "AMPLE: install a sound pack?",
        MessageBoxButton.YesNo,
        MessageBoxImage.Warning,
        MessageBoxResult.No,
        MessageBoxOptions.DefaultDesktopOnly) == MessageBoxResult.Yes;

    /// <summary>The library a pack is installed into (the tests give a folder of their own).</summary>
    public string LibraryHome { get; set; } = Library.DefaultHome();

    private static JsonObject PackTool() => Editing(Tool(
        "ample_install_pack",
        "Install a sample pack (.zip with a pack.json) from a web address into the person's library. The person is asked first, every time.",
        ("url", "string", "The address of the .zip.", true)));

    private string InstallPack(string url)
    {
        Uri address = WebAddress(url) ?? throw new ArgumentException("Give a plain http or https address of at most 500 characters.");
        if (!ConfirmPack(address.AbsoluteUri)) return "The person said no: nothing was installed.";
        string staging = Path.Combine(Path.GetTempPath(), "ample-pack-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(staging);
            string zip = Path.Combine(staging, "pack.zip");
            Task.Run(() => DownloadAsync(address, zip, MaxPackBytes)).GetAwaiter().GetResult();
            string extracted = Path.Combine(staging, "extracted");
            SafeZip.ExtractAll(zip, extracted, maxTotalBytes: 1L << 30, maxEntries: 20_000);
            string folder = File.Exists(Path.Combine(extracted, "pack.json"))
                ? extracted
                : Directory.GetDirectories(extracted).FirstOrDefault(d => File.Exists(Path.Combine(d, "pack.json")))
                    ?? throw new ArgumentException("The archive has no pack.json, so it is not an AMPLE pack.");
            using Library library = Library.Open(LibraryHome);
            Mount mount = library.InstallPack(folder, link: false);
            return "Installed the pack " + mount.Name + " into the library.";
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or InvalidDataException)
        {
            throw new ArgumentException("The pack could not be installed: " + exception.Message);
        }
        finally
        {
            try
            {
                if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);   // our own new folder
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // left in the temp folder
            }
        }
    }

    private async Task DownloadAsync(Uri address, string target, int limit)
    {
        using HttpClient http = new(WebHandler()) { Timeout = TimeSpan.FromMinutes(5) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("AMPLE/1.0");
        using HttpResponseMessage response = await http.GetAsync(address, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) throw new ArgumentException($"The server answered {(int)response.StatusCode}.");
        using CancellationTokenSource slow = new(TimeSpan.FromMinutes(5));
        await using Stream source = await response.Content.ReadAsStreamAsync(slow.Token).ConfigureAwait(false);
        await using FileStream file = File.Create(target);
        byte[] chunk = new byte[81920];
        long total = 0;
        int read;
        while ((read = await source.ReadAsync(chunk, slow.Token).ConfigureAwait(false)) > 0)
        {
            if ((total += read) > limit) throw new ArgumentException($"It is larger than {limit / 1_000_000} MB.");
            await file.WriteAsync(chunk.AsMemory(0, read), slow.Token).ConfigureAwait(false);
        }
    }
}
