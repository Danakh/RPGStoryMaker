using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Rpg.AI.Configuration;
using Rpg.Server;

namespace Rpg.Local;

/// <summary>
/// The Soroto server hosted in this process, in local mode (<see cref="LocalMode"/>): built by the same
/// <see cref="ServerApplication.Build"/> as the public server, its data in %APPDATA%\Soroto\local (database, saves, models).
/// </summary>
public sealed class LocalServer : IAsyncDisposable
{
    private readonly WebApplication _app;

    private LocalServer(WebApplication app, string address) => (_app, Address) = (app, address);

    /// <summary>The address the browser opens (http://127.0.0.1:&lt;port&gt;/).</summary>
    public string Address { get; }

    public LocalModules Models => _app.Services.GetRequiredService<LocalModules>();

    /// <summary>The machine's image model and the server Soroto starts for it.</summary>
    public LocalImages Images => _app.Services.GetRequiredService<LocalImages>();

    /// <summary>The daily look for a newer release.</summary>
    public UpdateCheck? Updates => _app.Services.GetService<UpdateCheck>();

    /// <summary>The folder of the local mode's data.</summary>
    public static string DataFolder => JsonFile<object>.ApplicationFolder("local");

    /// <summary>File telling a second launch where the running one listens.</summary>
    private static string AddressFile => Path.Combine(DataFolder, "address.txt");

    public static async Task<LocalServer> StartAsync(string[] args)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = args,
            // The web client's files and the static assets manifest are next to the executable.
            ContentRootPath = AppContext.BaseDirectory,
            EnvironmentName = Environments.Production,
        });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Mode"] = "local",
            // The GitHub repository (releases and update notice, reporting a problem) and the site (the page in the browser).
            ["Repository"] = Program.Repository,
            ["Site"] = Program.Site,
            ["DataFolder"] = DataFolder,
            // stable-diffusion.cpp looked for on the machine, then started with Soroto.
            ["DetectImageServer"] = "true",
            ["Port"] = FreePort(builder.Configuration.GetValue("Port", LocalMode.DefaultPort)).ToString(System.Globalization.CultureInfo.InvariantCulture),
        });
        // A build that is not published (run from the sources) has no wwwroot: its web files stay in the projects, found through
        // the runtime manifest, which ASP.NET Core reads only in Development unless asked.
        if (File.Exists(Path.Combine(AppContext.BaseDirectory, "soroto.staticwebassets.runtime.json")))
            builder.WebHost.UseStaticWebAssets();
        builder.Logging.AddProvider(new FileLoggerProvider(Path.Combine(DataFolder, "logs")));
        var app = ServerApplication.Build(builder);
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        address = address.TrimEnd('/') + "/";
        await File.WriteAllTextAsync(AddressFile, address);
        return new LocalServer(app, address);
    }

    /// <summary>The preferred port if it is free, else any free one (another program uses it).</summary>
    private static int FreePort(int preferred)
    {
        foreach (var port in new[] { preferred, 0 })
        {
            try
            {
                var listener = new TcpListener(IPAddress.Loopback, port);
                listener.Start();
                int free = ((IPEndPoint)listener.LocalEndpoint).Port;
                listener.Stop();
                return free;
            }
            catch (SocketException)
            {
                // Taken: try another one.
            }
        }
        return preferred;
    }

    /// <summary>The address of the Soroto already running on this machine (a second launch only opens the browser), or null.</summary>
    public static string? RunningAddress() => File.Exists(AddressFile) ? File.ReadAllText(AddressFile).Trim() : null;

    /// <summary>Opens a page of Soroto in the default browser.</summary>
    public static void OpenBrowser(string address)
    {
        try
        {
            if (OperatingSystem.IsWindows())
                Process.Start(new ProcessStartInfo(address) { UseShellExecute = true });
            else
                Process.Start(OperatingSystem.IsMacOS() ? "open" : "xdg-open", address);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            // No browser to open: the window shows the address.
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            File.Delete(AddressFile);
        }
        catch (IOException)
        {
            // Left behind: the next launch overwrites it.
        }
        await _app.StopAsync();
        await _app.DisposeAsync();
    }
}

/// <summary>The server's log in files of the data folder (one per day), like Soroto Server's.</summary>
internal sealed class FileLoggerProvider(string folder) : ILoggerProvider
{
    private readonly Lock _gate = new();

    public ILogger CreateLogger(string categoryName) => new FileLogger(this, categoryName);

    public void Dispose()
    {
    }

    private void Write(string line)
    {
        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(folder);
                File.AppendAllText(Path.Combine(folder, $"soroto-{DateTime.Now:yyyy-MM-dd}.log"), line + Environment.NewLine);
            }
            catch (IOException)
            {
                // Nowhere to write.
            }
        }
    }

    private sealed class FileLogger(FileLoggerProvider owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) =>
            logLevel >= (category.StartsWith("Microsoft.", StringComparison.Ordinal) || category.StartsWith("System.", StringComparison.Ordinal) ? LogLevel.Warning : LogLevel.Information);

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel))
                owner.Write($"{DateTime.Now:HH:mm:ss} {logLevel,-11} {category}: {formatter(state, exception)}{(exception is null ? "" : Environment.NewLine + exception)}");
        }
    }
}
