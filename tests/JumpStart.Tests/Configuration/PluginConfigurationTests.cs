using System.IO;
using System.Xml;
using System.Xml.Serialization;
using JumpStart.Configuration;
using JumpStart.Core.Enums;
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
        Assert.False(config.EnableAutomaticRenameMove);
        Assert.True(config.DryRun);
        Assert.True(config.RequireApproval);
        Assert.Equal(95, config.MinimumConfidence);
        Assert.True(config.PreserveExistingMetadata);
        Assert.Equal(CrossVolumeSourcePolicy.KeepSource, config.CrossVolumeSourcePolicy);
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
            FileStabilityChecks = 0,
            FileStabilityIntervalSeconds = 100_000,
            FileSettleDelaySeconds = -1,
            MinimumVideoSizeMegabytes = -5,
            MaxConcurrentFileOperations = 99,
            MaxConcurrentProviderRequests = 0,
        };

        var changes = config.Normalize();

        Assert.Equal(7, changes.Count);
        Assert.Equal(PluginConfiguration.MinimumConfidenceFloor, config.MinimumConfidence);
        Assert.Equal(1, config.FileStabilityChecks);
        Assert.Equal(600, config.FileStabilityIntervalSeconds);
        Assert.Equal(0, config.FileSettleDelaySeconds);
        Assert.Equal(0, config.MinimumVideoSizeMegabytes);
        Assert.Equal(8, config.MaxConcurrentFileOperations);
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
        var original = new PluginConfiguration { DryRun = false, MinimumConfidence = 88, CrossVolumeSourcePolicy = CrossVolumeSourcePolicy.RemoveSourceAfterVerification };
        var serializer = new XmlSerializer(typeof(PluginConfiguration));
        using var buffer = new StringWriter();
        serializer.Serialize(buffer, original);

        using var reader = XmlReader.Create(new StringReader(buffer.ToString()), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        var copy = (PluginConfiguration)serializer.Deserialize(reader)!;

        Assert.False(copy.DryRun);
        Assert.Equal(88, copy.MinimumConfidence);
        Assert.Equal(CrossVolumeSourcePolicy.RemoveSourceAfterVerification, copy.CrossVolumeSourcePolicy);
    }
}
