using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Fork.Logic.Logging;
using Fork.Logic.Manager;
using Fork.ViewModel;
using JavaDiscovery = Fork.Logic.Service.JavaDiscoveryService;

namespace Fork.Logic.WebRequesters;

public static class Downloader
{
    // Launches Forge 1.17+ and NeoForge as a plain "java -jar server.jar"
    private const string StarterJar =
        "https://github.com/NeoForged/ServerStarterJar/releases/latest/download/server.jar";

    private static readonly List<EntityViewModel> jarDownloading = new();
    private static readonly List<EntityViewModel> downloadCanceled = new();

    public static void DownloadJarAsync(EntityViewModel viewModel, DirectoryInfo directoryInfo)
    {
        Task.Run(async () =>
        {
            try
            {
                jarDownloading.Add(viewModel);
                viewModel.StartDownload();
                HttpClient httpClient = new();
                httpClient.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent",
                    ApplicationManager.UserAgent);
                string downloadUrl = viewModel.Entity.Version.JarLink;
                string installer = null;
                if (viewModel.Entity.Version.UsesInstaller)
                {
                    // Fetch the installer first, so a failure leaves the folder as it was
                    installer = Path.Combine(directoryInfo.FullName, Path.GetFileName(new Uri(downloadUrl).LocalPath));
                    await File.WriteAllBytesAsync(installer + ".part", await httpClient.GetByteArrayAsync(downloadUrl));
                    downloadUrl = StarterJar;
                }

                long length;
                using (HttpResponseMessage headMessage =
                       await httpClient.SendAsync(new HttpRequestMessage(HttpMethod.Head, downloadUrl)))
                    if (headMessage.Content.Headers.ContentLength != null)
                    {
                        length = (long)headMessage.Content.Headers.ContentLength;
                    }
                    else
                    {
                        length = 0;
                    }

                using (HttpResponseMessage response =
                       httpClient.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead).Result)
                {
                    response.EnsureSuccessStatusCode();

                    await using (Stream contentStream = await response.Content.ReadAsStreamAsync(),
                                 fileStream = new FileStream(Path.Combine(directoryInfo.FullName, "server.jar"),
                                     FileMode.Create, FileAccess.Write, FileShare.None, 8192, true))
                    {
                        long totalRead = 0L;
                        byte[] buffer = new byte[8192];
                        bool isMoreToRead = true;
                        do
                        {
                            int read = await contentStream.ReadAsync(buffer, 0, buffer.Length);
                            if (read == 0)
                            {
                                isMoreToRead = false;
                            }
                            else
                            {
                                await fileStream.WriteAsync(buffer, 0, read);

                                totalRead += read;

                                viewModel.DownloadProgressChanged(new object(),
                                    new DownloadProgressChangedEventArgs(totalRead, length));
                            }
                        } while (isMoreToRead && !downloadCanceled.Contains(viewModel));
                    }

                    if (!downloadCanceled.Contains(viewModel))
                    {
                        if (installer != null)
                        {
                            UseInstaller(directoryInfo, installer);
                            await RunInstaller(viewModel, directoryInfo, installer);
                        }

                        viewModel.DownloadCompletedHandler(new object(),
                            new AsyncCompletedEventArgs(null, false, null));
                    }
                    else
                    {
                        downloadCanceled.Remove(viewModel);
                    }

                    jarDownloading.Remove(viewModel);
                }
            }
            catch (Exception e)
            {
                //TODO show that an error occured and add retry button
                ErrorLogger.Append(e);
            }
        });
    }

    // The starter jar only runs an installer when there are no run scripts, and it takes the first
    // *-installer.jar it finds. So the previous loader's scripts and installers are renamed out of the way
    private static void UseInstaller(DirectoryInfo directoryInfo, string installer)
    {
        List<string> old = new() { "run.bat", "run.sh" };
        old.AddRange(directoryInfo.GetFiles("*-installer.jar").Select(f => f.Name));
        foreach (string name in old)
        {
            string path = Path.Combine(directoryInfo.FullName, name);
            if (File.Exists(path))
            {
                File.Move(path, path + ".previous", true);
            }
        }

        File.Move(installer + ".part", installer, true);
    }

    // Install now: left to the first start, Forge installs and then exits without booting. If this fails
    // the starter jar still tries the installer at the next start
    private static async Task RunInstaller(EntityViewModel viewModel, DirectoryInfo directoryInfo, string installer)
    {
        try
        {
            string java = JavaDiscovery.Instance
                .GetBestForMajor(viewModel.Entity.JavaSettings.PreferredMajorVersion)?.BinaryPath ?? "java.exe";
            ProcessStartInfo startInfo = new(java)
            {
                WorkingDirectory = directoryInfo.FullName,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            startInfo.ArgumentList.Add("-jar");
            startInfo.ArgumentList.Add(Path.GetFileName(installer));
            startInfo.ArgumentList.Add("--installServer");
            using Process process = Process.Start(startInfo);
            await process.WaitForExitAsync();
            Console.WriteLine($"Loader installer for {viewModel.Entity} exited with code {process.ExitCode}");
        }
        catch (Exception e)
        {
            ErrorLogger.Append(e);
        }
    }

    public static async Task CancelJarDownloadAsync(EntityViewModel viewModel)
    {
        if (jarDownloading.Contains(viewModel))
        {
            downloadCanceled.Add(viewModel);
            while (jarDownloading.Contains(viewModel)) await Task.Delay(100);
        }
    }

    public static async Task DownloadFileAsync(string url, string targetPath, IProgress<double> progress)
    {
        WebClient webClient = new();
        webClient.DownloadProgressChanged += (sender, args) =>
            progress?.Report((double)args.BytesReceived / args.TotalBytesToReceive * 100d);
        await webClient.DownloadFileTaskAsync(new Uri(url), targetPath);
    }

    public class DownloadProgressChangedEventArgs
    {
        public DownloadProgressChangedEventArgs(long bytesReceived, long totalBytesToReceive)
        {
            BytesReceived = bytesReceived;
            TotalBytesToReceive = totalBytesToReceive;
        }

        public long BytesReceived { get; }

        public long TotalBytesToReceive { get; }
    }
}