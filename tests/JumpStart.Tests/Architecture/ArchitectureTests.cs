using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using JumpStart.Tests.TestSupport;
using Xunit;

namespace JumpStart.Tests.Architecture;

/// <summary>
/// Enforces the layer boundaries and safety rules from docs/ARCHITECTURE.md by scanning the source.
/// </summary>
public partial class ArchitectureTests
{
    private static readonly string _sourceRoot = Path.Combine(RepositoryRoot.Path, "src", "JumpStart");

    /// <summary>Folders allowed to change files: the organizer's safe file layer and the plugin's own data store.</summary>
    private static readonly string[] _fileMutationAllowedFolders = ["FileOperations", "Storage"];

    [Theory]
    [InlineData("Core")]
    [InlineData("Matching")]
    [InlineData("Aggregation")]
    [InlineData("Ratings")]
    public void DomainLayers_DoNotDependOnJellyfinAspNetOrStorage(string folder)
    {
        var offenders = SourceFiles(Path.Combine(_sourceRoot, folder))
            .Where(f => ForbiddenCoreReference().IsMatch(StripComments(File.ReadAllText(f))))
            .Select(Relative)
            .ToList();

        Assert.True(offenders.Count == 0, folder + " must stay framework-free. Offending files: " + string.Join(", ", offenders));
    }

    [Fact]
    public void SecretValues_AreOnlyReadByProviderAdapters()
    {
        var offenders = SourceFiles(_sourceRoot)
            .Where(f => !Relative(f).StartsWith("Providers/", StringComparison.Ordinal) && !Relative(f).StartsWith("Storage/", StringComparison.Ordinal))
            .Where(f => StripComments(File.ReadAllText(f)).Contains(".GetSecret(", StringComparison.Ordinal))
            .Select(Relative)
            .ToList();

        Assert.True(offenders.Count == 0, "Only provider adapters may read secret values. Offending files: " + string.Join(", ", offenders));
    }

    [Fact]
    public void FileSystemMutations_OnlyInAllowedFolders()
    {
        var offenders = SourceFiles(_sourceRoot)
            .Where(f => !_fileMutationAllowedFolders.Any(folder => Relative(f).StartsWith(folder + "/", StringComparison.Ordinal)))
            .Where(f => FileMutationCall().IsMatch(StripComments(File.ReadAllText(f))))
            .Select(Relative)
            .ToList();

        Assert.True(offenders.Count == 0, "Filesystem changes must go through SafeFileOperationService. Offending files: " + string.Join(", ", offenders));
    }

    [Fact]
    public void Source_NeverOverwritesOutsideStorage()
    {
        var offenders = SourceFiles(_sourceRoot)
            .Where(f => !Relative(f).StartsWith("Storage/", StringComparison.Ordinal))
            .Where(f => File.ReadAllText(f).Contains("overwrite: true", StringComparison.Ordinal))
            .Select(Relative)
            .ToList();

        Assert.Empty(offenders);
    }

    [Fact]
    public void PluginGuid_MatchesBuildYaml()
    {
        Assert.Equal(Plugin.PluginGuid, ReadBuildYaml("guid"));
    }

    [Fact]
    public void Version_IsConsistentAcrossBuildFiles()
    {
        var props = XDocument.Load(Path.Combine(RepositoryRoot.Path, "Directory.Build.props"));
        var version = props.Descendants("Version").Single().Value;

        Assert.Equal(version + ".0", ReadBuildYaml("version"));
        Assert.Equal(version + ".0", props.Descendants("AssemblyVersion").Single().Value);
        Assert.Equal(version + ".0", typeof(Plugin).Assembly.GetName().Version!.ToString());
    }

    [Fact]
    public void TargetAbi_MatchesCompiledJellyfinVersion()
    {
        var packages = XDocument.Load(Path.Combine(RepositoryRoot.Path, "Directory.Packages.props"));
        var minimumJellyfin = packages.Descendants("JellyfinVersion").Single().Value;

        Assert.Equal(minimumJellyfin + ".0", ReadBuildYaml("targetAbi"));
    }

