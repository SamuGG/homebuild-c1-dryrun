using BenchmarkDotNet.Running;

namespace HomeBuild.Benchmarks;

internal static class Benchmarks
{
    // A class of its own: top-level statements would declare a second Program beside the API's, which is visible here.
    private static void Main(string[] args) => BenchmarkSwitcher.FromAssembly(typeof(Benchmarks).Assembly).Run(args);
}