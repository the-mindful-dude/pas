using System;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.AspNetCore.Http.Features;
using Studio.Production.Application;

namespace Studio.Production.Persistence;

/// <summary>Registers local production persistence and application services with the host container.</summary>
public static class ProductionPersistenceServiceCollectionExtensions
{
    /// <summary>
    /// Registers the durable project repository and application use cases.
    /// The caller supplies the existing application data directory; this module owns only its Production subdirectory.
    /// </summary>
    public static IServiceCollection AddProductionPersistence(this IServiceCollection services, string dataDirectory)
    {
        ArgumentNullException.ThrowIfNull(services);
        if (string.IsNullOrWhiteSpace(dataDirectory))
            throw new ArgumentException("An application data directory is required.", nameof(dataDirectory));

        services.Configure<FormOptions>(options =>
        {
            options.MultipartBodyLengthLimit = IProductionMediaStorage.MaximumFileLength + 1024 * 1024;
            options.ValueCountLimit = 32;
            options.MultipartHeadersCountLimit = 32;
            options.MultipartHeadersLengthLimit = 16 * 1024;
        });
        services.TryAddSingleton<TimeProvider>(TimeProvider.System);
        services.AddSingleton<IProductionProjectRepository>(_ => new ProductionProjectRepository(dataDirectory));
        services.AddSingleton<FileProductionMediaStorage>(_ => new FileProductionMediaStorage(dataDirectory));
        services.AddSingleton<IProductionMediaStorage>(provider => provider.GetRequiredService<FileProductionMediaStorage>());
        services.AddSingleton<IProductionMediaInventory>(provider => provider.GetRequiredService<FileProductionMediaStorage>());
        services.AddSingleton<IProductionMediaIntegrityReader>(provider => provider.GetRequiredService<FileProductionMediaStorage>());
        services.AddSingleton<ProductionAssetIntegrityService>();
        services.AddSingleton<ProductionAssetService>();
        services.AddSingleton<ProductionArchiveService>();
        services.AddSingleton<ProductionGenerationOutputService>();
        services.AddSingleton<ProductionGenerationExecutionService>();
        services.AddSingleton<ProductionProjectService>();
        services.AddSingleton<ProductionWorkspaceService>();
        services.AddSingleton<ProductionGenerationService>();
        services.AddSingleton<ProductionGenerationHistoryService>();
        services.AddSingleton<ProductionGenerationRecoveryService>();
        services.AddHostedService<ProductionGenerationRecoveryHostedService>();
        services.AddSingleton<ProductionMediaRecoveryService>();
        services.AddHostedService<ProductionMediaRecoveryHostedService>();
        return services;
    }

    /// <summary>Registers process-local production services for hosts running with persistence disabled.</summary>
    public static IServiceCollection AddProductionInMemory(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        services.Configure<FormOptions>(options =>
        {
            options.MultipartBodyLengthLimit = IProductionMediaStorage.MaximumFileLength + 1024 * 1024;
            options.ValueCountLimit = 32;
            options.MultipartHeadersCountLimit = 32;
            options.MultipartHeadersLengthLimit = 16 * 1024;
        });
        services.TryAddSingleton<TimeProvider>(TimeProvider.System);
        services.AddSingleton<IProductionProjectRepository, InMemoryProductionProjectRepository>();
        services.AddSingleton<IProductionMediaStorage, InMemoryProductionMediaStorage>();
        services.AddSingleton<IProductionMediaIntegrityReader>(provider => (IProductionMediaIntegrityReader)provider.GetRequiredService<IProductionMediaStorage>());
        services.AddSingleton<ProductionAssetIntegrityService>();
        services.AddSingleton<ProductionAssetService>();
        services.AddSingleton<ProductionArchiveService>();
        services.AddSingleton<ProductionGenerationOutputService>();
        services.AddSingleton<ProductionGenerationExecutionService>();
        services.AddSingleton<ProductionProjectService>();
        services.AddSingleton<ProductionWorkspaceService>();
        services.AddSingleton<ProductionGenerationService>();
        services.AddSingleton<ProductionGenerationHistoryService>();
        return services;
    }
}
