using Bookly.Api.Extensions;
using Bookly.Api.Filters;
using Bookly.Api.Middlewares;
using Bookly.Application.Contracts.Services.BackgroundJobs;
using Bookly.Application.Contracts.Services.Seeding;
using Bookly.Application.DependancyInjection;
using Bookly.Infrastructure.DependancyInjection;
using Bookly.Infrastructure.Services.Authentication;
using Bookly.Infrastructure.Services.BackgroundJobs.Jobs;
using Hangfire;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.OpenApi.Models;
using Serilog;
using System.Reflection;
using System.Text.Json.Serialization;
namespace Bookly.Api
{
    public class Program
    {
        public static async Task Main(string[] args)
        {
            var builder = WebApplication.CreateBuilder(args);
            // Add services to the container.
            builder.Services.AddApplicaiton(builder.Configuration);
            var webRootPath = builder.Environment.WebRootPath
                ?? Path.Combine(builder.Environment.ContentRootPath, "wwwroot");
            builder.Services.AddInfrastructure(builder.Configuration, webRootPath);
            builder.Services.AddTransient<ErrorHandlingMiddleware>();

            builder.Services.AddControllers().AddJsonOptions(options =>
                   options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
            builder.Services.AddEndpointsApiExplorer();

            // Configure JWT Authentication.
            builder.Services
                .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
                .AddJwtBearer(options =>
                {
                    var jwtOptions = builder.Configuration
                        .GetSection(JwtOptions.SectionName)
                        .Get<JwtOptions>()!;

                    options.TokenValidationParameters = new Microsoft.IdentityModel.Tokens.TokenValidationParameters
                    {
                        ValidateIssuer = true,
                        ValidIssuer = jwtOptions.Issuer,

                        ValidateAudience = true,
                        ValidAudience = jwtOptions.Audience,

                        ValidateLifetime = true,

                        ValidateIssuerSigningKey = true,
                        IssuerSigningKey = new Microsoft.IdentityModel.Tokens.SymmetricSecurityKey(
                            System.Text.Encoding.UTF8.GetBytes(
                                jwtOptions.Key))
                    };
                });

            // Configure Swagger and JWT authorization.
            builder.Services.AddSwaggerGen(options =>
            {
                var xmlFile = $"{Assembly.GetExecutingAssembly().GetName().Name}.xml";
                var xmlPath = Path.Combine(
                    AppContext.BaseDirectory,
                    xmlFile);

                options.IncludeXmlComments(xmlPath);

                options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
                {
                    Name = "Authorization",
                    Type = SecuritySchemeType.Http,
                    Scheme = "bearer",
                    BearerFormat = "JWT",
                    In = ParameterLocation.Header,
                    Description = "Enter your JWT access token."
                });

                options.AddSecurityRequirement(new OpenApiSecurityRequirement
                {
                    {
                        new OpenApiSecurityScheme
                        {
                            Reference = new OpenApiReference
                            {
                                Type = ReferenceType.SecurityScheme,
                                Id = "Bearer"
                            }
                        },
                        Array.Empty<string>()
                    }
                });
            });
            builder.Host.UseSerilog((context, loggerConfiguration) =>
                loggerConfiguration.ReadFrom.Configuration(context.Configuration));
            builder.Services.AddOutputCaching();
            builder.Services.AddRedisOutputCache(builder.Configuration);
            builder.Services.AddRateLimiting();
            builder.Services.AddLocalization();
            builder.Services.AddCors(options =>
            {
                options.AddPolicy("AngularClient", policy =>
                {
                    policy
                        .WithOrigins("http://localhost:4200")
                        .AllowAnyHeader()
                        .AllowAnyMethod();
                });
            });
            string[] supportedCultures = ["en", "ar"];

            var app = builder.Build();
            using (var scope = app.Services.CreateScope())
            {
                var seeder = scope.ServiceProvider.GetRequiredService<IDataSeeder>();
                await seeder.SeedAsync();

                var backgroundJobService =
                    scope.ServiceProvider.GetRequiredService<IBackgroundJobService>();

                backgroundJobService.AddOrUpdate<AvailabilityInitializationJob>(
                    "initialize-room-availability",
                    job => job.ExecuteAsync(CancellationToken.None),
                    Cron.Daily());
                backgroundJobService.AddOrUpdate<AvailabilityCleanupJob>(
                      "cleanup-old-room-availability",
                      job => job.ExecuteAsync(CancellationToken.None),
                      Cron.Daily());
            }
            // Localization: first in the pipeline, so everything after it sees the request's culture
            app.UseRequestLocalization(options =>
            {
                options.SetDefaultCulture("en")
                       .AddSupportedCultures(supportedCultures)
                       .AddSupportedUICultures(supportedCultures);

                options.ApplyCurrentCultureToResponseHeaders = true;   // adds a Content-Language header
            });
            app.UseStaticFiles();
            app.UseHangfireDashboard();
            app.UseMiddleware<ErrorHandlingMiddleware>();
            app.UseSwagger();
            app.UseSwaggerUI();
            app.UseHttpsRedirection();
            app.UseRateLimiter();
            app.UseCors("AngularClient");
            app.UseAuthentication();
            app.UseAuthorization();
            app.UseHangfireDashboard("/hangfire", new DashboardOptions
            {
                Authorization = new[]
                {
                    new HangfireDashboardAuthorizationFilter()
                }
            });
            app.UseOutputCache();
            app.MapControllers();

            app.Run();
        }
    }
}
