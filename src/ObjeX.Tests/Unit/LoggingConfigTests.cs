using Microsoft.Extensions.Configuration;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace ObjeX.Tests.Unit;

/// <summary>Serilog reads only its own section of the shipped appsettings.json; Logging:LogLevel would have no effect.</summary>
public class LoggingConfigTests
{
    [Theory]
    [InlineData("Microsoft.EntityFrameworkCore.Database.Command", false)]
    [InlineData("Microsoft.AspNetCore.Hosting.Diagnostics", false)]
    [InlineData("ObjeX.Infrastructure.Jobs.CleanupOrphanedBlobsJob", true)]
    public void InformationIsLogged_ExceptForFrameworkNoise(string source, bool enabled)
    {
        var config = new ConfigurationBuilder().AddJsonFile(Path.Combine(AppContext.BaseDirectory, "appsettings.json")).Build();
        using var logger = new LoggerConfiguration().ReadFrom.Configuration(config).CreateLogger();

        Assert.Equal(enabled, logger.ForContext(Constants.SourceContextPropertyName, source).IsEnabled(LogEventLevel.Information));
    }
}
