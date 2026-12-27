namespace FDR.Web
{
    // The web's setup, on a given folder and system: the program's own, or a test's, as the program's settings and the system's
    // places lead to the user's real configurations. beforeBuild lets a test put its in-memory server in.
    public static class WebApp
    {
        public static WebApplication Create(string[] arguments, string appFolderPath, FDR.Tools.Library.Platform platform, Action<WebApplicationBuilder>? beforeBuild)
        {
            // ASP.NET Core looks for appsettings.json and wwwroot in the current folder by default, not next to the app. The
            // application's name finds the pages, also when another program, e.g. a test, starts the web.
            var (configFilePath, otherArguments) = FDR.Tools.Library.WebStart.ConfigFileOf(arguments);
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions() { Args = otherArguments, ContentRootPath = appFolderPath, ApplicationName = typeof(WebApp).Assembly.GetName().Name });

            var configService = new FDR.Tools.Library.ConfigService(platform, appFolderPath, configFilePath);

            // The configurations file overrides appsettings.json, so the user's Kestrel and AllowedHosts survive an update
            string? configurationsPath = null;
            try
            {
                configurationsPath = configService.EnsureConfigFile();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                // The pages show it
            }
            if (configurationsPath != null) builder.Configuration.AddJsonFile(configurationsPath, true, false);

            // Add services to the container.
            builder.Services.AddRazorPages();

            // Stops after the runs, as the services stop in the reverse order
            builder.Services.AddSingleton<LibraryBackups>();
            builder.Services.AddHostedService(services => services.GetRequiredService<LibraryBackups>());

            // The operations run in this process, each on its own (see Runs). When the web shuts down, the runs stop cleanly first.
            builder.Services.AddSingleton(new FDR.Tools.Library.Runs());
            builder.Services.AddHostedService<RunsShutdown>();

            builder.Services.AddSingleton(configService);

            // The folder selected last in a folder selector, one for the whole web (see SelectedFolder)
            builder.Services.AddSingleton(new FDR.Web.Shared.SelectedFolder());

            builder.Services.AddSingleton(platform);

            builder.Services.AddSingleton(new FDR.Tools.Library.LibraryCache());

            builder.Services.AddSingleton(new FDR.Tools.Library.LibraryChanges());

            beforeBuild?.Invoke(builder);
            var app = builder.Build();

            // No HTTPS redirect and no HSTS: the web listens at one address, HTTP or HTTPS, so there's nothing to redirect to, and HSTS
            // would keep a browser on HTTPS for a computer's name for 30 days after its address went back to HTTP
            if (!app.Environment.IsDevelopment())
            {
                app.UseExceptionHandler("/Error");
            }

            app.UseStaticFiles();

            app.UseRouting();

            app.UseAuthorization();

            app.MapRazorPages();

            return app;
        }
    }
}
