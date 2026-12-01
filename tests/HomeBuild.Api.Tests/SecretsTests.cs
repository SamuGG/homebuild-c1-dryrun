using System.Text.Json;
using System.Text.RegularExpressions;

namespace HomeBuild.Api.Tests;

/// <summary>C4 Lab 7: secrets live in user-secrets and SSM, never in appsettings files.</summary>
public sealed partial class SecretsTests
{
    // A key that names a secret, or a connection string that carries a password.
    [GeneratedRegex("password|secret|apikey|api_key|token|privatekey|clientsecret", RegexOptions.IgnoreCase)]
    private static partial Regex SecretKey();

    [GeneratedRegex(@"(^|;)\s*(password|pwd)\s*=\s*[^;\s]", RegexOptions.IgnoreCase)]
    private static partial Regex PasswordInConnectionString();

    private static string RepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "HomeBuild.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("HomeBuild.slnx not found above the test output.");
    }

    private static IEnumerable<(string Path, string Value)> Leaves(JsonElement element, string path)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var p in element.EnumerateObject())
                {
                    foreach (var leaf in Leaves(p.Value, path.Length == 0 ? p.Name : $"{path}:{p.Name}"))
                    {
                        yield return leaf;
                    }
                }

                break;
            case JsonValueKind.Array:
                var i = 0;
                foreach (var item in element.EnumerateArray())
                {
                    foreach (var leaf in Leaves(item, $"{path}:{i++}"))
                    {
                        yield return leaf;
                    }
                }

                break;
            default:
                yield return (path, element.ToString());
                break;
        }
    }

    [Test]
    public async Task No_secrets_in_appsettings()
    {
        var root = RepositoryRoot();
        var files = Directory.EnumerateFiles(root, "appsettings*.json", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .ToList();
        await Assert.That(files).IsNotEmpty();

        var findings = (
            from file in files
            let json = JsonDocument.Parse(File.ReadAllText(file), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true })
            from leaf in Leaves(json.RootElement, "")
            where SecretKey().IsMatch(leaf.Path.Split(':')[^1]) && leaf.Value.Length > 0
                || PasswordInConnectionString().IsMatch(leaf.Value)
            select $"{Path.GetRelativePath(root, file)}: {leaf.Path}").ToList();

        await Assert.That(findings.Count == 0).IsTrue().Because("Secrets in appsettings (move them to user-secrets or SSM): " + string.Join(", ", findings));
    }
}
