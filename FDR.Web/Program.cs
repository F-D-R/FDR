using FDR.Web;

// ASP.NET Core looks for appsettings.json and wwwroot in the current folder by default, not next to the app
var (configFilePath, otherArguments) = FDR.Tools.Library.WebStart.ConfigFileOf(args);
var builder = WebApplication.CreateBuilder(new WebApplicationOptions() { Args = otherArguments, ContentRootPath = AppContext.BaseDirectory });

var configService = new FDR.Tools.Library.ConfigService(AppContext.BaseDirectory, configFilePath);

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

// The operations run in this process, each on its own (see Runs). When the web shuts down, the runs stop cleanly first.
builder.Services.AddSingleton(new FDR.Tools.Library.Runs());
builder.Services.AddHostedService<RunsShutdown>();

builder.Services.AddSingleton(configService);

// The folder selected last in a folder selector, one for the whole web (see SelectedFolder)
builder.Services.AddSingleton(new SelectedFolder());

var app = builder.Build();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();

app.UseRouting();

app.UseAuthorization();

app.MapRazorPages();

app.Run();
