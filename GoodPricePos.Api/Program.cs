using GoodPricePos.Api.Components;
using GoodPricePos.Api.Data;
using GoodPricePos.Api.Printing;
using GoodPricePos.Api.Sync;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddDbContextFactory<AppDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("Default")));
builder.Services.AddSingleton<SyncStatusService>();
builder.Services.Configure<CloudSyncOptions>(
    builder.Configuration.GetSection(CloudSyncOptions.SectionName));
builder.Services.AddHostedService<CloudSyncWorker>();

builder.Services.AddControllers();

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

builder.Services.AddHttpContextAccessor();
builder.Services.AddHttpClient("local", (sp, client) =>
{
    var httpContext = sp.GetRequiredService<IHttpContextAccessor>().HttpContext;
    if (httpContext is not null)
    {
        var baseUrl = $"{httpContext.Request.Scheme}://{httpContext.Request.Host}{httpContext.Request.PathBase}/";
        client.BaseAddress = new Uri(baseUrl);
    }
    else
    {
        var fallback = builder.Configuration["ApiBaseUrl"] ?? "http://localhost:5000/";
        if (!fallback.EndsWith('/')) fallback += "/";
        client.BaseAddress = new Uri(fallback);
    }
});

var transport = builder.Configuration["Printer:Transport"];
if (string.Equals(transport, "Bluetooth", StringComparison.OrdinalIgnoreCase))
    builder.Services.AddSingleton<IReceiptPrinter, BluetoothEscPosPrinter>();
else if (string.Equals(transport, "Usb", StringComparison.OrdinalIgnoreCase) ||
         string.Equals(transport, "Raw", StringComparison.OrdinalIgnoreCase))
    builder.Services.AddSingleton<IReceiptPrinter, UsbRawReceiptPrinter>();
else
    builder.Services.AddSingleton<IReceiptPrinter, NullReceiptPrinter>();

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

// Standard static file serving
app.UseStaticFiles();
app.MapStaticAssets();

app.UseAntiforgery();

app.MapControllers();
app.MapGet("/api/sync/status", (SyncStatusService status) => Results.Ok(status.GetSnapshot()));
app.MapPost("/api/sync/now", (SyncStatusService status) =>
{
    status.RequestSyncNow();
    return Results.Accepted("/api/sync/status");
});
app.MapRazorComponents<App>()
   .AddInteractiveServerRenderMode();

app.Run();