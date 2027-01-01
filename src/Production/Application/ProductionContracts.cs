using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Studio.Production.Domain;

namespace Studio.Production.Application;

/// <summary>A project aggregate paired with the persistence version required for the next update.</summary>
public sealed record ProductionProjectRecord(ProductionProject Project, long Version);

/// <summary>Persistence port for the project aggregate. Implementations own transactions and durable concurrency tokens.</summary>
public interface IProductionProjectRepository
{
    /// <summary>Returns null when the project does not exist.</summary>
    Task<ProductionProject> GetAsync(ProjectId projectId, CancellationToken cancellationToken);

    /// <summary>Lists project aggregates in a stable adapter-defined order.</summary>
    Task<IReadOnlyList<ProductionProject>> ListAsync(CancellationToken cancellationToken);

    /// <summary>Reads an aggregate and its concurrency version atomically.</summary>
    Task<ProductionProjectRecord> GetVersionedAsync(ProjectId projectId, CancellationToken cancellationToken);

    /// <summary>Lists aggregates with their concurrency versions.</summary>
    Task<IReadOnlyList<ProductionProjectRecord>> ListVersionedAsync(CancellationToken cancellationToken);

    /// <summary>Creates a new aggregate; duplicate IDs must be rejected.</summary>
    Task AddAsync(ProductionProject project, CancellationToken cancellationToken);

    /// <summary>Saves the aggregate only if the stored version equals expectedVersion.</summary>
    /// <exception cref="ProductionConcurrencyException">The persisted aggregate has a different version.</exception>
    Task SaveAsync(ProductionProject project, long expectedVersion, CancellationToken cancellationToken);
}

/// <summary>Backend-neutral request passed from production orchestration to a generation adapter.</summary>
public sealed record GenerationDispatchRequest(
    GenerationJobId JobId,
    ProjectId ProjectId,
    string EngineKey,
    string Prompt,
    string NegativePrompt,
    IReadOnlyDictionary<string, string> Settings,
    SceneId? SceneId,
    ShotId? ShotId);

/// <summary>Adapter-neutral receipt for a submitted generation operation.</summary>
public sealed record GenerationDispatchReceipt(string DispatchReference);

/// <summary>Port implemented by a backend adapter; implementations translate requests to their engine protocol.</summary>
public interface IProductionGenerationDispatcher
{
    Task<GenerationDispatchReceipt> DispatchAsync(GenerationDispatchRequest request, CancellationToken cancellationToken);
}

/// <summary>Raised by a persistence adapter when an aggregate was changed since it was read.</summary>
public sealed class ProductionConcurrencyException(string message) : System.Exception(message) { }

/// <summary>Application-level failure with a stable machine-readable code.</summary>
public sealed class ProductionApplicationException(string code, string message) : System.Exception(message)
{
    public string Code { get; } = string.IsNullOrWhiteSpace(code)
        ? throw new System.ArgumentException("An application error code is required.", nameof(code))
        : code;
}
