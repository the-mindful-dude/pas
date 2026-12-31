using System;

namespace Studio.Production.Domain;

/// <summary>A deterministic domain invariant or lifecycle violation.</summary>
public sealed class ProductionDomainException(string code, string message) : InvalidOperationException(message)
{
    public string Code { get; } = string.IsNullOrWhiteSpace(code)
        ? throw new ArgumentException("A domain error code is required.", nameof(code))
        : code;
}
