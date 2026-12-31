using System;

namespace Studio.Production.Domain;

/// <summary>Stable identity for a production project.</summary>
public readonly record struct ProjectId(Guid Value)
{
    public static ProjectId New() => new(Guid.NewGuid());
    public bool IsEmpty => Value == Guid.Empty;
    public override string ToString() => Value.ToString("N");
}

/// <summary>Stable identity for a scene within a project.</summary>
public readonly record struct SceneId(Guid Value)
{
    public static SceneId New() => new(Guid.NewGuid());
    public bool IsEmpty => Value == Guid.Empty;
    public override string ToString() => Value.ToString("N");
}

/// <summary>Stable identity for a shot within a scene.</summary>
public readonly record struct ShotId(Guid Value)
{
    public static ShotId New() => new(Guid.NewGuid());
    public bool IsEmpty => Value == Guid.Empty;
    public override string ToString() => Value.ToString("N");
}

/// <summary>Stable identity for an asset owned by a project.</summary>
public readonly record struct AssetId(Guid Value)
{
    public static AssetId New() => new(Guid.NewGuid());
    public bool IsEmpty => Value == Guid.Empty;
    public override string ToString() => Value.ToString("N");
}

/// <summary>Stable identity for a generation operation.</summary>
public readonly record struct GenerationJobId(Guid Value)
{
    public static GenerationJobId New() => new(Guid.NewGuid());
    public bool IsEmpty => Value == Guid.Empty;
    public override string ToString() => Value.ToString("N");
}
