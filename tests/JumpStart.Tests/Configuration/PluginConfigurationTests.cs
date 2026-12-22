using System.IO;
using System.Xml;
using System.Xml.Serialization;
using JumpStart.Configuration;
using JumpStart.Core.Enums;
using JumpStart.MediaOrganizer.NamingTemplates;
using Xunit;

namespace JumpStart.Tests.Configuration;

public class PluginConfigurationTests
{
    [Fact]
    public void Defaults_AreTheDocumentedSafeDefaults()
    {
        var config = new PluginConfiguration();

        Assert.True(config.EnableManualOrganization);
        Assert.False(config.EnableAutomaticOrganization);
        Assert.False(config.EnableLibraryItemPlanning);
        Assert.True(config.DryRun);
        Assert.Equal(95, config.MinimumConfidence);
        Assert.True(config.PreserveExistingMetadata);
        Assert.Equal(CrossVolumeSourcePolicy.KeepSource, config.CrossVolumeSourcePolicy);
        Assert.Empty(config.MoviesRootPath);
        Assert.Equal(NamingTemplateDefaults.MovieFolder, config.MovieFolderTemplate);
    }

    [Fact]
    public void Normalize_ValidConfiguration_ChangesNothing()
    {
        Assert.Empty(new PluginConfiguration().Normalize());
    }

    [Fact]
    public void Normalize_ClampsOutOfRangeValues()
    {
        var config = new PluginConfiguration
        {
            MinimumConfidence = 10,
            MaxScanFiles = 0,
            FileStabilityChecks = 0,
            FileStabilityIntervalSeconds = 100_000,
            FileSettleDelaySeconds = -1,
            MinimumVideoSizeMegabytes = -5,
            MaxConcurrentProviderRequests = 0,
        };

        var changes = config.Normalize();

        Assert.Equal(7, changes.Count);
        Assert.Equal(PluginConfiguration.MinimumConfidenceFloor, config.MinimumConfidence);
        Assert.Equal(1, config.MaxScanFiles);
        Assert.Equal(1, config.FileStabilityChecks);
        Assert.Equal(600, config.FileStabilityIntervalSeconds);
        Assert.Equal(0, config.FileSettleDelaySeconds);
        Assert.Equal(0, config.MinimumVideoSizeMegabytes);
        Assert.Equal(1, config.MaxConcurrentProviderRequests);
    }

    [Fact]
    public void Normalize_MinimumConfidenceCannotGoBelowMediumBand()
    {
        var config = new PluginConfiguration { MinimumConfidence = 0 };
        config.Normalize();
        Assert.Equal(60, config.MinimumConfidence);
    }

    [Fact]
    public void Normalize_ClearsRelativeRootAndResetsInvalidTemplate()
    {
        var config = new PluginConfiguration
        {
            MoviesRootPath = "../outside",
            MovieFileTemplate = "{Title}/{Year}",
        };

        var changes = config.Normalize();

        Assert.Equal(string.Empty, config.MoviesRootPath);
        Assert.Equal(NamingTemplateDefaults.MovieFile, config.MovieFileTemplate);
        Assert.Equal(2, changes.Count);
    }

    [Fact]
    public void Normalize_CanonicalizesConfiguredAbsoluteRoots()
    {
        var root = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "jumpstart-media"));
        var config = new PluginConfiguration { MoviesRootPath = " " + root + " " };

        Assert.Contains(config.Normalize(), change => change.Contains(nameof(config.MoviesRootPath), System.StringComparison.Ordinal));
        Assert.Equal(root, config.MoviesRootPath);
    }

    [Fact]
    public void Normalize_UnknownEnumValue_ResetsToKeepSource()
    {
        var config = new PluginConfiguration { CrossVolumeSourcePolicy = (CrossVolumeSourcePolicy)42 };
        config.Normalize();
        Assert.Equal(CrossVolumeSourcePolicy.KeepSource, config.CrossVolumeSourcePolicy);
    }

    [Fact]
    public void Configuration_RoundTripsThroughXmlSerializer()
    {
        // Jellyfin persists plugin configuration with XmlSerializer.
        var original = new PluginConfiguration
        {
            DryRun = false,
            MinimumConfidence = 88,
            CrossVolumeSourcePolicy = CrossVolumeSourcePolicy.RemoveSourceAfterVerification,
            MoviesRootPath = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "movies")),
            MovieFileTemplate = "{Title} ({Year})[ - {Resolution}]",
        };
        var serializer = new XmlSerializer(typeof(PluginConfiguration));
        using var buffer = new StringWriter();
        serializer.Serialize(buffer, original);

        using var reader = XmlReader.Create(new StringReader(buffer.ToString()), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        var copy = (PluginConfiguration)serializer.Deserialize(reader)!;

        Assert.False(copy.DryRun);
        Assert.Equal(88, copy.MinimumConfidence);
        Assert.Equal(CrossVolumeSourcePolicy.RemoveSourceAfterVerification, copy.CrossVolumeSourcePolicy);
        Assert.Equal(original.MoviesRootPath, copy.MoviesRootPath);
        Assert.Equal(original.MovieFileTemplate, copy.MovieFileTemplate);
    }

    [Fact]
    public void Configuration_SavedWithRemovedSettings_StillLoads()
    {
        // Files saved before these settings were removed still hold them; Jellyfin must load them unchanged otherwise.
        const string Saved = """
            <?xml version="1.0" encoding="utf-8"?>
            <PluginConfiguration xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:xsd="http://www.w3.org/2001/XMLSchema">
              <DryRun>false</DryRun>
              <MaxConcurrentFileOperations>4</MaxConcurrentFileOperations>
              <EnableAutomaticRenameMove>true</EnableAutomaticRenameMove>
              <RequireApproval>false</RequireApproval>
              <MinimumConfidence>88</MinimumConfidence>
            </PluginConfiguration>
            """;
        var serializer = new XmlSerializer(typeof(PluginConfiguration));

        using var reader = XmlReader.Create(new StringReader(Saved), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        var copy = (PluginConfiguration)serializer.Deserialize(reader)!;

        Assert.False(copy.DryRun);
        Assert.Equal(88, copy.MinimumConfidence);
    }
}
