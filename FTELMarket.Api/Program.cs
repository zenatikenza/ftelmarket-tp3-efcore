using FTELMarket.Api.Data;
using FTELMarket.Api.Performance;
using FTELMarket.Api.Performance.Lab;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddScoped<SqlQueryCounter>();
builder.Services.AddScoped<QueryCounterInterceptor>();

builder.Services.AddDbContext<FtelMarketDbContext>(
    (serviceProvider, options) =>
    {
        options
            .UseLazyLoadingProxies()
            .UseNpgsql(builder.Configuration.GetConnectionString("FtelMarket"))
            .AddInterceptors(serviceProvider.GetRequiredService<QueryCounterInterceptor>());

        if (builder.Environment.IsDevelopment())
        {
            options
                .LogTo(
                    Console.WriteLine,
                    [DbLoggerCategory.Database.Command.Name],
                    LogLevel.Information
                )
                .EnableSensitiveDataLogging();
        }
    }
);

builder.Services.AddScoped<DataSeeder>();
builder.Services.AddScoped<LabBench>();

builder.Services.AddControllers();
builder.Services.AddOpenApi();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var context = scope.ServiceProvider.GetRequiredService<FtelMarketDbContext>();
    await context.Database.MigrateAsync();
    await new DataSeeder(context).SeedAsync();
}

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseAuthorization();
app.MapControllers();
app.Run();