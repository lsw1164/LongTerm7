using LongTerm7.Client;
using LongTerm7.Client.Services;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

// 서버와 같은 origin이라 쿠키가 그대로 실린다 (BFF, docs/design.md D8)
builder.Services.AddScoped(_ => new HttpClient { BaseAddress = new Uri(builder.HostEnvironment.BaseAddress) });
builder.Services.AddAuthorizationCore();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddScoped<CookieAuthStateProvider>();
builder.Services.AddScoped<AuthenticationStateProvider>(sp => sp.GetRequiredService<CookieAuthStateProvider>());
builder.Services.AddScoped<ApiClient>();
builder.Services.AddScoped<BrowserInterop>();
builder.Services.AddScoped<CsvExporter>();
builder.Services.AddScoped<Snackbar>();
builder.Services.AddScoped<SyncQueue>();
builder.Services.AddScoped<OfflinePrefetch>();

await builder.Build().RunAsync();
