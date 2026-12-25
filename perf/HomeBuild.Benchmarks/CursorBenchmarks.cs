using BenchmarkDotNet.Attributes;

using HomeBuild.Api.Modules.Catalogue.ListUnits;
using HomeBuild.Domain;

using Microsoft.AspNetCore.DataProtection;

namespace HomeBuild.Benchmarks;

/// <summary>Version 2 of the units list writes one cursor and reads one: what does the encryption cost?</summary>
[MemoryDiagnoser]
public class CursorBenchmarks
{
    private readonly UnitsCursor cursors = new(new EphemeralDataProtectionProvider());
    private readonly UnitId id = new(Guid.CreateVersion7());

    [Benchmark]
    public bool WriteThenRead() => cursors.Read(cursors.Write(325_000m, id)) is not null;
}