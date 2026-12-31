using System.Text.Json.Serialization;
using FDR.Tools.Library;

namespace FDR.Tuning
{
    // The tool's setup, on a given folder and system, as the web's (see WebApp)
    public static class TuningApp
    {
        public const int DefaultPort = 5100;

        // A published copy running beside another one needs a port of its own: Port in its own appsettings.json
        internal static int PortOf(IConfiguration configuration) => configuration.GetValue("Port", DefaultPort);

        public static WebApplication Create(string[] arguments, string appFolderPath, Platform platform, Action<WebApplicationBuilder>? beforeBuild)
        {
            var (configFilePath, otherArguments) = WebStart.ConfigFileOf(arguments);
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions() { Args = otherArguments, ContentRootPath = appFolderPath, ApplicationName = typeof(TuningApp).Assembly.GetName().Name });

            // Run from the build folder, the style and the scripts come from the projects' folders, else only in Development
            builder.WebHost.UseStaticWebAssets();

            // Only from this computer, whatever the settings or the arguments say: Configure drops the endpoints of the settings.
            // The configurations file's Kestrel and AllowedHosts are the web's, so they aren't read.
            builder.Configuration["AllowedHosts"] = "localhost";
            builder.WebHost.ConfigureKestrel(options =>
            {
                options.Configure();
                options.ListenLocalhost(PortOf(builder.Configuration));
            });

            var configService = new ConfigService(platform, appFolderPath, configFilePath);
            // The pages' scripts have the enums' values by their names
            builder.Services.AddRazorPages().AddJsonOptions(options => options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
            builder.Services.AddSingleton(configService);
            var settingsFile = new TuningSettingsFile(configService);
            builder.Services.AddSingleton(settingsFile);
            var workFolder = new WorkFolder(configService, settingsFile);
            builder.Services.AddSingleton(workFolder);
            var library = new LibrarySource(configService, settingsFile, workFolder);
            builder.Services.AddSingleton(library);
            builder.Services.AddSingleton(new SampleTaker(configService, workFolder, library, Random.Shared));
            builder.Services.AddSingleton(new FDR.Web.Shared.SelectedFolder());
            builder.Services.AddSingleton(new LibraryCache());
            // Made by the app, so it's closed with it
            builder.Services.AddSingleton(_ => new ModelSource(configService, platform, GraphicsCards.OfThisComputer));
            builder.Services.AddSingleton<CheckingLooker>();
            builder.Services.AddSingleton<MarkedEyeMeasurer>();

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
