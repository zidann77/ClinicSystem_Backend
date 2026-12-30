using Medvero.Maintenance.Options;
using Medvero.Maintenance.Services;
using Medvero.Maintenance.Workers;

namespace Medvero.Maintenance;

public static class Program
{
    public static async Task Main(string[] args)
    {
        var host = Host.CreateDefaultBuilder(args)
            // No-op when run as a console app; registers the Windows Service
            // lifetime (with a fixed service name) when installed with sc.exe.
            .UseWindowsService(options =>
            {
                options.ServiceName = "MedveroMaintenance";
            })
            .ConfigureLogging(logging =>
            {
                logging.ClearProviders();
                logging.AddSimpleConsole(options =>
                {
                    options.TimestampFormat = "yyyy-MM-dd HH:mm:ss ";
                    options.SingleLine = true;
                });
            })
            .ConfigureServices((context, services) =>
            {
                var configuration = context.Configuration;

                // Fail fast, exactly like the main API: never start the worker
                // with a missing/empty connection string.
                string? connectionString = configuration.GetConnectionString("DefaultConnection");
                if (string.IsNullOrWhiteSpace(connectionString))
                {
                    throw new InvalidOperationException(
                        "ConnectionStrings:DefaultConnection is not configured. " +
                        "Set it in appsettings.Development.json (development) or in the " +
                        "ConnectionStrings__DefaultConnection environment variable (production).");
                }

                services.Configure<MaintenanceOptions>(
                    configuration.GetSection(MaintenanceOptions.SectionName));

                // Singleton is safe because SqlConnectionFactory only stores the
                // connection string; every task creates and disposes its own connection.
                services.AddSingleton(new SqlConnectionFactory(connectionString));
                services.AddSingleton<ServiceRunLogger>();
                services.AddSingleton<MaintenanceTasksService>();
                services.AddSingleton<DatabaseBackupService>();
                services.AddHostedService<MaintenanceWorker>();
            })
            .Build();

        await host.RunAsync();
    }
}
