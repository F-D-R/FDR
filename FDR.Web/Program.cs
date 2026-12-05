using FDR.Web;

// The settings (appsettings.json with the Kestrel endpoint) and wwwroot are next to the app. By default ASP.NET Core looks for them
// in the folder the app was started from, so started from cmd in another folder (or by FDR.exe -web) it listened on http://localhost:5000.
var builder = WebApplication.CreateBuilder(new WebApplicationOptions() { Args = args, ContentRootPath = AppContext.BaseDirectory });

// Add services to the container.
builder.Services.AddRazorPages();

// The operations run in this process, each on its own (see Runs). When the web shuts down, the runs stop cleanly first.
builder.Services.AddSingleton(new FDR.Tools.Library.Runs());
builder.Services.AddHostedService<RunsShutdown>();

// One configuration service for every request: the pages ask it for the configurations instead of reading the configurations file
// each time. It's the configurations file this app's appsettings.json names, read again only when it has changed.
builder.Services.AddSingleton(new FDR.Tools.Library.ConfigService(AppContext.BaseDirectory, null));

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
