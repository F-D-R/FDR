using FDR.Tools.Library;

namespace FDR.Tuning
{
    // The tool's setup, on a given folder and system, as the web's (see WebApp)
    public static class TuningApp
    {
        public const int Port = 5100;

        public static WebApplication Create(string[] arguments, string appFolderPath, Platform platform, Action<WebApplicationBuilder>? beforeBuild)
        {
            var (configFilePath, otherArguments) = WebStart.ConfigFileOf(arguments);
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions() { Args = otherArguments, ContentRootPath = appFolderPath, ApplicationName = typeof(TuningApp).Assembly.GetName().Name });

            // The style and the scripts come from the projects' folders, as the tool is only run from its build folder
            builder.WebHost.UseStaticWebAssets();

            // Always this address, and only from this computer, whatever the settings or the arguments say: Configure drops the
            // endpoints of the settings. The configurations file's Kestrel and AllowedHosts are the web's, so they aren't read.
            builder.Configuration["AllowedHosts"] = "localhost";
            builder.WebHost.ConfigureKestrel(options =>
            {
                options.Configure();
                options.ListenLocalhost(Port);
            });

            var configService = new ConfigService(platform, appFolderPath, configFilePath);
            builder.Services.AddRazorPages();
            builder.Services.AddSingleton(configService);
            var settingsFile = new TuningSettingsFile(configService);
            builder.Services.AddSingleton(settingsFile);
            var workFolder = new WorkFolder(configService, settingsFile);
            builder.Services.AddSingleton(workFolder);
            var collector = new LibraryCollector(configService, settingsFile, workFolder);
            builder.Services.AddSingleton(collector);
            // So that a run saves what it read when the tool is closed
            builder.Services.AddHostedService(_ => collector);
            builder.Services.AddSingleton(new FDR.Web.Shared.SelectedFolder());

            beforeBuild?.Invoke(builder);
            var app = builder.Build();

            // An error with its details, as only its developers use the tool
            app.UseDeveloperExceptionPage();
            app.UseStaticFiles();
            app.UseRouting();
            app.MapRazorPages();
            return app;
        }
    }
}