    [Fact]
    public void ConfigPage_IsEmbedded_AndUsesThePluginGuid()
    {
        var assembly = typeof(Plugin).Assembly;
        const string ResourceName = "JumpStart.Configuration.configPage.html";
        Assert.Contains(ResourceName, assembly.GetManifestResourceNames());

        var html = ReadConfigPage();

        Assert.Contains(Plugin.PluginGuid, html, StringComparison.Ordinal);
        Assert.DoesNotContain("innerHTML", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("<svg id=\"jsTmdbLogo\"", "aria-label=\"TMDB\"", "This product uses the TMDB API but is not endorsed or certified by TMDB")]
    [InlineData("<svg id=\"jsImdbLogo\"", "aria-label=\"IMDb\"", "Information courtesy of IMDb (https://www.imdb.com). Used with permission.")]
    [InlineData("<img id=\"jsTraktLogo\"", "alt=\"Trakt\"", "Community ratings from Trakt (trakt.tv).")]
    public void ConfigPage_ShowsProviderLogosInTheCredits_SmallerThanJumpStartsLogo(string start, string label, string notice)
    {
        var html = ReadConfigPage();

        var credits = html[html.IndexOf("id=\"jsCreditsTitle\"", StringComparison.Ordinal)..];
        credits = credits[..credits.IndexOf("</section>", StringComparison.Ordinal)];
        var logo = credits.IndexOf(start, StringComparison.Ordinal);
        Assert.True(logo >= 0, "The logo must be in the Data sources and credits section.");

        var tag = credits[logo..credits.IndexOf('>', logo)];
        Assert.Contains(label, tag, StringComparison.Ordinal);
        if (start.StartsWith("<svg", StringComparison.Ordinal))
        {
            Assert.Contains("role=\"img\"", tag, StringComparison.Ordinal);
        }

        // A provider's logo stays less prominent than the application's own logo (36 px high), as TMDB's terms ask.
        var height = int.Parse(
            System.Text.RegularExpressions.Regex.Match(tag, "height=\"(\\d+)\"").Groups[1].Value,
            System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange(height, 8, 35);

        // The logo sits next to the provider's own notice.
        var item = credits[logo..credits.IndexOf("</li>", logo, StringComparison.Ordinal)];
        Assert.Contains(notice, item, StringComparison.Ordinal);
    }

    private static string ReadConfigPage()
    {
        using var stream = typeof(Plugin).Assembly.GetManifestResourceStream("JumpStart.Configuration.configPage.html")!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static string ReadBuildYaml(string key)
    {
        var line = File.ReadLines(Path.Combine(RepositoryRoot.Path, "build.yaml"))
            .Single(l => l.StartsWith(key + ":", StringComparison.Ordinal));
        return line[(key.Length + 1)..].Trim().Trim('"');
    }

    private static string[] SourceFiles(string folder)
        => Directory.GetFiles(folder, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                     && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .ToArray();

    private static string Relative(string path) => Path.GetRelativePath(_sourceRoot, path).Replace('\\', '/');

    private static string StripComments(string source) => Comments().Replace(source, string.Empty);

    [GeneratedRegex(@"\b(MediaBrowser|Jellyfin|Emby\.Server|Microsoft\.AspNetCore|Microsoft\.Data\.Sqlite)\.")]
    private static partial Regex ForbiddenCoreReference();

    [GeneratedRegex(@"\b(File\.(Move|Copy|Delete|Replace|WriteAll\w*|AppendAll\w*|Create|SetUnixFileMode|SetAttributes)|Directory\.(CreateDirectory|Delete|Move)|FileSystem\.(Move|Copy|Delete)\w*)\s*\(|\.(MoveTo|CopyTo)\s*\(")]
    private static partial Regex FileMutationCall();

    [GeneratedRegex(@"//[^\n]*|/\*.*?\*/", RegexOptions.Singleline)]
    private static partial Regex Comments();
}
