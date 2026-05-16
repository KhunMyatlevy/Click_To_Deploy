using System.Diagnostics;
using Microsoft.Extensions.Hosting.WindowsServices;
using Code2Deploy_HelperAPI.Config;
using Code2Deploy_HelperAPI.Data;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<DeploymentSettings>(
    builder.Configuration.GetSection("DeploymentSettings")
);
builder.Host.UseWindowsService();
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();

builder.Services.AddSwaggerGen();

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("DefaultConnection")));

var app = builder.Build();
app.UseSwagger();

app.UseSwaggerUI();

app.MapControllers();

app.Run();